using System.Globalization;

namespace Flafyo.Core;

public sealed record SessionPerformanceSnapshot(
    long Samples, double AverageOcrMs, double AverageTranslationMs,
    double AverageTotalMs, double MaxTotalMs, long DroppedItems)
{
    public string ToReport() => string.Format(CultureInfo.InvariantCulture,
        "FLAFYO performance\nSamples: {0}\nAverage OCR: {1:F1} ms\nAverage translation: {2:F1} ms\nAverage total: {3:F1} ms\nMaximum total: {4:F1} ms\nDropped items: {5}",
        Samples, AverageOcrMs, AverageTranslationMs, AverageTotalMs, MaxTotalMs, DroppedItems);
}

/// <summary>Session timing only. No recognized text or screen images are retained.</summary>
public sealed class SessionPerformance
{
    private readonly object _gate = new();
    private long _samples, _dropped;
    private double _ocr, _translation, _total, _maxTotal;

    public void Add(double ocrMs, double translationMs, double totalMs)
    {
        if (!double.IsFinite(ocrMs) || !double.IsFinite(translationMs) || !double.IsFinite(totalMs) ||
            ocrMs < 0 || translationMs < 0 || totalMs < 0) return;
        lock (_gate)
        {
            _samples++;
            _ocr += ocrMs;
            _translation += translationMs;
            _total += totalMs;
            _maxTotal = Math.Max(_maxTotal, totalMs);
        }
    }

    public void SetDropped(long count)
    {
        lock (_gate) _dropped = Math.Max(_dropped, count);
    }

    public SessionPerformanceSnapshot Snapshot()
    {
        lock (_gate)
        {
            double divisor = Math.Max(1, _samples);
            return new(_samples, _ocr / divisor, _translation / divisor, _total / divisor, _maxTotal, _dropped);
        }
    }
}
