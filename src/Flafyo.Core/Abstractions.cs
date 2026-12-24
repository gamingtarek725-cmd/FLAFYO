namespace Flafyo.Core;

/// <summary>An 8-bit grayscale crop of one OCR region, captured at <see cref="CapturedTicks"/> (Stopwatch ticks).</summary>
public sealed record Frame(long Id, int RegionId, int Width, int Height, byte[] Gray, long CapturedTicks)
{
    /// <summary>Physical desktop rectangle used to capture this frame, when supplied by the capture worker.</summary>
    public System.Drawing.Rectangle CaptureArea { get; init; }
}

public interface IOcrEngine
{
    Task<string> RecognizeAsync(Frame frame, CancellationToken ct);
}

public interface ITranslator
{
    Task<string> TranslateAsync(string text, CancellationToken ct);
}

/// <summary>Receives final results. Must never block; implementations marshal to the overlay thread themselves.</summary>
public interface IOverlaySink
{
    void Show(int regionId, string translated);
    void Clear(int regionId);
    /// <summary>Same as Show, but also receives the recognized English text (for the "show original" option).</summary>
    void Show(int regionId, string translated, string source) => Show(regionId, translated);
    /// <summary>Same as Show, with the desktop rectangle that produced this translation.</summary>
    void Show(int regionId, string translated, string source, System.Drawing.Rectangle captureArea) => Show(regionId, translated, source);
}

public sealed record LatencyReport(int RegionId, double OcrMs, double TranslationMs, double TotalMs, bool FromCacheOrDictionary);

public sealed record PipelineStats(long Submitted, long DroppedFrames, long StaleDropped, long Restarts, long Shown);

