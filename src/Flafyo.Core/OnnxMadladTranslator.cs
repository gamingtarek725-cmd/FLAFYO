using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Flafyo.Core;

/// <summary>
/// MADLAD-400 3B INT4 runtime using the upstream reduced-RAM four-graph layout:
/// shared 8-bit embeddings, 4-bit encoder, cache initializer, and decoder.
/// </summary>
public sealed class OnnxMadladTranslator : ITranslator, IDisposable
{
    private const int LayerCount = 32;
    private const int AttentionHeads = 16;
    private const int HeadDimension = 128;
    private const int DecoderStartToken = 0;
    private const int PadToken = 1;
    private const int EndToken = 2;
    private const int MaxInputTokens = 512;
    private const int MaxOutputTokens = 256;

    private static readonly Regex SentenceSplit = new(@"(?<=[.!?…])\\s+", RegexOptions.Compiled);
    private readonly InferenceSession _encoder, _decoder, _initializer, _embedding;
    private readonly SessionOptions _options;
    private readonly MadladTokenizer _tokenizer;
    private readonly string[] _encoderCacheOutputNames;
    private readonly string[] _decoderCacheOutputNames;

    private OnnxMadladTranslator(InferenceSession encoder, InferenceSession decoder,
        InferenceSession initializer, InferenceSession embedding, SessionOptions options, MadladTokenizer tokenizer)
    {
        _encoder = encoder;
        _decoder = decoder;
        _initializer = initializer;
        _embedding = embedding;
        _options = options;
        _tokenizer = tokenizer;
        _encoderCacheOutputNames = Enumerable.Range(0, LayerCount)
            .SelectMany(i => new[] { $"present.{i}.encoder.key", $"present.{i}.encoder.value" }).ToArray();
        _decoderCacheOutputNames = Enumerable.Range(0, LayerCount)
            .SelectMany(i => new[] { $"present.{i}.decoder.key", $"present.{i}.decoder.value" }).ToArray();
    }

    public static OnnxMadladTranslator Load(string dir, int threads = 1)
    {
        if (!MadladModelInstaller.IsInstalled(dir))
            throw new InvalidOperationException("MADLAD model pack is incomplete. Install the verified MADLAD-400 3B pack first.");

        var onnx = Path.Combine(dir, "onnx");
        var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Clamp(threads, 1, 2),
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_EXTENDED,
            EnableCpuMemArena = true,
            EnableMemoryPattern = true
        };

