using System.Collections.Concurrent;
using System.Diagnostics;
using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

internal sealed class FakeOcr : IOcrEngine
{
    public ConcurrentDictionary<long, (string Text, int DelayMs)> ByFrame { get; } = new();
    public async Task<string> RecognizeAsync(Frame f, CancellationToken ct)
    {
        var (text, delay) = ByFrame.TryGetValue(f.Id, out var v) ? v : ("", 0);
        if (delay > 0) await Task.Delay(delay, ct);
        return text;
    }
}

internal sealed class FakeTranslator : ITranslator
{
    public int Calls; public int DelayMs; public bool Throw;
    public async Task<string> TranslateAsync(string text, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        if (DelayMs > 0) await Task.Delay(DelayMs, ct);
        if (Throw) throw new InvalidOperationException("boom");
        return "AR:" + text;
    }
}

internal sealed class RecordingOverlay : IOverlaySink
{
    public ConcurrentQueue<string> Shown { get; } = new();
    public void Show(int regionId, string translated) => Shown.Enqueue(translated);
    public int Clears;
    public void Clear(int regionId) => Interlocked.Increment(ref Clears);
}

public class PipelineTests
{
    private static Frame F(long id, byte fill, int region = 1) =>
        new(id, region, 64, 32, Enumerable.Repeat(fill, 64 * 32).ToArray(), Stopwatch.GetTimestamp());

