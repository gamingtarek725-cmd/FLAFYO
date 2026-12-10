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
    private int _force;
    // Each stable screen area is tracked independently. Unchanged zones keep their existing translation.
    private readonly List<ZoneTranslation> _zones = new();
    private readonly object _zoneGate = new();
    // Translation work must never hold up capture/OCR. Keep a small concurrency bound for local engines.
    private readonly SemaphoreSlim _translationSlots = new(2, 2);
    // Track every detached resolver operation so shutdown can cancel and await them.
    private readonly HashSet<Task> _resolverTasks = new();
    private long _emptySince;
    private Frame? _lastFrame;
    private long _lastScanOfferTicks;

    private sealed class ZoneTranslation
    {
        public required ScreenBlock Block { get; set; }
        public required string Arabic { get; set; }
        public long LastChangedTicks { get; set; }
        public string? PendingText { get; set; }
        public string? TranslatedSourceText { get; set; }
    }

    public long DroppedFrames { get; private set; }

    public event Action<IReadOnlyList<TranslatedBlock>>? Updated;
    /// <summary>(text lines read by OCR, blocks after grouping, OCR milliseconds) after every scan - shows what the program really saw.</summary>
    public event Action<int, int, double>? Scanned;
    /// <summary>Per-scan timing: OCR, translation, and total elapsed milliseconds. Useful for measuring live-mode performance on real games.</summary>
    public event Action<int, int, double, double, double>? Performance;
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

    public void Start() => _worker ??= Task.Run(() => Supervise());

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
                lock (_zoneGate) _zones.Clear();
                try { _overlay.Clear(); } catch (Exception ex) { _log?.Invoke("Overlay clear failed: " + ex.Message); }
                Updated?.Invoke(Array.Empty<TranslatedBlock>());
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
        var blocks = BlockBuilder.Build(lines).Take(_opt.MaxBlocks).ToList();
        try { Scanned?.Invoke(lines.Count, blocks.Count, ocrMs); } catch { }
        if (blocks.Count == 0)
        {
            if (Interlocked.Read(ref _emptySince) == 0) Interlocked.Exchange(ref _emptySince, Stopwatch.GetTimestamp());
            ReportPerformance(lines.Count, 0, ocrMs, total, null);
            return;
        }
        Interlocked.Exchange(ref _emptySince, 0);

        var area = _area();
        var translation = Stopwatch.StartNew();
        var pending = new List<(ZoneTranslation Zone, ScreenBlock Block, string Text, long DetectedTicks)>();
        bool overlayChanged = false;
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
                    var currentText = TextNormalizer.Normalize(block.Text);
                    // Do not enqueue the same changed text repeatedly while it is translating.
                    if (string.Equals(zone.PendingText, currentText, StringComparison.OrdinalIgnoreCase))
                    {
                        zone.Block = block;
                        continue;
                    }

                    if (string.Equals(zone.TranslatedSourceText, currentText, StringComparison.OrdinalIgnoreCase))
                    {
                        if (HasMeaningfulGeometryChange(zone.Block, block))
                            overlayChanged = true;
                        zone.Block = block;
                        continue;
                    }
                    zone.Block = block;
                    zone.PendingText = currentText;
                    zone.LastChangedTicks = nowTicks;
                    pending.Add((zone, block, currentText, nowTicks));
                }
                else
                {
                    var currentText = TextNormalizer.Normalize(block.Text);
                    zone = new ZoneTranslation
                    {
                        Block = block,
                        Arabic = "",
                        PendingText = currentText,
                        LastChangedTicks = nowTicks
                    };
                    _zones.Add(zone);
                    claimedZones.Add(zone);
                    pending.Add((zone, block, currentText, nowTicks));
                }
            }

            // Expire translations six seconds after the last genuinely different text,
            // not after repeated OCR reads of the same subtitle.
            double staleAfter = _opt.ClearDelay.TotalSeconds;
            int removed = _zones.RemoveAll(z => Seconds(z.LastChangedTicks, nowTicks) >= staleAfter);
            if (removed > 0) overlayChanged = true;

            if (overlayChanged)
            {
                var visible = _zones
                    .Where(z => !string.IsNullOrWhiteSpace(z.Arabic))
                    .OrderBy(z => z.Block.Box.Y)
                    .ThenBy(z => z.Block.Box.X)
                    .Select(z => new TranslatedBlock(z.Block, z.Arabic))
                    .ToList();

                if (visible.Count > 0)
                    Publish(visible, area);
                else
                {
                    try { _overlay.Clear(); } catch (Exception ex) { _log?.Invoke("Overlay clear failed: " + ex.Message); }
                    try { Updated?.Invoke(Array.Empty<TranslatedBlock>()); } catch { }
                }
            }
        }

        translation.Stop();
        ReportPerformance(lines.Count, blocks.Count, ocrMs, total, translation);

        if (pending.Count > 0)
            TrackResolverTask(ResolveZonesAsync(pending, area, ct));
    }

    private void TrackResolverTask(Task task)
    {
        lock (_zoneGate) _resolverTasks.Add(task);
        _ = task.ContinueWith(completed =>
        {
            lock (_zoneGate) _resolverTasks.Remove(completed);
            if (completed.IsFaulted && completed.Exception != null)
                _log?.Invoke("Background translation failed: " + completed.Exception.GetBaseException().Message);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task ResolveZonesAsync(
        List<(ZoneTranslation Zone, ScreenBlock Block, string Text, long DetectedTicks)> pending,
        Rectangle area,
        CancellationToken ct)
    {
        // Resolve every changed block from this OCR frame independently, but publish one
        // coherent overlay snapshot when the frame's currently-relevant translations finish.
        var results = await Task.WhenAll(pending.Select(item =>
            ResolveZoneAsync(item.Zone, item.Block, item.Text, item.DetectedTicks, ct))).ConfigureAwait(false);

        if (!results.Any(changed => changed))
            return;

        List<TranslatedBlock> visible;
        lock (_zoneGate)
        {
            visible = _zones
                .Where(z => !string.IsNullOrWhiteSpace(z.Arabic))
                .OrderBy(z => z.Block.Box.Y)
                .ThenBy(z => z.Block.Box.X)
                .Select(z => new TranslatedBlock(z.Block, z.Arabic))
                .ToList();
        }

        if (visible.Count > 0)
            Publish(visible, area);
    }

    private async Task<bool> ResolveZoneAsync(ZoneTranslation zone, ScreenBlock block, string text, long detectedTicks, CancellationToken ct)
    {
        bool entered = false;
        try
        {
            // Never accumulate an unbounded number of waiting translations. If both
            // workers are busy, release this zone for retry on the next OCR refresh.
            if (!_translationSlots.Wait(0))
            {
                lock (_zoneGate)
                {
                    if (_zones.Contains(zone) && string.Equals(zone.PendingText, text, StringComparison.OrdinalIgnoreCase))
                        zone.PendingText = null;
                }
                return false;
            }
            entered = true;

            lock (_zoneGate)
            {
                // A newer subtitle replaced this request while it waited for a translation slot.
                if (!_zones.Contains(zone) || !string.Equals(zone.PendingText, text, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            var (arabic, _) = await _resolver.ResolveAsync(text, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(arabic))
            {
                // An empty provider/model response is not a completed translation.
                // Release the pending marker so a later OCR refresh can retry this text.
                lock (_zoneGate)
                {
                    if (_zones.Contains(zone) &&
                        string.Equals(zone.PendingText, text, StringComparison.OrdinalIgnoreCase))
                        zone.PendingText = null;
                }
                return false;
            }

            lock (_zoneGate)
            {
                // Only the newest text for this screen zone is allowed to update the overlay.
                if (!_zones.Contains(zone) || !string.Equals(zone.PendingText, text, StringComparison.OrdinalIgnoreCase))
                    return false;

                // OCR may have refreshed the zone's geometry while this translation was in flight.
                // Keep the newest observed block position instead of restoring the older queued frame.
                zone.Arabic = arabic;
                zone.TranslatedSourceText = text;
                zone.PendingText = null;
                zone.LastChangedTicks = detectedTicks;
            }

            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
        catch (Exception ex)
        {
            _log?.Invoke("Translation failed: " + ex.Message);
            lock (_zoneGate)
            {
                if (_zones.Contains(zone) && string.Equals(zone.PendingText, text, StringComparison.OrdinalIgnoreCase))
                {
                    zone.PendingText = null;
                    if (string.IsNullOrWhiteSpace(zone.Arabic))
                        _zones.Remove(zone);
                }
            }
            return false;
        }
        finally
        {
            if (entered) _translationSlots.Release();
        }
    }

    private ZoneTranslation? FindZone(ScreenBlock block, HashSet<ZoneTranslation> claimedZones)
    {
        ZoneTranslation? best = null;
        double bestDistance = double.MaxValue;
        foreach (var candidate in _zones)
        {
            if (claimedZones.Contains(candidate)) continue;
            if (candidate.Block.Kind != block.Kind) continue;
            var a = candidate.Block.Box;
            var b = block.Box;
            double dx = Math.Abs((a.X + a.Width / 2d) - (b.X + b.Width / 2d));
            double dy = Math.Abs((a.Y + a.Height / 2d) - (b.Y + b.Height / 2d));
            double width = Math.Max(a.Width, b.Width);
            double height = Math.Max(a.Height, b.Height);

            // Match by screen location, not by text. This lets a dialogue zone update
            // when the speaker's line changes while preserving unrelated HUD zones.
            double maxX = Math.Max(64, Math.Min(240, width * 0.65));
            // Keep adjacent lines in a quest list/dialogue box as separate zones.
            // The tolerance still allows small OCR jitter, but must stay below typical line spacing.
            double maxY = Math.Max(12, Math.Min(22, height * 0.65));
            if (dx > maxX || dy > maxY) continue;

            double distance = (dx / maxX) + (dy / maxY);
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

    private void Publish(List<TranslatedBlock> blocks, Rectangle area)
    {
        var copy = blocks.ToList();
        try { _overlay.Show(copy, area); } catch (Exception ex) { _log?.Invoke("Overlay failed: " + ex.Message); }
        Updated?.Invoke(copy);
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_worker != null) { try { await _worker.ConfigureAwait(false); } catch { } }

        // The capture/consumer worker has stopped, so no new resolver tasks can be added.
        while (true)
        {
            Task[] pending;
            lock (_zoneGate) pending = _resolverTasks.ToArray();
            if (pending.Length == 0) break;
            try { await Task.WhenAll(pending).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log?.Invoke("Waiting for translation shutdown: " + ex.GetBaseException().Message); }
        }

        _translationSlots.Dispose();
        _stop.Dispose();
    }
}
