using System.Collections.Concurrent;
using System.Diagnostics;

namespace Flafyo.Core;

public sealed class PipelineOptions
{
    public int DetectQueueCapacity { get; init; } = 2;
    public int OcrQueueCapacity { get; init; } = 2;
    public int TranslateQueueCapacity { get; init; } = 4;
    public double ChangeThreshold { get; init; } = 2.0;
    public TimeSpan RestartBackoff { get; init; } = TimeSpan.FromMilliseconds(500);
    /// <summary>The recognized text must stay unchanged this long before it is translated (avoids translating half-typed lines).</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMilliseconds(350);
    /// <summary>Join a sentence that continues in the next text box ("...to do about" + "the situation.").</summary>
    public bool MergeContinuations { get; init; } = true;
    /// <summary>The translation stays on screen this long after the text disappears (camera motion often gives empty OCR reads).</summary>
    public TimeSpan ClearDelay { get; init; } = TimeSpan.FromMilliseconds(1500);
    /// <summary>While the picture is still changing (camera movement) the translation is never removed; this long after the last change it may be.</summary>
    public TimeSpan MotionHold { get; init; } = TimeSpan.FromMilliseconds(2500);
    /// <summary>Maximum OCR cadence in region mode. A fixed cadence prevents animated games from flooding the OCR queue.</summary>
    public TimeSpan OcrRefreshInterval { get; init; } = TimeSpan.FromMilliseconds(300);
}

/// <summary>
/// Capture → detect → OCR → settle → translate → overlay. Every stage runs on its own background worker connected by
/// bounded drop-oldest queues, so <see cref="Submit"/> never waits on OCR or translation.
/// Staleness is decided by the recognized TEXT (not by video noise): a translation is shown only if the text it was made
/// for is still the text on screen.
/// </summary>
public sealed class TranslationPipeline : IAsyncDisposable
{
    private sealed class RegionState
    {
        public long Version;                                   // bumps every time the recognized text really changes
        public CancellationTokenSource Cts = new();            // cancels in-flight translation of the old text
        public string? LastOcrText;
        public string? JitterCandidateText;
        public int JitterCandidateReadCount;
        public string? Shown;
        public string? SentenceSoFar;
        public long SentenceTicks;
        public long LastChange;          // when the picture of this region last changed (camera motion keeps this fresh)
        public long LastOcrTicks;         // last time OCR was scheduled for this region
        public long EmptySince;          // timestamp of the first empty/garbage read in the current "text is gone?" period (0 = none)
        public int ClearScheduled;
    }

    private sealed record TextJob(long Version, int RegionId, string SourceText, string TranslationText, long CapturedTicks, double OcrMs, System.Drawing.Rectangle CaptureArea);

    private readonly IOcrEngine _ocr;
    private readonly TranslationResolver _resolver;
    private readonly IOverlaySink _overlay;
    private readonly ChangeDetector _detector;
    private readonly PipelineOptions _opt;
    private readonly Action<string>? _log;
    private readonly ConcurrentDictionary<int, RegionState> _regions = new();
    private readonly LatestQueue<Frame> _detectQ, _ocrQ;
    private readonly LatestQueue<TextJob> _translateQ;
    private readonly CancellationTokenSource _stop = new();
    private Task[] _workers = Array.Empty<Task>();
    private long _submitted, _stale, _restarts, _shown;

    public event Action<LatencyReport>? Latency;
    /// <summary>(regionId, raw OCR, normalized OCR, source text, translator input, decision).</summary>
    public event Action<int, string, string, string, string, string>? OcrObserved;
    /// <summary>(regionId, recognized English text, Arabic result) — for the UI and the history file.</summary>
    public event Action<int, string, string>? Translated;

    public TranslationPipeline(IOcrEngine ocr, TranslationResolver resolver, IOverlaySink overlay,
        PipelineOptions? options = null, Action<string>? log = null)
    {
        _ocr = ocr; _resolver = resolver; _overlay = overlay; _log = log;
        _opt = options ?? new PipelineOptions();
        _detector = new ChangeDetector(_opt.ChangeThreshold);
        _detectQ = new LatestQueue<Frame>(_opt.DetectQueueCapacity);
        _ocrQ = new LatestQueue<Frame>(_opt.OcrQueueCapacity);
        _translateQ = new LatestQueue<TextJob>(_opt.TranslateQueueCapacity);
    }