    private static async Task<bool> WaitUntil(Func<bool> cond, int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs) { if (cond()) return true; await Task.Delay(10); }
        return cond();
    }

    [Fact]
    public async Task Overlay_receives_the_capture_area_from_the_frame_that_produced_the_translation()
    {
        var ocr = new FakeOcr();
        ocr.ByFrame[1] = ("Hello there", 0);
        var overlay = new CaptureAreaOverlay();
        var pipeline = new TranslationPipeline(ocr,
            new TranslationResolver(new FakeTranslator(), new TranslationCache()), overlay,
            new PipelineOptions { SettleDelay = TimeSpan.Zero });
        pipeline.Start();
        var captureArea = new System.Drawing.Rectangle(-1280, 120, 1280, 720);
        try
        {
            pipeline.Submit(F(1, 100) with { CaptureArea = captureArea });
            Assert.True(await WaitUntil(() => overlay.Area.HasValue));
            Assert.Equal(captureArea, overlay.Area!.Value);
        }
        finally { await pipeline.DisposeAsync(); }
    }

    private sealed class CaptureAreaOverlay : IOverlaySink
    {
        public System.Drawing.Rectangle? Area;
        public void Show(int regionId, string translated) { }
        public void Show(int regionId, string translated, string source) { }
        public void Show(int regionId, string translated, string source, System.Drawing.Rectangle captureArea) => Area = captureArea;
        public void Clear(int regionId) { }
    }

    private static (TranslationPipeline p, FakeOcr ocr, FakeTranslator tr, RecordingOverlay ov) Make(
        IReadOnlyDictionary<string, string>? dict = null, int restartMs = 20, int settleMs = 40)
    {
        var ocr = new FakeOcr(); var tr = new FakeTranslator(); var ov = new RecordingOverlay();
        var p = new TranslationPipeline(ocr, new TranslationResolver(tr, new TranslationCache(), dict), ov,
            new PipelineOptions { RestartBackoff = TimeSpan.FromMilliseconds(restartMs), SettleDelay = TimeSpan.FromMilliseconds(settleMs) });
        p.Start();
        return (p, ocr, tr, ov);
    }

    [Fact]
    public async Task Submit_never_waits_for_slow_ocr_or_translation()
    {
        var (p, ocr, tr, _) = Make();
        tr.DelayMs = 3000;
        for (int i = 0; i < 300; i++) ocr.ByFrame[i] = ("text " + i, 2000);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 300; i++) p.Submit(F(i, (byte)(i % 250)));
        Assert.True(sw.ElapsedMilliseconds < 500, $"Submit blocked: {sw.ElapsedMilliseconds} ms");
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Stale_result_is_never_shown()
    {
        var (p, ocr, _, ov) = Make(settleMs: 250);
        ocr.ByFrame[1] = ("Old text", 800);
        ocr.ByFrame[2] = ("New text", 0);
        p.Submit(F(1, 10));
        await Task.Delay(100);
        p.Submit(F(2, 200));
        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:New text")));
        await Task.Delay(1000);
        Assert.DoesNotContain("AR:Old text", ov.Shown);
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Repeated_text_uses_cache()
    {
        var (p, ocr, tr, ov) = Make();
        ocr.ByFrame[1] = ("Find the key", 0); ocr.ByFrame[2] = ("Other line", 0); ocr.ByFrame[3] = ("Find the key", 0);
        p.Submit(F(1, 10)); Assert.True(await WaitUntil(() => ov.Shown.Count == 1));
        p.Submit(F(2, 100)); Assert.True(await WaitUntil(() => ov.Shown.Count == 2));
        p.Submit(F(3, 200)); Assert.True(await WaitUntil(() => ov.Shown.Count == 3));
        Assert.Equal(2, tr.Calls);
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Dictionary_has_priority_over_model()
    {
        var (p, ocr, tr, ov) = Make(new Dictionary<string, string> { ["Reload"] = "إعادة التلقيم" });
        ocr.ByFrame[1] = ("reload", 0);
        p.Submit(F(1, 10));
        Assert.True(await WaitUntil(() => ov.Shown.Contains("إعادة التلقيم")));
        Assert.Equal(0, tr.Calls);
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Translation_failure_does_not_break_pipeline()
    {
        var (p, ocr, tr, ov) = Make();
        ocr.ByFrame[1] = ("First", 0); ocr.ByFrame[2] = ("Second", 0);
        tr.Throw = true;
        p.Submit(F(1, 10));
        await Task.Delay(300);
        Assert.Empty(ov.Shown);
        tr.Throw = false;
        p.Submit(F(2, 200));
        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:Second")));
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Identical_frames_do_not_trigger_ocr()
    {
        var (p, ocr, tr, ov) = Make();
        for (int i = 1; i <= 50; i++) ocr.ByFrame[i] = ("Hello", 0);
        for (int i = 1; i <= 50; i++) p.Submit(F(i, 77));
        Assert.True(await WaitUntil(() => ov.Shown.Count == 1));
        await Task.Delay(300);
        Assert.Equal(1, tr.Calls);
        await p.DisposeAsync();
    }

    [Fact]
    public async Task LatestQueue_is_bounded_and_drops_oldest()
    {
        var q = new LatestQueue<int>(2);
        for (int i = 0; i < 100; i++) q.Offer(i);
        Assert.Equal(98, q.Dropped);
        Assert.Equal(98, await q.TakeAsync(CancellationToken.None));
        Assert.Equal(99, await q.TakeAsync(CancellationToken.None));
    }

    [Fact]
    public void ChangeDetector_sees_a_small_text_sized_change_in_a_large_region()
    {
        var d = new ChangeDetector();
        var a = Enumerable.Repeat((byte)30, 640 * 320).ToArray();
        var b = (byte[])a.Clone();
        for (int y = 100; y < 108; y++) for (int x = 100; x < 120; x++) b[y * 640 + x] = 255;   // a few small letters appear
        Assert.True(d.HasChanged(new Frame(1, 1, 640, 320, a, 0)));
        Assert.False(d.HasChanged(new Frame(2, 1, 640, 320, (byte[])a.Clone(), 0)));
        Assert.True(d.HasChanged(new Frame(3, 1, 640, 320, b, 0)));
    }

    [Fact]
    public void ChangeDetector_detects_small_localized_text_changes_on_a_1080p_screen()
    {
        var detector = new ChangeDetector(gridX: 128, gridY: 72, blockDelta: 8, minChangedBlocks: 1);
        const int width = 1920, height = 1080;
        var before = Enumerable.Repeat((byte)24, width * height).ToArray();
        var after = (byte[])before.Clone();

        // Simulate a small subtitle glyph appearing in an otherwise unchanged dark scene.
        for (int y = 780; y < 788; y++)
            for (int x = 1430; x < 1450; x++)
                after[y * width + x] = 245;

        Assert.True(detector.HasChanged(new Frame(1, 1, width, height, before, 0)));
        Assert.True(detector.HasChanged(new Frame(2, 1, width, height, after, 1)));
    }

    [Fact]
    public void ChangeDetector_detects_changes_only()
    {
        var d = new ChangeDetector();
        Assert.True(d.HasChanged(F(1, 10)));
        Assert.False(d.HasChanged(F(2, 10)));
        Assert.True(d.HasChanged(F(3, 120)));
    }

    [Fact]
    public void Cache_evicts_least_recently_used()
    {
        var c = new TranslationCache(2);
        c.Set("a", "1"); c.Set("b", "2"); c.TryGet("a", out _); c.Set("c", "3");
        Assert.True(c.TryGet("a", out _)); Assert.False(c.TryGet("b", out _)); Assert.True(c.TryGet("c", out _));
    }

    [Theory]
    [InlineData("  Find\n the   key ", "Find the key")]
    [InlineData("some informa-\ntion here", "some information here")]
    [InlineData("-- ## 123 ", "")]
    [InlineData(null, "")]
    public void Normalizer_cleans_ocr_text(string? raw, string expected) =>
        Assert.Equal(expected, TextNormalizer.Normalize(raw));
}

public class OnlineTranslatorTests
{
    [Fact]
    public void Parses_valid_response() =>
        Assert.Equal("اعثر على المفتاح",
            OnlineTranslator.ParseMyMemory("{\"responseData\":{\"translatedText\":\"اعثر على المفتاح\"},\"responseStatus\":200}"));

    [Fact]
    public void Status_as_string_is_supported() =>
        Assert.Equal("x", OnlineTranslator.ParseMyMemory("{\"responseData\":{\"translatedText\":\"x\"},\"responseStatus\":\"200\"}"));

    [Fact]
    public void Error_status_throws() =>
        Assert.Throws<InvalidOperationException>(() =>
            OnlineTranslator.ParseMyMemory("{\"responseData\":{\"translatedText\":\"x\"},\"responseStatus\":429}"));

    [Fact]
    public void Quota_warning_throws() =>
        Assert.Throws<InvalidOperationException>(() =>
            OnlineTranslator.ParseMyMemory("{\"responseData\":{\"translatedText\":\"MYMEMORY WARNING: YOU USED ALL AVAILABLE FREE TRANSLATIONS\"},\"responseStatus\":200}"));
}

