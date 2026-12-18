using System.Diagnostics;
using System.Drawing;
using System.Threading.Channels;

namespace Flafyo.Core;

public sealed class ScreenPipelineOptions
{
    public TimeSpan Interval { get; init; } = TimeSpan.FromMilliseconds(700);
    /// <summary>Wait briefly for a scene to settle, but do not let subtle idle animation delay OCR for seconds.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromMilliseconds(250);
    /// <summary>Force a scan periodically even when idle animation keeps changing pixels.</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMilliseconds(1200);
    /// <summary>Keep the last good translation through intermittent OCR misses caused by animation or blur.</summary>
    public TimeSpan ClearDelay { get; init; } = TimeSpan.FromSeconds(6);
    /// <summary>Periodic OCR safety scan to catch small text changes missed by pixel-difference detection.</summary>
    public TimeSpan RefreshInterval { get; init; } = TimeSpan.FromMilliseconds(1500);
    /// <summary>Wait for OCR text to stop changing before sending it to the translator.</summary>
    public TimeSpan TextSettleDelay { get; init; } = TimeSpan.FromMilliseconds(250);
    /// <summary>false = scan only when <see cref="ScreenPipeline.ScanNow"/> is called (hotkey).</summary>
    public bool Continuous { get; init; } = true;
    public double ChangeThreshold { get; init; } = 2.0;
    public int MaxBlocks { get; init; } = 40;
}

/// <summary>
/// Whole-screen mode: grab the screen, find every text block with its position, translate each block separately and show
/// each translation on top of its own block. One background worker; the game never waits for it.
/// </summary>
public sealed class ScreenPipeline : IAsyncDisposable
{
    private readonly IScreenGrabber _grabber;
    private readonly IOcrLayoutEngine _ocr;
    private readonly TranslationResolver _resolver;
    private readonly IScreenOverlay _overlay;
    private readonly Func<Rectangle> _area;
    private readonly ScreenPipelineOptions _opt;
    private readonly Action<string>? _log;
    private readonly ChangeDetector _detector;
    private readonly CancellationTokenSource _stop = new();
    private Task? _worker;
    private Task[] _translationWorkers = Array.Empty<Task>();
    private int _force;
    // OCR owns the zone state. A FIFO queue schedules one latest pending translation per zone.
    private readonly List<ZoneTranslation> _zones = new();
    private readonly Queue<ZoneTranslation> _translationQueue = new();
    private readonly object _zoneGate = new();
    // A binary signal wakes workers without allowing semaphore counts to grow with queued frames.
    private readonly SemaphoreSlim _translationQueueSignal = new(0, 1);
    // Overlay snapshots are versioned so an older completion cannot overwrite a newer screen state.
    private readonly object _publishGate = new();
    private long _snapshotVersion;
    private long _publishedSnapshotVersion;
    private long _emptySince;
    private Frame? _lastFrame;
    private long _lastScanOfferTicks;

    private sealed class ZoneTranslation
    {
        public required ScreenBlock Block { get; set; }
        public required string Arabic { get; set; }
        public long LastChangedTicks { get; set; }
        public long MissingSinceTicks { get; set; }
        public string? CandidateText { get; set; }
        public int StableReadCount { get; set; }
        public int MissingReadCount { get; set; }
        public string? PendingText { get; set; }
        public string? TranslatedSourceText { get; set; }
        public bool IsQueued { get; set; }
        public bool IsTranslating { get; set; }
    }

    public long DroppedFrames { get; private set; }

    public event Action<IReadOnlyList<TranslatedBlock>>? Updated;
    /// <summary>(text lines read by OCR, blocks after grouping, OCR milliseconds) after every scan - shows what the program really saw.</summary>
    public event Action<int, int, double>? Scanned;
    /// <summary>Recognized OCR lines and grouped text blocks for local diagnostics.</summary>
    public event Action<IReadOnlyList<OcrTextLine>, IReadOnlyList<ScreenBlock>>? OcrDiagnosed;
    /// <summary>Per-scan timing: OCR, translation, and total elapsed milliseconds. Useful for measuring live-mode performance on real games.</summary>
    public event Action<int, int, double, double, double>? Performance;
    /// <summary>Active translation workers, queued screen zones, and dropped capture frames.</summary>
    public event Action<int, int, long>? QueueMetrics;
    public int Scans { get; private set; }

