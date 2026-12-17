using System.Drawing;
using System.Runtime.InteropServices;
using Flafyo.Core;
using RapidOcrNet;
using SkiaSharp;

namespace Flafyo.Windows;

/// <summary>
/// Experimental PP-OCRv5 OCR engine. It is intentionally not selected by the application yet:
/// the existing Windows OCR remains the production default until a game-screenshot benchmark
/// demonstrates a measurable improvement.
/// </summary>
public sealed class RapidOcrEngine : IOcrEngine, IOcrLayoutEngine, IDisposable
{
    private const string DetModel = "ch_PP-OCRv5_mobile_det.onnx";
    private const string ClsModel = "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx";
    private const string RecModel = "latin_PP-OCRv5_rec_mobile_infer.onnx";
    private const string KeysFile = "ppocrv5_latin_dict.txt";

    private readonly object _gate = new();
    private RapidOcr? _engine;
    private bool _disposed;

    public Task<string> RecognizeAsync(Frame frame, CancellationToken ct) =>
        Task.Run(() =>
        {
            var result = Recognize(frame, ct);
            var lines = result.TextBlocks
                .OrderBy(block => Bounds(block.BoxPoints).Top)
                .ThenBy(block => Bounds(block.BoxPoints).Left)
                .Select(block => block.Text);
            return RegionOcrTextBuilder.Build(lines);
        }, ct);

    public Task<IReadOnlyList<OcrTextLine>> RecognizeLayoutAsync(Frame frame, CancellationToken ct) =>
        Task.Run<IReadOnlyList<OcrTextLine>>(() =>
        {
            var result = Recognize(frame, ct);
            return result.TextBlocks
                .Where(block => !string.IsNullOrWhiteSpace(block.Text))
                .Select(block => new OcrTextLine(block.Text.Trim(), Bounds(block.BoxPoints)))
                .Where(line => line.Box.Width > 0 && line.Box.Height > 0)
                .OrderBy(line => line.Box.Top)
                .ThenBy(line => line.Box.Left)
                .ToArray();
        }, ct);

    private OcrResult Recognize(Frame frame, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ct.ThrowIfCancellationRequested();

        if (frame.Width <= 0 || frame.Height <= 0 ||
            frame.Gray.Length != checked(frame.Width * frame.Height))
            throw new ArgumentException("The OCR frame dimensions do not match its grayscale buffer.", nameof(frame));

        using var bitmap = CreateBitmap(frame);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ct.ThrowIfCancellationRequested();
            EnsureInitialized();

            // RapidOcrNet 2.0.0 exposes a synchronous Detect API. The caller invokes this
            // adapter from the existing background OCR workers, never from the game/UI thread.
            var result = _engine!.Detect(bitmap, RapidOcrOptions.Default);
            ct.ThrowIfCancellationRequested();
            return result;
        }
    }

    private void EnsureInitialized()
    {
        if (_engine != null) return;

        string modelDir = Path.Combine(AppContext.BaseDirectory, "models", "v5");
        string det = Path.Combine(modelDir, DetModel);
        string cls = Path.Combine(modelDir, ClsModel);
        string rec = Path.Combine(modelDir, RecModel);
        string keys = Path.Combine(modelDir, KeysFile);

        string[] required = [det, cls, rec, keys];
        string? missing = required.FirstOrDefault(path => !File.Exists(path));
        if (missing != null)
            throw new FileNotFoundException(
                "RapidOCR model files are missing from the application folder. The Windows OCR engine remains available.",
                missing);

        var engine = new RapidOcr();
        try
        {
            // Keep inference CPU-only in this prototype. This avoids reintroducing the
            // DirectML session initialization path that previously caused access violations.
            engine.InitModels(det, cls, rec, keys, numThread: 1);
            _engine = engine;
        }
        catch
        {
            engine.Dispose();
            throw;
        }
    }

    private static SKBitmap CreateBitmap(Frame frame)
    {
        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Gray8, SKAlphaType.Opaque);
        var bitmap = new SKBitmap(info);
        try
        {
            IntPtr pixels = bitmap.GetPixels();
            if (pixels == IntPtr.Zero)
                throw new InvalidOperationException("SkiaSharp could not allocate the OCR image buffer.");

            // Copy row-by-row because Skia may pad Gray8 rows to its native alignment.
            for (int y = 0; y < frame.Height; y++)
            {
                Marshal.Copy(
                    frame.Gray,
                    y * frame.Width,
                    IntPtr.Add(pixels, y * bitmap.RowBytes),
                    frame.Width);
            }

            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static Rectangle Bounds(SKPointI[] points)
    {
        if (points == null || points.Length == 0) return Rectangle.Empty;

        int left = points.Min(point => point.X);
        int top = points.Min(point => point.Y);
        int right = points.Max(point => point.X);
        int bottom = points.Max(point => point.Y);

        return new Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _engine?.Dispose();
            _engine = null;
        }
    }
}
