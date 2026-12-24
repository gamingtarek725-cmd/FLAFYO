namespace Flafyo.Core;

/// <summary>Uses a secondary OCR engine after the selected engine fails, then keeps using that engine for the session.</summary>
public sealed class FallbackOcrEngine : IOcrEngine, IOcrLayoutEngine, IDisposable
{
    private readonly IOcrEngine _primary;
    private readonly IOcrEngine? _fallback;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _usingFallback;
    private int _disposed;

    public event Action<Exception>? FallbackActivated;
    public bool IsUsingFallback => Volatile.Read(ref _usingFallback) != 0;

    public FallbackOcrEngine(IOcrEngine primary, IOcrEngine? fallback)
    {
        _primary = primary ?? throw new ArgumentNullException(nameof(primary));
        _fallback = fallback;
    }

    public Task<string> RecognizeAsync(Frame frame, CancellationToken ct) =>
        RunAsync((engine, token) => engine.RecognizeAsync(frame, token), ct);

    public Task<IReadOnlyList<OcrTextLine>> RecognizeLayoutAsync(Frame frame, CancellationToken ct) =>
        RunAsync((engine, token) => engine is IOcrLayoutEngine layout
            ? layout.RecognizeLayoutAsync(frame, token)
            : Task.FromException<IReadOnlyList<OcrTextLine>>(new NotSupportedException("The selected OCR engine does not return text positions.")), ct);

    private async Task<T> RunAsync<T>(Func<IOcrEngine, CancellationToken, Task<T>> recognize, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            var active = IsUsingFallback ? _fallback : _primary;
            if (active == null) throw new InvalidOperationException("The selected OCR engine failed and no fallback is configured.");

            try
            {
                return await recognize(active, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception primaryError) when (!IsUsingFallback && _fallback != null)
            {
                Interlocked.Exchange(ref _usingFallback, 1);
                try { FallbackActivated?.Invoke(primaryError); } catch { }
                return await recognize(_fallback, ct).ConfigureAwait(false);
            }
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _gate.Wait();
        try
        {
            (_primary as IDisposable)?.Dispose();
            if (!ReferenceEquals(_primary, _fallback)) (_fallback as IDisposable)?.Dispose();
        }
        finally { _gate.Release(); }
    }
}