    public ScreenPipeline(IScreenGrabber grabber, IOcrLayoutEngine ocr, TranslationResolver resolver, IScreenOverlay overlay,
        Func<Rectangle> area, ScreenPipelineOptions? options = null, Action<string>? log = null)
    {
        _grabber = grabber; _ocr = ocr; _resolver = resolver; _overlay = overlay; _area = area; _log = log;
        _opt = options ?? new ScreenPipelineOptions();
        // Whole-screen subtitles can change in a tiny part of a 1080p frame. Keep the default coarse
        // detector for region mode, but use a denser grid and one changed cell in this pipeline.
        _detector = new ChangeDetector(_opt.ChangeThreshold, gridX: 128, gridY: 72, blockDelta: 8, minChangedBlocks: 1);
    }

    public void Start()
    {
        if (_worker != null) return;
        var ct = _stop.Token;
        _translationWorkers = Enumerable.Range(0, 2)
            .Select(_ => Task.Run(() => TranslationWorkerAsync(ct)))
            .ToArray();
        _worker = Task.Run(() => Supervise());
    }

    /// <summary>Scan right now (hotkey), ignoring the settle delay.</summary>
    public void ScanNow() => Interlocked.Exchange(ref _force, 1);

    private static double Seconds(long from, long to) => (double)(to - from) / Stopwatch.Frequency;

