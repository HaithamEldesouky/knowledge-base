using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>Creates, removes and resolves cross-links between content items.</summary>
public class LinkService
{
    private readonly AppDbContext _db;
    public LinkService(AppDbContext db) => _db = db;

    public static readonly string[] Types = ContentTypes.All;

    private static string UrlFor(string type, int id) => ContentTypes.DetailsUrl(type, id);

    /// <summary>All items linked to (type,id), in either direction. Drafts the caller
    /// can't see are filtered out automatically by the DbContext query filters.</summary>
    public async Task<List<RelatedItem>> GetRelatedAsync(string type, int id, CancellationToken ct = default)
    {
        var links = await _db.Links
            .Where(l => (l.FromType == type && l.FromId == id) || (l.ToType == type && l.ToId == id))
            .ToListAsync(ct);

        // The "other" end of each link.
        var ends = links.Select(l => (l.FromType == type && l.FromId == id)
            ? (LinkId: l.Id, Type: l.ToType, Id: l.ToId)
            : (LinkId: l.Id, Type: l.FromType, Id: l.FromId)).ToList();

        var result = new List<RelatedItem>();
        foreach (var group in ends.GroupBy(e => e.Type))
        {
            var ids = group.Select(g => g.Id).Distinct().ToList();
            var titles = await _db.ResolveTitlesAsync(group.Key, ids, ct: ct);
            foreach (var e in group)
            {
                if (titles.TryGetValue(e.Id, out var title))
                    result.Add(new RelatedItem(e.LinkId, e.Type, e.Id, title, UrlFor(e.Type, e.Id)));
            }
        }
        return result.OrderBy(r => r.Type).ThenBy(r => r.Title).ToList();
    }

    /// <summary>Search across all content types for a link target.</summary>
    public async Task<List<LinkSearchItem>> SearchAsync(string q, string? excludeType, int? excludeId, CancellationToken ct = default)
    {
        q = (q ?? "").Trim().ToLower();
        if (q.Length < 1) return new();

        var hits = new List<LinkSearchItem>();
        hits.AddRange(await _db.Projects.Where(p => p.Name.ToLower().Contains(q)).OrderBy(p => p.Name).Take(6)
            .Select(p => new LinkSearchItem("Project", p.Id, p.Name)).ToListAsync(ct));
        hits.AddRange(await _db.Solutions.Where(s => s.Title.ToLower().Contains(q)).OrderBy(s => s.Title).Take(6)
            .Select(s => new LinkSearchItem("Solution", s.Id, s.Title)).ToListAsync(ct));
        hits.AddRange(await _db.Scripts.Where(s => s.Title.ToLower().Contains(q)).OrderBy(s => s.Title).Take(6)
            .Select(s => new LinkSearchItem("Script", s.Id, s.Title)).ToListAsync(ct));
        hits.AddRange(await _db.TaskReports.Where(r => r.Title.ToLower().Contains(q)).OrderBy(r => r.Title).Take(6)
            .Select(r => new LinkSearchItem("TaskReport", r.Id, r.Title)).ToListAsync(ct));
        hits.AddRange(await _db.Requests.Where(r => r.Title.ToLower().Contains(q)).OrderBy(r => r.Title).Take(6)
            .Select(r => new LinkSearchItem("Request", r.Id, r.Title)).ToListAsync(ct));

        return hits.Where(h => !(h.Type == excludeType && h.Id == excludeId)).Take(10).ToList();
    }

    public async Task<bool> AddAsync(string fromType, int fromId, string toType, int toId, string? user, CancellationToken ct = default)
    {
        if (!Types.Contains(fromType) || !Types.Contains(toType)) return false;
        if (fromType == toType && fromId == toId) return false;
        // A link to a deleted item would be stored as an orphan.
        if (!await ExistsAsync(fromType, fromId, ct) || !await ExistsAsync(toType, toId, ct)) return false;

        // Store one row per pair regardless of direction (normalize order).
        var (aT, aI, bT, bI) = Normalize(fromType, fromId, toType, toId);
        bool exists = await _db.Links.AnyAsync(l =>
            l.FromType == aT && l.FromId == aI && l.ToType == bT && l.ToId == bI, ct);
        if (exists) return false;

        _db.Links.Add(new ItemLink { FromType = aT, FromId = aI, ToType = bT, ToId = bI, CreatedBy = user });
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Does the content item still exist, whatever its draft state? Notes and links
    /// check it before they are stored, so a deleted item leaves no orphans.</summary>
    public async Task<bool> ExistsAsync(string type, int id, CancellationToken ct = default)
        => await _db.ResolveTitleAsync(type, id, ignoreFilters: true, ct) is not null;

    public async Task RemoveAsync(int linkId, CancellationToken ct = default)
    {
        var link = await _db.Links.FindAsync(new object[] { linkId }, ct);
        if (link is not null) { _db.Links.Remove(link); await _db.SaveChangesAsync(ct); }
    }

    // Deterministic ordering so (A→B) and (B→A) collapse to one stored row.
    private static (string, int, string, int) Normalize(string t1, int i1, string t2, int i2)
    {
        var key1 = $"{t1}:{i1}";
        var key2 = $"{t2}:{i2}";
        return string.CompareOrdinal(key1, key2) <= 0 ? (t1, i1, t2, i2) : (t2, i2, t1, i1);
    }
}
