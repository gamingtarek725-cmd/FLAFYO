using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using Flafyo.Core;
using NAudio.Wave;
using Whisper.net;
using Whisper.net.Ggml;

namespace Flafyo.Windows;

/// <summary>
/// Captures Windows render audio (including game audio) without a microphone, segments speech,
/// transcribes it locally with Whisper, then sends the transcript through FLAFYO's translation resolver.
/// Audio is processed in memory only; no recording file is written to disk.
/// </summary>
public sealed class GameAudioTranslator : IAsyncDisposable
{
    private const int TargetSampleRate = 16_000;
    private const float VoiceRmsThreshold = 0.0085f;
    // Short chunks reduce the time before Whisper can start recognizing speech.
    // English is the configured source language for the current English → Arabic audio workflow.
    private const double SilenceSeconds = 0.22;
    private const double MaxSegmentSeconds = 1.5;
    private const int MinSegmentSamples = TargetSampleRate / 3;

    private readonly string _modelPath;
    private readonly TranslationResolver _resolver;
    // Recognition and translation run independently: a slow translation must not stall
    // Whisper and let old audio accumulate. Keep only the newest pending item in each queue.
    private readonly Channel<float[]> _segments = Channel.CreateBounded<float[]>(
        new BoundedChannelOptions(1)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    private readonly Channel<string> _transcripts = Channel.CreateBounded<string>(
        new BoundedChannelOptions(1)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    private readonly object _audioGate = new();
    private readonly List<float> _currentSpeech = new(TargetSampleRate * 4);
    private readonly CancellationTokenSource _shutdown = new();
    private WasapiLoopbackCapture? _capture;
    private WhisperFactory? _factory;
    private Task? _worker;
    private Task? _translationWorker;
    private Task? _silenceMonitor;
    private long _lastVoiceTicks;
    private string _lastTranscript = "";
    private long _lastTranscriptTicks;
    private int _disposed;
    private bool _started;

    public event Action<string>? StatusChanged;
    public event Action<string, string>? Translated;

    public GameAudioTranslator(string modelPath, TranslationResolver resolver)
    {
        _modelPath = modelPath;
        _resolver = resolver;
    }

    public static bool IsModelInstalled(string path)
    {
        try
        {
            var file = new FileInfo(path);
            // ggml-base is a large multilingual model; reject empty or partial downloads.
            return file.Exists && file.Length >= 50_000_000;
        }
        catch { return false; }
    }

    private static readonly HttpClient ModelHttp = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };
    private static readonly Uri ModelUri = new("https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin");

    public static async Task DownloadModelAsync(
        string path,
        Action<long, long?>? progress,
        CancellationToken ct)
    {
        if (IsModelInstalled(path)) return;

        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("مسار نموذج الصوت غير صالح.");

        Directory.CreateDirectory(directory);
        var partial = path + ".download";
        var downloader = new ResumableFileDownloader(ModelHttp);
        long downloaded = await downloader.DownloadWithProgressAsync(ModelUri, partial, progress, ct).ConfigureAwait(false);

        var size = new FileInfo(partial).Length;
        if (size < 50_000_000 || downloaded != size)
            throw new InvalidDataException($"حجم نموذج Whisper غير مكتمل ({size:N0} بايت). سيُستأنف التنزيل من حيث توقف.");

        File.Move(partial, path, overwrite: true);
    }

    public async Task StartAsync()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_started) return;
        if (!IsModelInstalled(_modelPath))
            throw new FileNotFoundException("نموذج Whisper غير مثبت. نزّله من إعدادات الصوت أولًا.", _modelPath);

        StatusChanged?.Invoke("جاري تحميل محرك التعرف على الكلام...");
        _factory = await Task.Run(() => WhisperFactory.FromPath(_modelPath)).ConfigureAwait(false);

        _worker = Task.Run(ProcessSegmentsAsync);
        _translationWorker = Task.Run(ProcessTranslationsAsync);
        _silenceMonitor = Task.Run(MonitorSilenceAsync);