        InferenceSession? encoder = null;
        InferenceSession? decoder = null;
        InferenceSession? initializer = null;
        InferenceSession? embedding = null;
        try
        {
            embedding = new InferenceSession(Path.Combine(onnx, "madlad_embed_8bit.onnx"), options);
            encoder = new InferenceSession(Path.Combine(onnx, "madlad_encoder_4bit.onnx"), options);
            initializer = new InferenceSession(Path.Combine(onnx, "madlad_cache_initializer_4bit.onnx"), options);
            decoder = new InferenceSession(Path.Combine(onnx, "madlad_decoder_4bit.onnx"), options);

            RequireInputs(embedding, new[] { "input_ids" }, "embedding");
            RequireOutputs(embedding, new[] { "embed_matrix" }, "embedding");
            RequireInputs(encoder, new[] { "input_ids", "attention_mask", "embed_matrix" }, "encoder");
            RequireOutputs(encoder, new[] { "last_hidden_state" }, "encoder");
            RequireInputs(initializer, new[] { "encoder_hidden_states" }, "cache initializer");
            RequireOutputs(initializer, Enumerable.Range(0, LayerCount)
                .SelectMany(i => new[] { $"present.{i}.encoder.key", $"present.{i}.encoder.value" }), "cache initializer");

            var decoderInputs = new List<string> { "input_ids", "embed_matrix", "encoder_attention_mask" };
            for (int i = 0; i < LayerCount; i++)
            {
                decoderInputs.Add($"past_key_values.{i}.decoder.key");
                decoderInputs.Add($"past_key_values.{i}.decoder.value");
                decoderInputs.Add($"past_key_values.{i}.encoder.key");
                decoderInputs.Add($"past_key_values.{i}.encoder.value");
            }
            RequireInputs(decoder, decoderInputs, "decoder");
            var decoderOutputs = new List<string> { "logits" };
            for (int i = 0; i < LayerCount; i++)
            {
                decoderOutputs.Add($"present.{i}.decoder.key");
                decoderOutputs.Add($"present.{i}.decoder.value");
            }
            RequireOutputs(decoder, decoderOutputs, "decoder");

            var tokenizer = MadladTokenizer.Load(Path.Combine(dir, "spiece.model"));
            _ = tokenizer.LanguageTokenId("ar");
            return new OnnxMadladTranslator(encoder, decoder, initializer, embedding, options, tokenizer);
        }
        catch
        {
            decoder?.Dispose();
            initializer?.Dispose();
            encoder?.Dispose();
            embedding?.Dispose();
            options.Dispose();
            throw;
        }
    }

    private static void RequireInputs(InferenceSession session, IEnumerable<string> expected, string graph)
    {
        var missing = expected.Where(name => !session.InputMetadata.ContainsKey(name)).ToArray();
        if (missing.Length > 0)
            throw new InvalidDataException($"MADLAD {graph} graph is incompatible. Missing input(s): {string.Join(", ", missing.Take(8))}.");
    }

    private static void RequireOutputs(InferenceSession session, IEnumerable<string> expected, string graph)
    {
        var missing = expected.Where(name => !session.OutputMetadata.ContainsKey(name)).ToArray();
        if (missing.Length > 0)
            throw new InvalidDataException($"MADLAD {graph} graph is incompatible. Missing output(s): {string.Join(", ", missing.Take(8))}.");
    }

    public Task<string> TranslateAsync(string text, CancellationToken ct) =>
        Task.Run(() => TranslateSync(text, ct), ct);

    public string TranslateSync(string text, CancellationToken ct)
    {
        text = text.Trim();
        if (text.Length == 0) return string.Empty;
        var translated = new List<string>();
        foreach (var segment in SentenceSplit.Split(text))
        {
            var sentence = segment.Trim();
            if (sentence.Length == 0) continue;
            ct.ThrowIfCancellationRequested();
            translated.Add(TranslateSentence(sentence, ct));
        }
        return string.Join(" ", translated.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private string TranslateSentence(string sentence, CancellationToken ct)
    {
        var sourceIds = _tokenizer.Encode(sentence, "ar");
        if (sourceIds.Length > MaxInputTokens)
            sourceIds = sourceIds.Take(MaxInputTokens - 1).Append(EndToken).ToArray();

        var source = sourceIds.Select(id => (long)id).ToArray();
        var sourceShape = new[] { 1, source.Length };
        var sourceTensor = new DenseTensor<long>(source, sourceShape);
        var sourceMask = new DenseTensor<long>(Enumerable.Repeat(1L, source.Length).ToArray(), sourceShape);

        using var sourceEmbeddingResults = _embedding.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor("input_ids", sourceTensor)
        });
        var sourceEmbeddings = sourceEmbeddingResults.First(value => value.Name == "embed_matrix")
            .AsTensor<float>().ToDenseTensor();

        using var encoderResults = _encoder.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor("input_ids", sourceTensor),
            NamedOnnxValue.CreateFromTensor("attention_mask", sourceMask),
            NamedOnnxValue.CreateFromTensor("embed_matrix", sourceEmbeddings)
        });
        var encoderHidden = encoderResults.First(value => value.Name == "last_hidden_state")
            .AsTensor<float>().ToDenseTensor();

        using var initializerResults = _initializer.Run(_encoderCacheOutputNames,
            new[] { NamedOnnxValue.CreateFromTensor("encoder_hidden_states", encoderHidden) });
        var encoderCache = _encoderCacheOutputNames.ToDictionary(
            name => name,
            name => initializerResults.First(value => value.Name == name).AsTensor<float>().ToDenseTensor(),
            StringComparer.Ordinal);

        var generated = new List<int>();
        long[] currentIds = { DecoderStartToken };
        var decoderCache = new Dictionary<string, DenseTensor<float>>(StringComparer.Ordinal);
        var requestedOutputs = new[] { "logits" }.Concat(_decoderCacheOutputNames).ToArray();

        for (int step = 0; step < MaxOutputTokens; step++)
        {
            ct.ThrowIfCancellationRequested();
            var currentTensor = new DenseTensor<long>(currentIds, new[] { 1, currentIds.Length });

            using var embeddingResults = _embedding.Run(new[]
            {
                NamedOnnxValue.CreateFromTensor("input_ids", currentTensor)
            });
            var currentEmbeddings = embeddingResults.First(value => value.Name == "embed_matrix")
                .AsTensor<float>().ToDenseTensor();

            var decoderInputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor("input_ids", currentTensor),
                NamedOnnxValue.CreateFromTensor("embed_matrix", currentEmbeddings),
                NamedOnnxValue.CreateFromTensor("encoder_attention_mask", sourceMask)
            };

            for (int layer = 0; layer < LayerCount; layer++)
            {
                foreach (var kind in new[] { "key", "value" })
                {
                    var decoderName = $"past_key_values.{layer}.decoder.{kind}";
                    var encoderName = $"past_key_values.{layer}.encoder.{kind}";
                    var decoderTensor = decoderCache.TryGetValue(decoderName, out var cached)
                        ? cached
                        : new DenseTensor<float>(Array.Empty<float>(), new[] { 1, AttentionHeads, 0, HeadDimension });
                    decoderInputs.Add(NamedOnnxValue.CreateFromTensor(decoderName, decoderTensor));
                    decoderInputs.Add(NamedOnnxValue.CreateFromTensor(encoderName, encoderCache[$"present.{layer}.encoder.{kind}"]));
                }
            }

            using var decoderResults = _decoder.Run(requestedOutputs, decoderInputs);
            var logits = decoderResults.First(value => value.Name == "logits").AsTensor<float>();
            if (logits.Rank != 3 || logits.Dimensions[0] != 1 || logits.Dimensions[1] < 1 || logits.Dimensions[2] <= 0)
                throw new InvalidDataException("MADLAD decoder returned an unexpected logits tensor shape.");

            var values = logits.ToArray();
            var vocabSize = logits.Dimensions[2];
            var offset = (logits.Dimensions[1] - 1) * vocabSize;
            int nextToken = -1;
            float best = float.NegativeInfinity;
            for (int token = 0; token < vocabSize; token++)
            {
                if (token == DecoderStartToken || token == PadToken) continue;
                var score = values[offset + token];
                if (score > best)
                {
                    best = score;
                    nextToken = token;
                }
            }

            if (nextToken < 0 || nextToken == EndToken) break;
            generated.Add(nextToken);

            decoderCache.Clear();
            foreach (var name in _decoderCacheOutputNames)
            {
                var inputName = "past_key_values." + name["present.".Length..];
                decoderCache[inputName] = decoderResults.First(value => value.Name == name)
                    .AsTensor<float>().ToDenseTensor();
            }
            currentIds = new[] { (long)nextToken };
        }

        return _tokenizer.Decode(generated);
    }

    public void Dispose()
    {
        _decoder.Dispose();
        _initializer.Dispose();
        _encoder.Dispose();
        _embedding.Dispose();
        _options.Dispose();
    }
}