    private async Task Supervise()
    {
        var ct = _stop.Token;
        while (!ct.IsCancellationRequested)
        {
            try { await Run(ct).ConfigureAwait(false); return; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _log?.Invoke("Screen worker crashed: " + ex.Message + ". Restarting.");
                try { await Task.Delay(1000, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task Run(CancellationToken ct)
    {
        var latest = new LatestQueue<FrameWork>(1);
        var consumer = ConsumeLatestAsync(latest, ct);
        try
        {
            await CaptureLoopAsync(latest, ct).ConfigureAwait(false);
        }
        finally
        {
            latest.Complete();
            try { await consumer.ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }
    }

    private sealed record FrameWork(Frame Frame);

    private async Task CaptureLoopAsync(LatestQueue<FrameWork> latest, CancellationToken ct)
    {
        Frame? pending = null;
        long changedAt = 0, firstChangeAt = 0;
        while (!ct.IsCancellationRequested)
        {
            bool forced = Interlocked.Exchange(ref _force, 0) == 1;
            Frame? got = null;
            if (_opt.Continuous || forced || pending != null)
            {
                if (_grabber.TryGrab(_area(), out var fr)) { got = fr; _lastFrame = fr; }
                else if (_grabber.LastError != null) _log?.Invoke("Capture: " + _grabber.LastError);
            }
            long now = Stopwatch.GetTimestamp();

            if (forced)
            {
                var frame = got ?? _lastFrame;
                if (frame != null)
                {
                    _detector.HasChanged(frame);
                    pending = null;
                    OfferLatest(latest, frame);
                }
            }
            else
            {
                if (got != null && _detector.HasChanged(got))
                {
                    if (pending == null) firstChangeAt = now;
                    changedAt = now;
                    pending = got;
                }
                if (pending != null)
                {
                    bool settled = Seconds(changedAt, now) >= _opt.Settle.TotalSeconds;
                    bool maxed = Seconds(firstChangeAt, now) >= _opt.MaxWait.TotalSeconds;
                    if (settled || maxed)
                    {
                        var frame = pending;
                        pending = null;
                        OfferLatest(latest, frame);
                        Interlocked.Exchange(ref _lastScanOfferTicks, now);
                    }
                }

                // Pixel-difference detection can miss subtle subtitle changes. Re-scan the
                // most recent captured frame periodically, even if the sampled pixels look stable.
                long lastOffer = Interlocked.Read(ref _lastScanOfferTicks);
                if (lastOffer != 0 && pending == null && _lastFrame != null &&
                    Seconds(lastOffer, now) >= _opt.RefreshInterval.TotalSeconds)
                {
                    OfferLatest(latest, _lastFrame);
                    Interlocked.Exchange(ref _lastScanOfferTicks, now);
                }
            }

            long since = Interlocked.Read(ref _emptySince);
            if (since != 0 && Seconds(since, Stopwatch.GetTimestamp()) >= _opt.ClearDelay.TotalSeconds)
            {
                Interlocked.Exchange(ref _emptySince, 0);
                long clearVersion;
                lock (_zoneGate)
                {
                    _zones.Clear();
                    _translationQueue.Clear();
                    clearVersion = ++_snapshotVersion;
                }
                PublishSnapshot(new List<TranslatedBlock>(), _area(), clearVersion);
                ReportQueueMetrics();
            }

            await Task.Delay(_opt.Interval, ct).ConfigureAwait(false);
        }
    }

    private void OfferLatest(LatestQueue<FrameWork> latest, Frame frame)
    {
        latest.Offer(new FrameWork(frame));
        DroppedFrames = latest.Dropped;
    }

    private async Task ConsumeLatestAsync(LatestQueue<FrameWork> latest, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            FrameWork work;
            try { work = await latest.TakeAsync(ct).ConfigureAwait(false); }
            catch (ChannelClosedException) { return; }

            try
            {
                // New animation frames replace queued work, but never cancel an OCR/translation already in progress.
                await ScanAsync(work.Frame, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        }
    }

    private void ReportPerformance(int lines, int blocks, double ocrMs, Stopwatch total, Stopwatch? translation)
    {
        try { Performance?.Invoke(lines, blocks, ocrMs, translation?.Elapsed.TotalMilliseconds ?? 0, total.Elapsed.TotalMilliseconds); }
        catch { /* diagnostics must never interrupt the game translation worker */ }
    }

    private async Task ScanAsync(Frame frame, CancellationToken ct)
    {
        var total = Stopwatch.StartNew();
        Scans++;
        byte max = 0;
        for (int i = 0; i < frame.Gray.Length; i += 97) if (frame.Gray[i] > max) max = frame.Gray[i];
        if (max < 8)
        {
            // A black frame (common during fullscreen scene transitions) is an empty scene,
            // not a valid OCR result. Start the normal grace timer so stale translations clear.
            if (Interlocked.Read(ref _emptySince) == 0)
                Interlocked.Exchange(ref _emptySince, Stopwatch.GetTimestamp());
            _log?.Invoke("الصورة سودة: اللعبة غالبًا Fullscreen. غيّر طريقة التصوير لـ «متقدم» أو شغّل اللعبة Borderless.");
            return;
        }

        IReadOnlyList<OcrTextLine> lines;
        var sw = Stopwatch.StartNew();
        try { lines = await _ocr.RecognizeLayoutAsync(frame, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { _log?.Invoke("OCR failed: " + ex.Message); return; }

        var ocrMs = sw.Elapsed.TotalMilliseconds;
        var blocks = BlockBuilder.BuildForWholeScreen(lines).Take(_opt.MaxBlocks).ToList();
        try { OcrDiagnosed?.Invoke(lines, blocks); } catch { }
        try { Scanned?.Invoke(lines.Count, blocks.Count, ocrMs); } catch { }
        // A successful OCR pass is a trustworthy snapshot, including when it finds no text.
        // Black/failed captures are handled separately and retain their short grace period.
        Interlocked.Exchange(ref _emptySince, 0);

        var area = _area();
        var translation = Stopwatch.StartNew();
        bool overlayChanged = false;
        List<TranslatedBlock>? snapshot = null;
        long snapshotVersion = 0;
        var claimedZones = new HashSet<ZoneTranslation>();
        long nowTicks = Stopwatch.GetTimestamp();

        // OCR is the time-critical path. Record changed text immediately, then resolve it
        // independently so a slow translator cannot stop the next frame from being scanned.
        lock (_zoneGate)
        {
            foreach (var block in blocks)
            {
                ct.ThrowIfCancellationRequested();
                var zone = FindZone(block, claimedZones);
                if (zone != null)
                {
                    claimedZones.Add(zone);
                    zone.MissingSinceTicks = 0;
                    zone.MissingReadCount = 0;
                    var currentText = TextNormalizer.Normalize(block.Text);
                    bool sameCandidate = string.Equals(zone.CandidateText, currentText, StringComparison.OrdinalIgnoreCase)
                        || (zone.CandidateText != null && TextQuality.IsJitterOf(zone.CandidateText, currentText));
                    if (sameCandidate)
                    {
                        zone.StableReadCount++;
                    }
                    else
                    {
                        // A new or partial OCR string invalidates any older in-flight translation.
                        zone.CandidateText = currentText;
                        zone.StableReadCount = 1;
                        zone.PendingText = null;
                        zone.LastChangedTicks = nowTicks;
                    }

                    string stableText = zone.CandidateText ?? currentText;
                    if (string.Equals(zone.PendingText, stableText, StringComparison.OrdinalIgnoreCase))
                    {
                        zone.Block = block;
                        continue;
                    }

                    if (string.Equals(zone.TranslatedSourceText, stableText, StringComparison.OrdinalIgnoreCase))
                    {
                        // If the scene returns to a previously translated value, cancel obsolete queued text.
                        zone.PendingText = null;
                        if (HasMeaningfulGeometryChange(zone.Block, block))
                            overlayChanged = true;
                        zone.Block = block;
                        continue;
                    }

                    zone.Block = block;
                    // Require the same OCR text in two independent scans. A short debounce alone
                    // cannot prove stability when OCR refreshes much less often.
                    if (zone.StableReadCount < (_opt.Continuous ? 2 : 1))
                        continue;

                    zone.PendingText = stableText;
                    zone.LastChangedTicks = nowTicks;
                    EnqueueTranslationLocked(zone);
                }
                else
                {
                    var currentText = TextNormalizer.Normalize(block.Text);
                    zone = new ZoneTranslation
                    {
                        Block = block,
                        Arabic = "",
                        CandidateText = currentText,
                        StableReadCount = _opt.Continuous ? 1 : 2,
                        LastChangedTicks = nowTicks
                    };
                    _zones.Add(zone);
                    claimedZones.Add(zone);
                    if (!_opt.Continuous)
                    {
                        // On-demand mode is explicitly user-triggered; do not wait for a second scan.
                        zone.PendingText = currentText;
                        EnqueueTranslationLocked(zone);
                    }
                    // Continuous mode confirms the first candidate on a second independent OCR scan.
                }
            }

            // A successful OCR pass is a fresh view of the screen. Remove any zone that
            // was not found in this pass, even if other text remains elsewhere on screen.
            // This also prevents an old translation from lingering after its source text disappears.
            var missingZones = _zones.Where(zone => !claimedZones.Contains(zone)).ToList();
            // A single imperfect OCR frame must not make a subtitle flicker off.
            // Keep its last good translation briefly; remove it only after a sustained miss.
            foreach (var missingZone in missingZones)
            {
                if (missingZone.MissingSinceTicks == 0)
                    missingZone.MissingSinceTicks = nowTicks;
                missingZone.MissingReadCount++;
                double missingGrace = Math.Max(2.0, _opt.RefreshInterval.TotalSeconds * 3.0);
                if (missingZone.MissingReadCount < 3 ||
                    Seconds(missingZone.MissingSinceTicks, nowTicks) < missingGrace)
                    continue;
                if (!string.IsNullOrWhiteSpace(missingZone.Arabic))
                    overlayChanged = true;
                _zones.Remove(missingZone);
            }

            // Bound the number of tracked screen zones as well as queued work.
            // Oldest zones are evicted first; active workers safely discard stale results.
            int maxZones = Math.Max(1, _opt.MaxBlocks) * 2;
            if (_zones.Count > maxZones)
            {
                int excess = _zones.Count - maxZones;
                var evicted = _zones.OrderBy(z => z.LastChangedTicks).Take(excess).ToList();
                foreach (var zone in evicted)
                {
                    if (!string.IsNullOrWhiteSpace(zone.Arabic)) overlayChanged = true;
                    _zones.Remove(zone);
                }
            }
            PruneQueuedZonesLocked();

            if (overlayChanged)
            {
                snapshot = BuildVisibleSnapshotLocked();
                snapshotVersion = ++_snapshotVersion;
            }
        }

        translation.Stop();
        ReportPerformance(lines.Count, blocks.Count, ocrMs, total, translation);
        if (snapshot != null)
            PublishSnapshot(snapshot, area, snapshotVersion);
        ReportQueueMetrics();
    }

    private void EnqueueTranslationLocked(ZoneTranslation zone)
    {
        if (zone.IsQueued || zone.IsTranslating || string.IsNullOrWhiteSpace(zone.PendingText))
            return;
        zone.IsQueued = true;
        _translationQueue.Enqueue(zone);
        SignalTranslationQueueLocked();
    }

    private void SignalTranslationQueueLocked()
    {
        if (_translationQueue.Count > 0 && _translationQueueSignal.CurrentCount == 0)
            _translationQueueSignal.Release();
    }

    private void PruneQueuedZonesLocked()
    {
        if (_translationQueue.Count == 0) return;
        var keep = new List<ZoneTranslation>();
        while (_translationQueue.Count > 0)
        {
            var zone = _translationQueue.Dequeue();
            if (_zones.Contains(zone) && zone.IsQueued && !string.IsNullOrWhiteSpace(zone.PendingText))
                keep.Add(zone);
            else
                zone.IsQueued = false; // allow a later OCR change to enqueue this zone again.
        }
        foreach (var zone in keep) _translationQueue.Enqueue(zone);
        SignalTranslationQueueLocked();
    }

    private List<TranslatedBlock> BuildVisibleSnapshotLocked() =>
        _zones.Where(zone => !string.IsNullOrWhiteSpace(zone.Arabic))
            .OrderBy(zone => zone.Block.Box.Y)
            .ThenBy(zone => zone.Block.Box.X)
            .Select(zone => new TranslatedBlock(zone.Block, zone.Arabic))
            .ToList();

    private async Task TranslationWorkerAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await _translationQueueSignal.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }

            ZoneTranslation? zone = null;
            string? text = null;
            lock (_zoneGate)
            {
                while (_translationQueue.Count > 0)
                {
                    var candidate = _translationQueue.Dequeue();
                    candidate.IsQueued = false;
                    if (!_zones.Contains(candidate) || candidate.IsTranslating ||
                        string.IsNullOrWhiteSpace(candidate.PendingText))
                        continue;
                    candidate.IsTranslating = true;
                    zone = candidate;
                    text = candidate.PendingText;
                    break;
                }
                SignalTranslationQueueLocked();
            }

            if (zone == null || text == null) continue;

            // Debounce OCR text independently of frame settling. A frame can be visually
            // stable while Windows OCR is still returning a partial dialogue line.
            if (_opt.TextSettleDelay > TimeSpan.Zero)
            {
                try { await Task.Delay(_opt.TextSettleDelay, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            }

            bool stillCurrent;
            lock (_zoneGate)
            {
                stillCurrent = _zones.Contains(zone) &&
                    string.Equals(zone.PendingText, text, StringComparison.OrdinalIgnoreCase);
                if (!stillCurrent)
                {
                    zone.IsTranslating = false;
                    if (_zones.Contains(zone) && !string.IsNullOrWhiteSpace(zone.PendingText))
                        EnqueueTranslationLocked(zone);
                }
            }
            if (!stillCurrent)
            {
                ReportQueueMetrics();
                continue;
            }

            ReportQueueMetrics();

            string? arabic = null;
            bool cancelled = false;
            try { arabic = (await _resolver.ResolveAsync(text, ct).ConfigureAwait(false)).Text; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { cancelled = true; }
            catch (Exception ex) { _log?.Invoke("Translation failed: " + ex.Message); }

            List<TranslatedBlock>? visible = null;
            long version = 0;
            Rectangle publishArea = default;
            lock (_zoneGate)
            {
                zone.IsTranslating = false;
                if (!cancelled && _zones.Contains(zone))
                {
                    if (string.Equals(zone.PendingText, text, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrWhiteSpace(arabic))
                        {
                            zone.Arabic = arabic;
                            zone.TranslatedSourceText = text;
                            zone.PendingText = null;
                            visible = BuildVisibleSnapshotLocked();
                            version = ++_snapshotVersion;
                            publishArea = _area();
                        }
                        else
                        {
                            // Empty and failed results are retried on the next OCR refresh.
                            zone.PendingText = null;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(zone.PendingText))
                        EnqueueTranslationLocked(zone);
                }
                SignalTranslationQueueLocked();
            }

            ReportQueueMetrics();
            if (cancelled) return;
            if (visible != null)
                PublishSnapshot(visible, publishArea, version);
        }
    }

    private void ReportQueueMetrics()
    {
        int active;
        int queued;
        lock (_zoneGate)
        {
            active = _zones.Count(zone => zone.IsTranslating);
            queued = _translationQueue.Count;
        }
        try { QueueMetrics?.Invoke(active, queued, DroppedFrames); }
        catch { /* diagnostics must never interrupt screen translation */ }
    }

    private ZoneTranslation? FindZone(ScreenBlock block, HashSet<ZoneTranslation> claimedZones)
    {
        ZoneTranslation? best = null;
        double bestDistance = double.MaxValue;
        string incomingText = TextNormalizer.Normalize(block.Text);
        foreach (var candidate in _zones)
        {
            if (claimedZones.Contains(candidate)) continue;
            var a = candidate.Block.Box;
            var b = block.Box;
            double dx = Math.Abs((a.X + a.Width / 2d) - (b.X + b.Width / 2d));
            double dy = Math.Abs((a.Y + a.Height / 2d) - (b.Y + b.Height / 2d));
            double width = Math.Max(a.Width, b.Width);
            double height = Math.Max(a.Height, b.Height);
            string? previousText = candidate.CandidateText;
            bool sameText = previousText != null &&
                (string.Equals(previousText, incomingText, StringComparison.OrdinalIgnoreCase)
                 || TextQuality.IsJitterOf(previousText, incomingText));

            // When the OCR text is unchanged, follow that text zone across camera pans,
            // subtle scene motion and box-position jitter. Text identity is stronger evidence
            // than pixel geometry; the nearest matching zone wins when identical captions recur.
            double maxX = sameText
                ? Math.Max(520, width * 3.0)
                : Math.Max(64, Math.Min(240, width * 0.65));
            double maxY = sameText
                ? Math.Max(260, height * 6.0)
                : Math.Max(12, Math.Min(22, height * 0.65));
            if (!sameText && candidate.Block.Kind != block.Kind) continue;
            if (dx > maxX || dy > maxY) continue;

            double distance = (dx / maxX) + (dy / maxY);
            if (sameText) distance -= 4.0; // prefer text identity over a nearby, unrelated zone
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }
        return best;
    }

    private static bool HasMeaningfulGeometryChange(ScreenBlock previous, ScreenBlock current)
    {
        var a = previous.Box;
        var b = current.Box;
        return Math.Abs(a.X - b.X) > 18 ||
               Math.Abs(a.Y - b.Y) > 18 ||
               Math.Abs(a.Width - b.Width) > 24 ||
               Math.Abs(a.Height - b.Height) > 10 ||
               Math.Abs(previous.LineHeight - current.LineHeight) > 4;
    }

    private void PublishSnapshot(List<TranslatedBlock> blocks, Rectangle area, long version)
    {
        lock (_publishGate)
        {
            if (version <= _publishedSnapshotVersion) return;
            _publishedSnapshotVersion = version;

            if (blocks.Count > 0)
            {
                var copy = blocks.ToList();
                try { _overlay.Show(copy, area); } catch (Exception ex) { _log?.Invoke("Overlay failed: " + ex.Message); }
                try { Updated?.Invoke(copy); } catch (Exception ex) { _log?.Invoke("Overlay update event failed: " + ex.Message); }
            }
            else
            {
                try { _overlay.Clear(); } catch (Exception ex) { _log?.Invoke("Overlay clear failed: " + ex.Message); }
                try { Updated?.Invoke(Array.Empty<TranslatedBlock>()); } catch (Exception ex) { _log?.Invoke("Overlay clear event failed: " + ex.Message); }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_worker != null)
        {
            try { await _worker.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        if (_translationWorkers.Length > 0)
        {
            try { await Task.WhenAll(_translationWorkers).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _translationQueueSignal.Dispose();
        _stop.Dispose();
    }
}