    public PipelineStats Stats => new(
        Interlocked.Read(ref _submitted),
        _detectQ.Dropped + _ocrQ.Dropped + _translateQ.Dropped,
        Interlocked.Read(ref _stale), Interlocked.Read(ref _restarts), Interlocked.Read(ref _shown));

    public void Start()
    {
        if (_workers.Length != 0) return;
        _workers = new[]
        {
            Task.Run(() => Supervise("detect", DetectLoop)),
            Task.Run(() => Supervise("ocr", OcrLoop)),
            Task.Run(() => Supervise("translate", TranslateLoop)),
        };
    }

    /// <summary>Called by the capture thread. O(1), never blocks, never throws.</summary>
    public void Submit(Frame frame)
    {
        Interlocked.Increment(ref _submitted);
        _detectQ.Offer(frame);
    }

    private long VersionOf(RegionState st) => Interlocked.Read(ref st.Version);

    /// <summary>Marks the text as changed: older translations of this region are cancelled and become stale.</summary>
    private (long Version, CancellationToken Token) NewVersion(RegionState st)
    {
        lock (st)
        {
            st.Cts.Cancel();
            st.Cts = new CancellationTokenSource();
            return (Interlocked.Increment(ref st.Version), st.Cts.Token);
        }
    }

    private async Task DetectLoop(CancellationToken ct)
    {
        while (true)
        {
            var f = await _detectQ.TakeAsync(ct).ConfigureAwait(false);
            var changed = _regions.GetOrAdd(f.RegionId, _ => new RegionState());
            long now = Stopwatch.GetTimestamp();
            bool visualChange = _detector.HasChanged(f);
            if (visualChange)
                Interlocked.Exchange(ref changed.LastChange, now);

            // Use a bounded, fixed OCR cadence instead of submitting every visually changing
            // animation frame. This guarantees fresh-frame OCR even when the game is constantly
            // animating, while preventing a busy scene from flooding the OCR queue.
            long lastOcr = Interlocked.Read(ref changed.LastOcrTicks);
            long refreshTicks = Math.Max(1, (long)(_opt.OcrRefreshInterval.TotalSeconds * Stopwatch.Frequency));
            bool refreshDue = lastOcr == 0 || (now - lastOcr) >= refreshTicks;

            // Never delay a real visual change: it may be a newly opened dialogue or menu.
            // The bounded queue drops obsolete frames, so rapid animation cannot build an
            // unbounded backlog. The timer is only the fallback for subtle changes that the
            // pixel detector misses.
            if (!visualChange && !refreshDue) continue;
            Interlocked.Exchange(ref changed.LastOcrTicks, now);
            _ocrQ.Offer(f);                              // latest captured frame wins; OCR stays off the game thread
        }
    }

