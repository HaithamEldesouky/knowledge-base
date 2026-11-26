using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Builds and queries the semantic index: turns each content item (Project/Solution/Script/
/// TaskReport) into one embedding stored in <see cref="ContentEmbedding"/>, and scores a query
/// embedding against them. Indexing ignores draft filters (everything is embedded); visibility
/// is enforced later when the matching items are loaded back through EF at search time.
/// </summary>
public sealed class SearchIndexService
{
    private readonly AppDbContext _db;
    private readonly EmbeddingService _embed;

    public SearchIndexService(AppDbContext db, EmbeddingService embed) { _db = db; _embed = embed; }

    public bool Available => _embed.Available;

    /// <summary>Re-embed every content item whose text changed; drop vectors for deleted items.
    /// Returns the number of items (re)embedded.</summary>
    public async Task<int> RebuildAsync(CancellationToken ct = default)
    {
        if (!_embed.Available) return 0;
        int changed = 0;
        foreach (var type in ContentTypes.All)
        {
            var texts = await BuildTextsAsync(type, ct);              // id -> searchable text (all rows)
            var existing = await _db.ContentEmbeddings
                .Where(e => e.EntityType == type)
                .ToDictionaryAsync(e => e.EntityId, ct);

            foreach (var (id, text) in texts)
            {
                var hash = EmbeddingService.Hash(text);
                if (existing.TryGetValue(id, out var row) && row.TextHash == hash && row.Model == EmbeddingService.ModelId)
                    continue; // unchanged
                var vec = _embed.Embed(text);
                if (vec is null) continue;
                if (row is null)
                {
                    _db.ContentEmbeddings.Add(new ContentEmbedding
                    {
                        EntityType = type, EntityId = id, Model = EmbeddingService.ModelId,
                        Dim = vec.Length, Vector = EmbeddingService.ToBytes(vec), TextHash = hash, UpdatedAt = DateTime.UtcNow
                    });
                }
                else
                {
                    row.Model = EmbeddingService.ModelId; row.Dim = vec.Length;
                    row.Vector = EmbeddingService.ToBytes(vec); row.TextHash = hash; row.UpdatedAt = DateTime.UtcNow;
                }
                changed++;
            }

            // Drop embeddings whose item no longer exists.
            var live = texts.Keys.ToHashSet();
            var stale = existing.Values.Where(e => !live.Contains(e.EntityId)).ToList();
            if (stale.Count > 0) _db.ContentEmbeddings.RemoveRange(stale);
        }
        await _db.SaveChangesAsync(ct);
        return changed;
    }

    /// <summary>Score all stored vectors of one type against a query vector; return id → cosine
    /// for the top <paramref name="k"/> above <paramref name="min"/>. Brute-force (small corpus).</summary>
    public async Task<Dictionary<int, float>> ScoreAsync(string type, float[] queryVec, int k = 20, float min = 0.30f, CancellationToken ct = default)
    {
        var rows = await _db.ContentEmbeddings.Where(e => e.EntityType == type).ToListAsync(ct);
        return rows
            .Select(r => (r.EntityId, Score: EmbeddingService.Cosine(queryVec, EmbeddingService.FromBytes(r.Vector))))
            .Where(x => x.Score >= min)
            .OrderByDescending(x => x.Score)
            .Take(k)
            .ToDictionary(x => x.EntityId, x => x.Score);
    }

    // --- searchable-text assembly (ignores draft filters: index everything) ------------------
    private async Task<Dictionary<int, string>> BuildTextsAsync(string type, CancellationToken ct)
    {
        // Attachment text per owner id, for this type.
        var atts = await _db.Attachments.IgnoreQueryFilters()
            .Where(a => a.OwnerType == type && a.TextContent != null && a.TextContent != "")
            .Select(a => new { a.OwnerId, a.FileName, a.TextContent })
            .ToListAsync(ct);
        var attByOwner = atts.GroupBy(a => a.OwnerId)
            .ToDictionary(g => g.Key, g => string.Join(" ", g.Select(a => a.FileName + " " + a.TextContent)));

        string WithAtt(int id, string head) =>
            attByOwner.TryGetValue(id, out var t) ? head + " " + t : head;

        switch (type)
        {
            case "Project":
                return (await _db.Projects.IgnoreQueryFilters().ToListAsync(ct))
                    .ToDictionary(p => p.Id, p => WithAtt(p.Id,
                        Join(p.Name, p.Summary, p.Tags, Strip(p.HowToUseHtml), Strip(p.BuildDocsHtml), p.VideoTranscript)));
            case "Solution":
                return (await _db.Solutions.IgnoreQueryFilters().ToListAsync(ct))
                    .ToDictionary(s => s.Id, s => WithAtt(s.Id,
                        Join(s.Title, s.Category, s.Summary, s.Tags, Strip(s.ContentHtml))));
            case "Script":
                return (await _db.Scripts.IgnoreQueryFilters().ToListAsync(ct))
                    .ToDictionary(s => s.Id, s => WithAtt(s.Id,
                        Join(s.Title, s.Description, s.Language, s.Tags, s.Code)));
            case "TaskReport":
                return (await _db.TaskReports.IgnoreQueryFilters().ToListAsync(ct))
                    .ToDictionary(r => r.Id, r => WithAtt(r.Id,
                        Join(r.Title, r.Category, r.Summary, r.Tags, Strip(r.ContentHtml))));
            case "Request":
                return (await _db.Requests.IgnoreQueryFilters().ToListAsync(ct))
                    .ToDictionary(r => r.Id, r => WithAtt(r.Id,
                        Join(r.Title, r.Category, r.Handling, r.TemplateName, r.Summary, r.Tags, Strip(r.ContentHtml))));
            default:
                return new Dictionary<int, string>();
        }
    }

    // Title/summary/tags first so they land inside the model's token window; then body.
    private static string Join(params string?[] parts) =>
        string.Join(". ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    private static readonly Regex TagRx = new("<[^>]+>", RegexOptions.Compiled);
    private static string Strip(string? html) =>
        string.IsNullOrEmpty(html) ? "" : WebUtility.HtmlDecode(TagRx.Replace(html, " ")).Trim();
}
