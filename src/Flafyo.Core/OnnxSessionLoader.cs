using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;

namespace Flafyo.Core;

/// <summary>
/// Creates all sessions for one model using DirectML when a compatible Windows GPU is available.
/// If DirectML cannot initialize the complete model, all sessions are recreated on CPU.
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
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return CreateCore(modelPaths, threads, configure, useDirectMl: true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Trace.TraceWarning("FLAFYO DirectML initialization failed; retrying on CPU. " + ex.Message);
            }
        }

        return CreateCore(modelPaths, threads, configure, useDirectMl: false);
    }

    private static (SessionOptions Options, InferenceSession[] Sessions) CreateCore(
        IReadOnlyList<string> modelPaths,
        int threads,
        Action<SessionOptions>? configure,
        bool useDirectMl)
    {
        var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Max(1, threads),
            InterOpNumThreads = 1,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        var sessions = new List<InferenceSession>(modelPaths.Count);

        try
        {
            configure?.Invoke(options);

            if (useDirectMl)
            {
                // DirectML requires sequential execution and disabled memory-pattern optimization.
                options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
                options.EnableMemoryPattern = false;
                options.AppendExecutionProvider_DML(0);
            }

            foreach (var modelPath in modelPaths)
                sessions.Add(new InferenceSession(modelPath, options));

            Interlocked.Exchange(ref _lastProvider, useDirectMl ? "DirectML" : "CPU");
            Trace.TraceInformation("FLAFYO ONNX execution provider: " + LastProvider);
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