        try
        {
            _capture = new WasapiLoopbackCapture();
            _capture.DataAvailable += OnAudioData;
            _capture.RecordingStopped += OnRecordingStopped;
            _capture.StartRecording();
            _started = true;
            StatusChanged?.Invoke("الاستماع لصوت Windows يعمل. شغّل اللعبة وتأكد أن صوتها خارج من الجهاز.");
        }
        catch
        {
            _segments.Writer.TryComplete();
            _transcripts.Writer.TryComplete();
            _shutdown.Cancel();
            throw;
        }
    }

    private void OnAudioData(object? sender, WaveInEventArgs e)
    {
        try
        {
            var capture = _capture;
            if (capture == null || e.BytesRecorded <= 0) return;
            var samples = ConvertTo16KhzMono(e.Buffer, e.BytesRecorded, capture.WaveFormat);
            if (samples.Length == 0) return;

            double sum = 0;
            for (int i = 0; i < samples.Length; i++) sum += samples[i] * samples[i];
            float rms = (float)Math.Sqrt(sum / samples.Length);
            long now = Stopwatch.GetTimestamp();

            lock (_audioGate)
            {
                if (rms >= VoiceRmsThreshold)
                    Interlocked.Exchange(ref _lastVoiceTicks, now);

                // Ignore quiet system noise until a speech-like sound starts.
                if (_currentSpeech.Count == 0 && rms < VoiceRmsThreshold)
                    return;

                _currentSpeech.AddRange(samples);
                if (_currentSpeech.Count >= (int)(TargetSampleRate * MaxSegmentSeconds))
                    FlushSpeechLocked();
            }
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke("تعذر قراءة صوت الجهاز: " + ex.Message);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception != null)
            StatusChanged?.Invoke("توقف التقاط الصوت بسبب خطأ: " + e.Exception.Message);
    }

    private async Task MonitorSilenceAsync()
    {
        try
        {
            while (!_shutdown.IsCancellationRequested)
            {
                await Task.Delay(100, _shutdown.Token).ConfigureAwait(false);
                long lastVoice = Interlocked.Read(ref _lastVoiceTicks);
                if (lastVoice == 0) continue;

                double quietFor = (Stopwatch.GetTimestamp() - lastVoice) / (double)Stopwatch.Frequency;
                if (quietFor < SilenceSeconds) continue;

                lock (_audioGate)
                {
                    // Recheck after acquiring the lock so new speech cannot be flushed
                    // by a silence timer that was scheduled for the previous phrase.
                    long latestVoice = Interlocked.Read(ref _lastVoiceTicks);
                    double latestQuiet = latestVoice == 0 ? 0 :
                        (Stopwatch.GetTimestamp() - latestVoice) / (double)Stopwatch.Frequency;
                    if (latestQuiet < SilenceSeconds) continue;

                    if (_currentSpeech.Count >= MinSegmentSamples)
                        FlushSpeechLocked();
                    else if (_currentSpeech.Count > 0)
                        _currentSpeech.Clear();
                    Interlocked.Exchange(ref _lastVoiceTicks, 0);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void FlushSpeechLocked()
    {
        if (_currentSpeech.Count < MinSegmentSamples)
        {
            _currentSpeech.Clear();
            Interlocked.Exchange(ref _lastVoiceTicks, 0);
            return;
        }

        var segment = _currentSpeech.ToArray();
        _currentSpeech.Clear();
        Interlocked.Exchange(ref _lastVoiceTicks, 0);
        _segments.Writer.TryWrite(segment);
    }

    private async Task ProcessSegmentsAsync()
    {
        try
        {
            // Build the native processor once and reuse it for every segment. Rebuilding
            // it for each short audio chunk adds avoidable setup and allocation overhead.
            // Limit CPU threads so recognition is less likely to starve the running game.
            var factory = _factory ?? throw new InvalidOperationException("محرك Whisper غير جاهز.");
            await using var processor = factory.CreateBuilder()
                .WithLanguage("en")
                .WithThreads(Math.Clamp(Environment.ProcessorCount / 3, 2, 4))
                .Build();

            await foreach (var samples in _segments.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    var transcript = await TranscribeAsync(samples, processor).ConfigureAwait(false);
                    transcript = TextNormalizer.Normalize(transcript);
                    if (!LooksLikeSpeech(transcript)) continue;

                    long now = Stopwatch.GetTimestamp();
                    if (string.Equals(transcript, _lastTranscript, StringComparison.OrdinalIgnoreCase)
                        && (now - _lastTranscriptTicks) < 8 * Stopwatch.Frequency)
                        continue;

                    _lastTranscript = transcript;
                    _lastTranscriptTicks = now;
                    StatusChanged?.Invoke("تم التعرف على كلام: " + Limit(transcript, 90));
                    // Never wait for translation here: keep recognizing newer speech.
                    _transcripts.Writer.TryWrite(transcript);
                }
                catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    StatusChanged?.Invoke("خطأ في تحويل الكلام أو ترجمته: " + ex.Message);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task ProcessTranslationsAsync()
    {
        try
        {
            await foreach (var transcript in _transcripts.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    var result = await _resolver.ResolveAsync(transcript, _shutdown.Token).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(result.Text))
                        Translated?.Invoke(transcript, result.Text.Trim());
                }
                catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    StatusChanged?.Invoke("خطأ في ترجمة الكلام: " + ex.Message);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private static async Task<string> TranscribeAsync(float[] samples, WhisperProcessor processor)
    {
        using var wav = CreateWavStream(samples);
        var text = new StringBuilder();

        await foreach (var segment in processor.ProcessAsync(wav).ConfigureAwait(false))
        {
            if (!string.IsNullOrWhiteSpace(segment.Text))
            {
                if (text.Length > 0) text.Append(' ');
                text.Append(segment.Text.Trim());
            }
        }

        return text.ToString();
    }

    private static bool LooksLikeSpeech(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 450) return false;
        int letters = text.Count(char.IsLetter);
        int visible = text.Count(ch => !char.IsWhiteSpace(ch));
        if (letters < 2 || visible == 0 || letters < visible * 0.48) return false;
        return true;
    }

    private static string Limit(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";

    private static MemoryStream CreateWavStream(float[] samples)
    {
        var stream = new MemoryStream(44 + samples.Length * 2);
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            int dataLength = samples.Length * 2;
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataLength);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);                 // PCM
            writer.Write((short)1);                 // mono
            writer.Write(TargetSampleRate);
            writer.Write(TargetSampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataLength);

            foreach (float sample in samples)
            {
                float clamped = Math.Clamp(sample, -1f, 1f);
                short pcm = (short)Math.Round(clamped * (clamped < 0 ? 32768f : 32767f));
                writer.Write(pcm);
            }
        }
        stream.Position = 0;
        return stream;
    }

    private static float[] ConvertTo16KhzMono(byte[] buffer, int bytesRecorded, WaveFormat format)
    {
        int channels = Math.Max(1, format.Channels);
        int bytesPerSample = Math.Max(1, format.BitsPerSample / 8);
        int blockAlign = Math.Max(format.BlockAlign, channels * bytesPerSample);
        int frames = bytesRecorded / blockAlign;
        if (frames < 2 || format.SampleRate <= 0) return Array.Empty<float>();

        bool float32 = format.BitsPerSample == 32 &&
            (format.Encoding == WaveFormatEncoding.IeeeFloat || format.Encoding == WaveFormatEncoding.Extensible);

        float ReadMono(int frame)
        {
            double total = 0;
            int baseOffset = frame * blockAlign;
            for (int channel = 0; channel < channels; channel++)
            {
                int offset = baseOffset + channel * bytesPerSample;
                float value = format.BitsPerSample switch
                {
                    8 => (buffer[offset] - 128) / 128f,
                    16 => BitConverter.ToInt16(buffer, offset) / 32768f,
                    24 => ReadPcm24(buffer, offset),
                    32 when float32 => BitConverter.ToSingle(buffer, offset),
                    32 => BitConverter.ToInt32(buffer, offset) / 2147483648f,
                    _ => 0f
                };
                if (!float.IsFinite(value)) value = 0;
                total += Math.Clamp(value, -1f, 1f);
            }
            return (float)(total / channels);
        }

        double ratio = format.SampleRate / (double)TargetSampleRate;
        int outputCount = Math.Max(1, (int)Math.Round(frames / ratio));
        var output = new float[outputCount];
        for (int i = 0; i < outputCount; i++)
        {
            double position = i * ratio;
            int left = Math.Min((int)position, frames - 1);
            int right = Math.Min(left + 1, frames - 1);
            float fraction = (float)(position - left);
            float a = ReadMono(left), b = ReadMono(right);
            output[i] = Math.Clamp(a + (b - a) * fraction, -1f, 1f);
        }
        return output;
    }

    private static float ReadPcm24(byte[] buffer, int offset)
    {
        int value = buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16);
        if ((value & 0x800000) != 0) value |= unchecked((int)0xFF000000);
        return value / 8388608f;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        try
        {
            if (_capture != null)
            {
                _capture.DataAvailable -= OnAudioData;
                _capture.RecordingStopped -= OnRecordingStopped;
                try { _capture.StopRecording(); } catch { }
                _capture.Dispose();
                _capture = null;
            }

            lock (_audioGate) FlushSpeechLocked();
            _segments.Writer.TryComplete();
            _shutdown.Cancel();

            if (_silenceMonitor != null)
            {
                try { await _silenceMonitor.ConfigureAwait(false); } catch { }
            }
            if (_worker != null)
            {
                try { await _worker.ConfigureAwait(false); } catch { }
            }
            if (_translationWorker != null)
            {
                try { await _translationWorker.ConfigureAwait(false); } catch { }
            }

            _factory?.Dispose();
            _factory = null;
        }
        finally
        {
            _shutdown.Dispose();
            StatusChanged?.Invoke("توقفت ترجمة الصوت.");
        }
    }
}
