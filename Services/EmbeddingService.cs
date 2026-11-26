using System.Security.Cryptography;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Turns text into a 384-dim embedding vector using a local ONNX sentence model
/// (all-MiniLM-L6-v2), entirely in-process on CPU — no external service, no network.
/// The model files live under <c>ml-models/all-MiniLM-L6-v2/</c> (bundled into the deploy
/// package). If they're absent, <see cref="Available"/> is false and callers fall back to
/// keyword-only search. Registered as a singleton (the model loads once).
/// </summary>
public sealed class EmbeddingService : IDisposable
{
    public const string ModelId = "all-MiniLM-L6-v2";
    public const int Dim = 384;
    private const int MaxTokens = 256;

    private readonly InferenceSession? _session;
    private readonly BertTokenizer? _tokenizer;
    private readonly string _inputIdsName = "input_ids";
    private readonly string _attentionMaskName = "attention_mask";
    private readonly string _tokenTypeName = "token_type_ids";
    private readonly string _outputName = "last_hidden_state";
    private readonly object _lock = new();

    /// <summary>True when the model loaded and embeddings can be produced.</summary>
    public bool Available { get; }

    /// <param name="modelDir">Folder holding model.onnx + vocab.txt (…/ml-models/all-MiniLM-L6-v2).</param>
    public EmbeddingService(string modelDir, ILogger<EmbeddingService> log)
    {
        try
        {
            var modelPath = Path.Combine(modelDir, "model.onnx");
            var vocabPath = Path.Combine(modelDir, "vocab.txt");
            if (!File.Exists(modelPath) || !File.Exists(vocabPath))
            {
                log.LogWarning("Embedding model not found under {Dir}; semantic search disabled.", modelDir);
                return;
            }
            _session = new InferenceSession(modelPath);
            _tokenizer = BertTokenizer.Create(vocabPath);

            // Resolve I/O tensor names from the model so we don't hard-depend on exact spellings.
            foreach (var n in _session.InputMetadata.Keys)
            {
                if (n.Contains("input_ids")) _inputIdsName = n;
                else if (n.Contains("attention")) _attentionMaskName = n;
                else if (n.Contains("token_type")) _tokenTypeName = n;
            }
            _outputName = _session.OutputMetadata.Keys.First();
            Available = true;
            log.LogInformation("Embedding model loaded: {Model} ({Dim}-dim).", ModelId, Dim);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Failed to load embedding model; semantic search disabled.");
        }
    }

    /// <summary>Embed a single string into an L2-normalized vector, or null if unavailable/empty.</summary>
    public float[]? Embed(string? text)
    {
        if (!Available || string.IsNullOrWhiteSpace(text)) return null;

        lock (_lock)
        {
            IReadOnlyList<int> ids = _tokenizer!.EncodeToIds(text);
            int n = Math.Min(ids.Count, MaxTokens);
            if (n == 0) return null;

            var idArr = new long[n];
            var mask = new long[n];
            var types = new long[n];
            for (int i = 0; i < n; i++) { idArr[i] = ids[i]; mask[i] = 1L; types[i] = 0L; }

            var shape = new[] { 1, n };
            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor(_inputIdsName, new DenseTensor<long>(idArr, shape)),
                NamedOnnxValue.CreateFromTensor(_attentionMaskName, new DenseTensor<long>(mask, shape)),
            };
            if (_session!.InputMetadata.ContainsKey(_tokenTypeName))
                inputs.Add(NamedOnnxValue.CreateFromTensor(_tokenTypeName, new DenseTensor<long>(types, shape)));

            using var results = _session.Run(inputs);
            var hidden = results.First(r => r.Name == _outputName).AsTensor<float>(); // [1, n, Dim]

            // Mean-pool token vectors, then L2-normalize (so cosine == dot product).
            var vec = new float[Dim];
            for (int t = 0; t < n; t++)
                for (int d = 0; d < Dim; d++)
                    vec[d] += hidden[0, t, d];
            double norm = 0;
            for (int d = 0; d < Dim; d++) { vec[d] /= n; norm += (double)vec[d] * vec[d]; }
            norm = Math.Sqrt(norm);
            if (norm > 0) for (int d = 0; d < Dim; d++) vec[d] = (float)(vec[d] / norm);
            return vec;
        }
    }

    // --- storage + math helpers -------------------------------------------------
    public static byte[] ToBytes(float[] v) { var b = new byte[v.Length * 4]; Buffer.BlockCopy(v, 0, b, 0, b.Length); return b; }
    public static float[] FromBytes(byte[] b) { var v = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, v, 0, b.Length); return v; }

    /// <summary>Cosine similarity for two L2-normalized vectors (== dot product).</summary>
    public static float Cosine(float[] a, float[] b)
    {
        double dot = 0;
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++) dot += (double)a[i] * b[i];
        return (float)dot;
    }

    /// <summary>Stable hash of the source text, so unchanged content isn't re-embedded.</summary>
    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public void Dispose() => _session?.Dispose();
}