    private async Task OcrLoop(CancellationToken ct)
    {
        while (true)
        {
            var f = await _ocrQ.TakeAsync(ct).ConfigureAwait(false);
            var st = _regions.GetOrAdd(f.RegionId, _ => new RegionState());

            string raw;
            var sw = Stopwatch.StartNew();
            try { raw = await _ocr.RecognizeAsync(f, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { _log?.Invoke($"OCR failed: {ex.Message}"); continue; }
            var ocrMs = sw.Elapsed.TotalMilliseconds;

            var text = TextNormalizer.Normalize(raw);
            if (!TextQuality.LooksLikeRegionText(text) || SpeakerTextParser.IsSpeakerCue(text))
            {
                try { OcrObserved?.Invoke(f.RegionId, raw, text, "", "", "rejected-quality"); } catch { }
                text = "";       // garbage and standalone speaker labels are not dialogue
            }
            if (text.Length == 0)
            {
                // do NOT clear at once: the text is probably still there and only this read failed
                if (Volatile.Read(ref st.EmptySince) == 0) Volatile.Write(ref st.EmptySince, Stopwatch.GetTimestamp());
                if (st.LastOcrText != null && Interlocked.Exchange(ref st.ClearScheduled, 1) == 0)
                    _ = ClearLaterAsync(st, f.RegionId, ct);
                continue;
            }
            Volatile.Write(ref st.EmptySince, 0);
            if (st.LastOcrText != null &&
                string.Equals(text, st.LastOcrText, StringComparison.OrdinalIgnoreCase))
            {
                st.JitterCandidateText = null;
                st.JitterCandidateReadCount = 0;
                try { OcrObserved?.Invoke(f.RegionId, raw, text, text, "", "unchanged-text"); } catch { }
                continue; // the scene may have moved, but the recognized words are identical
            }
            if (st.LastOcrText != null && TextQuality.IsJitterOf(text, st.LastOcrText))
            {
                // A one-character OCR wobble is usually noise, but a real subtitle can
                // differ by one letter. Ignore only the first occurrence; if the same
                // alternative is read again, treat it as a genuine text update.
                if (string.Equals(st.JitterCandidateText, text, StringComparison.OrdinalIgnoreCase))
                    st.JitterCandidateReadCount++;
                else
                {
                    st.JitterCandidateText = text;
                    st.JitterCandidateReadCount = 1;
                }

                if (st.JitterCandidateReadCount < 2)
                {
                    try { OcrObserved?.Invoke(f.RegionId, raw, text, text, "", "ignored-jitter"); } catch { }
                    continue;
                }
            }

            st.JitterCandidateText = null;
            st.JitterCandidateReadCount = 0;
            st.LastOcrText = text;
            var (version, token) = NewVersion(st);
            var sourceText = BuildJobText(st, text);
            var translationText = SpeakerTextParser.GetTranslationBody(sourceText);
            try { OcrObserved?.Invoke(f.RegionId, raw, text, sourceText, translationText, "queued"); } catch { }
            _ = SettleAndQueueAsync(st, version, f.RegionId, sourceText, translationText, f.CapturedTicks, ocrMs, f.CaptureArea, token, ct);
        }
    }

    private async Task ClearLaterAsync(RegionState st, int regionId, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                while (true)
                {
                    long since = Volatile.Read(ref st.EmptySince);
                    if (since == 0) break;                                   // text came back
                    long now = Stopwatch.GetTimestamp();
                    double emptyFor = (double)(now - since) / Stopwatch.Frequency;
                    double quietFor = (double)(now - Interlocked.Read(ref st.LastChange)) / Stopwatch.Frequency;
                    double wait = Math.Max(_opt.ClearDelay.TotalSeconds - emptyFor, _opt.MotionHold.TotalSeconds - quietFor);
                    var remaining = TimeSpan.FromSeconds(wait);
                    if (remaining <= TimeSpan.Zero)
                    {
                        st.LastOcrText = null;
                        NewVersion(st);
                        if (st.Shown != null) { st.Shown = null; SafeClear(regionId); }
                        Volatile.Write(ref st.EmptySince, 0);
                        break;
                    }
                    await Task.Delay(remaining, stop).ConfigureAwait(false);
                }
                Interlocked.Exchange(ref st.ClearScheduled, 0);
                // a new "empty" period may have started while we were finishing
                if (Volatile.Read(ref st.EmptySince) == 0 || Interlocked.Exchange(ref st.ClearScheduled, 1) != 0) break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log?.Invoke("Clear failed: " + ex.Message); }
        finally { Interlocked.Exchange(ref st.ClearScheduled, 0); }
    }

    private string BuildJobText(RegionState st, string text)
    {
        long now = Stopwatch.GetTimestamp();
        string jobText = text;
        var prev = st.SentenceSoFar;
        if (_opt.MergeContinuations && prev != null
            && (now - st.SentenceTicks) < 30 * Stopwatch.Frequency
            && SentenceRules.LooksLikeContinuation(prev, text))
        {
            jobText = prev + " " + text;
            if (jobText.Length > 400) jobText = text;
        }
        st.SentenceSoFar = SentenceRules.EndsSentence(jobText) ? null : jobText;
        st.SentenceTicks = now;
        return jobText;
    }

    private async Task SettleAndQueueAsync(RegionState st, long version, int regionId, string sourceText, string translationText,
        long capturedTicks, double ocrMs, System.Drawing.Rectangle captureArea, CancellationToken regionTok, CancellationToken stop)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(regionTok, stop);
            if (_opt.SettleDelay > TimeSpan.Zero)
                await Task.Delay(_opt.SettleDelay, linked.Token).ConfigureAwait(false);
            if (VersionOf(st) != version) { Interlocked.Increment(ref _stale); return; }
            _translateQ.Offer(new TextJob(version, regionId, sourceText, translationText, capturedTicks, ocrMs, captureArea));
        }
        catch (OperationCanceledException) { Interlocked.Increment(ref _stale); }  // text changed while settling
        catch (Exception ex) { _log?.Invoke("Settle failed: " + ex.Message); }
    }

    private async Task TranslateLoop(CancellationToken ct)
    {
        while (true)
        {
            var job = await _translateQ.TakeAsync(ct).ConfigureAwait(false);
            if (!_regions.TryGetValue(job.RegionId, out var st)) continue;
            if (VersionOf(st) != job.Version) { Interlocked.Increment(ref _stale); continue; }
            CancellationToken regionTok;
            lock (st) regionTok = st.Cts.Token;

            (string Text, bool Instant) result;
            var sw = Stopwatch.StartNew();
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(regionTok, ct);
                result = await _resolver.ResolveAsync(job.TranslationText, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { Interlocked.Increment(ref _stale); continue; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log?.Invoke($"Translation failed: {ex.Message}");
                if (VersionOf(st) == job.Version) st.LastOcrText = null; // allow a retry the next time the text is read
                continue;
            }
            if (VersionOf(st) != job.Version) { Interlocked.Increment(ref _stale); continue; }
            if (string.IsNullOrWhiteSpace(result.Text) || result.Text == st.Shown) continue; // no redundant redraw

            st.Shown = result.Text;
            try { _overlay.Show(job.RegionId, result.Text, job.SourceText, job.CaptureArea); Interlocked.Increment(ref _shown); }
            catch (Exception ex) { _log?.Invoke($"Overlay failed: {ex.Message}"); }

            var total = (Stopwatch.GetTimestamp() - job.CapturedTicks) * 1000.0 / Stopwatch.Frequency;
            Latency?.Invoke(new LatencyReport(job.RegionId, job.OcrMs, sw.Elapsed.TotalMilliseconds, total, result.Instant));
            try { Translated?.Invoke(job.RegionId, job.SourceText, result.Text); } catch { /* a UI subscriber must never break the worker */ }
        }
    }

    private void SafeClear(int regionId)
    {
        try { _overlay.Clear(regionId); } catch (Exception ex) { _log?.Invoke($"Overlay clear failed: {ex.Message}"); }
    }

    /// <summary>Restarts a crashed worker without affecting the others or the game.</summary>
    private async Task Supervise(string name, Func<CancellationToken, Task> body)
    {
        var ct = _stop.Token;
        while (!ct.IsCancellationRequested)
        {
            try { await body(ct).ConfigureAwait(false); return; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _restarts);
                _log?.Invoke($"Worker '{name}' crashed: {ex.Message}. Restarting.");
                try { await Task.Delay(_opt.RestartBackoff, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _detectQ.Complete(); _ocrQ.Complete(); _translateQ.Complete();
        try { await Task.WhenAll(_workers).ConfigureAwait(false); } catch { /* workers already log their own failures */ }
        foreach (var r in _regions.Values) r.Cts.Cancel();
        _stop.Dispose();
    }
}

public static class SentenceRules
{
    public static bool EndsSentence(string s)
    {
        s = s.TrimEnd();
        return s.Length > 0 && ".!?…:\"”»".IndexOf(s[^1]) >= 0;
    }

    /// <summary>True when <paramref name="next"/> looks like the rest of an unfinished sentence <paramref name="prev"/>.</summary>
    public static bool LooksLikeContinuation(string prev, string next)
    {
        if (EndsSentence(prev) || prev.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 3) return false;
        var first = next.FirstOrDefault(char.IsLetter);
        if (first == default || !char.IsLower(first)) return false;
        return !next.Contains(prev, StringComparison.OrdinalIgnoreCase) && !prev.Contains(next, StringComparison.OrdinalIgnoreCase);
    }
}

