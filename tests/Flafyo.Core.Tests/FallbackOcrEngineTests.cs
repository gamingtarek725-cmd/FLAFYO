using System.Drawing;
using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public sealed class FallbackOcrEngineTests
{
    [Fact]
    public async Task Switches_to_fallback_once_after_primary_failure()
    {
        var primary = new FakeOcrEngine { Error = new InvalidOperationException("model initialization failed") };
        var fallback = new FakeOcrEngine { Text = "fallback text" };
        using var engine = new FallbackOcrEngine(primary, fallback);
        Exception? observed = null;
        engine.FallbackActivated += error => observed = error;

        var first = await engine.RecognizeAsync(Frame(), CancellationToken.None);
        primary.Error = null;
        var second = await engine.RecognizeAsync(Frame(), CancellationToken.None);

        Assert.Equal("fallback text", first);
        Assert.Equal("fallback text", second);
        Assert.True(engine.IsUsingFallback);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(2, fallback.Calls);
        Assert.IsType<InvalidOperationException>(observed);
    }

    [Fact]
    public async Task Cancellation_does_not_activate_fallback()
    {
        var primary = new FakeOcrEngine { Cancel = true };
        var fallback = new FakeOcrEngine { Text = "fallback text" };
        using var engine = new FallbackOcrEngine(primary, fallback);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.RecognizeAsync(Frame(), cancellation.Token));
        Assert.False(engine.IsUsingFallback);
        Assert.Equal(0, fallback.Calls);
    }

    [Fact]
    public async Task Layout_recognition_uses_fallback_engine_after_primary_failure()
    {
        var primary = new FakeOcrEngine { Error = new InvalidOperationException("OCR failed") };
        var fallback = new FakeOcrEngine { Text = "visible words" };
        using var engine = new FallbackOcrEngine(primary, fallback);

        var lines = await engine.RecognizeLayoutAsync(Frame(), CancellationToken.None);

        Assert.Equal("visible words", Assert.Single(lines).Text);
        Assert.Equal(new Rectangle(1, 2, 20, 8), lines[0].Box);
        Assert.True(engine.IsUsingFallback);
    }

    private static Frame Frame() => new(1, 1, 2, 2, new byte[4], 1);

    private sealed class FakeOcrEngine : IOcrEngine, IOcrLayoutEngine
    {
        public string Text { get; set; } = "primary text";
        public Exception? Error { get; set; }
        public bool Cancel { get; set; }
        public int Calls { get; private set; }

        public Task<string> RecognizeAsync(Frame frame, CancellationToken ct)
        {
            Calls++;
            ct.ThrowIfCancellationRequested();
            if (Cancel) throw new OperationCanceledException(ct);
            if (Error != null) throw Error;
            return Task.FromResult(Text);
        }

        public Task<IReadOnlyList<OcrTextLine>> RecognizeLayoutAsync(Frame frame, CancellationToken ct)
        {
            Calls++;
            ct.ThrowIfCancellationRequested();
            if (Cancel) throw new OperationCanceledException(ct);
            if (Error != null) throw Error;
            IReadOnlyList<OcrTextLine> lines = [new OcrTextLine(Text, new Rectangle(1, 2, 20, 8))];
            return Task.FromResult(lines);
        }
    }
}

