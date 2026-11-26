using ITKnowledgeBase.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>
/// Validates the local embedding model end-to-end: it loads, produces normalized 384-dim
/// vectors, and — the point of semantic search — scores related text higher than unrelated.
/// The model (~90 MB) is git-ignored and bundled only at deploy time, so these tests no-op
/// on CI (where it's absent) and run for real on a dev box that has fetched it.
/// </summary>
public class EmbeddingTests
{
    private static EmbeddingService Load()
    {
        // Walk up from the test binary to the repo root (contains ITKnowledgeBase.csproj).
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ITKnowledgeBase.csproj")))
            dir = dir.Parent;
        var modelDir = Path.Combine(dir?.FullName ?? ".", "ml-models", "all-MiniLM-L6-v2");
        return new EmbeddingService(modelDir, NullLogger<EmbeddingService>.Instance);
    }

    [Fact]
    public void Produces_normalized_384_dim_vectors()
    {
        var svc = Load();
        if (!svc.Available) return; // model not fetched (e.g. CI) — nothing to test

        var v = svc.Embed("reset the corporate VPN connection");
        Assert.NotNull(v);
        Assert.Equal(EmbeddingService.Dim, v!.Length);
        var norm = Math.Sqrt(v.Sum(x => (double)x * x));
        Assert.InRange(norm, 0.99, 1.01); // L2-normalized
    }

    [Fact]
    public void Related_text_scores_higher_than_unrelated()
    {
        var svc = Load();
        if (!svc.Available) return;

        var query = svc.Embed("my VPN keeps disconnecting")!;
        var related = svc.Embed("How to reconnect the corporate VPN when the tunnel drops")!;
        var unrelated = svc.Embed("Order new ergonomic office chairs for the meeting room")!;

        var simRelated = EmbeddingService.Cosine(query, related);
        var simUnrelated = EmbeddingService.Cosine(query, unrelated);

        Assert.True(simRelated > simUnrelated,
            $"expected related ({simRelated:F3}) > unrelated ({simUnrelated:F3})");
    }

    [Fact]
    public void Byte_round_trip_preserves_the_vector()
    {
        var svc = Load();
        if (!svc.Available) return;

        var v = svc.Embed("disk is full on the C drive")!;
        var back = EmbeddingService.FromBytes(EmbeddingService.ToBytes(v));
        Assert.Equal(v, back);
    }
}
