using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;

namespace Flafyo.Core;

/// <summary>
/// Creates ONNX sessions with the CPU execution provider.
/// The DirectML provider is intentionally disabled until it passes native-session
/// initialization and real-device stability tests on supported Windows hardware.
/// </summary>
internal static class OnnxSessionLoader
{
    private static string _lastProvider = "CPU";
    public static string LastProvider => Volatile.Read(ref _lastProvider);

    public static (SessionOptions Options, InferenceSession[] Sessions) Create(
        IReadOnlyList<string> modelPaths,
        int threads,
        Action<SessionOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(modelPaths);
        if (modelPaths.Count == 0)
            throw new ArgumentException("At least one ONNX model path is required.", nameof(modelPaths));

        var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Max(1, threads),
            InterOpNumThreads = 1,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
        };
        var sessions = new List<InferenceSession>(modelPaths.Count);

        try
        {
            configure?.Invoke(options);

            // Do not append DirectML here. A native AccessViolationException during
            // InferenceSession.Init terminates the process and cannot be caught safely.
            foreach (var modelPath in modelPaths)
            {
                if (string.IsNullOrWhiteSpace(modelPath))
                    throw new ArgumentException("An ONNX model path cannot be empty.", nameof(modelPaths));
                if (!File.Exists(modelPath))
                    throw new FileNotFoundException("ONNX model file was not found.", modelPath);

                sessions.Add(new InferenceSession(modelPath, options));
            }

            Interlocked.Exchange(ref _lastProvider, "CPU");
            Trace.TraceInformation("FLAFYO ONNX execution provider: CPU");
            return (options, sessions.ToArray());
        }
        catch
        {
            foreach (var session in sessions)
                session.Dispose();
            options.Dispose();
            throw;
        }
    }
}
