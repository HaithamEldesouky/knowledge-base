using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages;

public class SearchModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly SearchIndexService _index;
    private readonly EmbeddingService _embed;
    public SearchModel(AppDbContext db, SearchIndexService index, EmbeddingService embed)
    {
        _db = db; _index = index; _embed = embed;
    }

    public string? Q { get; set; }
    public List<Project> Projects { get; set; } = new();
    public List<Solution> Solutions { get; set; } = new();
    public List<Script> Scripts { get; set; } = new();
    public List<TaskReport> TaskReports { get; set; } = new();
    public List<Request> Requests { get; set; } = new();
    public List<Contact> Contacts { get; set; } = new();
    public List<AttachmentHit> Attachments { get; set; } = new();
    public int Total => Projects.Count + Solutions.Count + Scripts.Count + TaskReports.Count + Requests.Count + Contacts.Count + Attachments.Count;

    /// <summary>Item keys (e.g. "Solution:12") that came from a semantic-only match, for a subtle badge.</summary>
    public HashSet<string> SemanticHits { get; } = new();

    public record AttachmentHit(int Id, string FileName, string OwnerType, string OwnerTitle, string Url, bool InText);

    public async Task OnGetAsync(string? q)
    {
        Q = q?.Trim();
        if (string.IsNullOrWhiteSpace(Q)) return;
        var t = Q.ToLower();
        // Every whitespace-separated term must match somewhere (AND); phrase-in-title ranks first.
        var terms = t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();

        var pq = _db.Projects.AsQueryable();
        foreach (var term in terms)
            pq = pq.Where(p => p.Name.ToLower().Contains(term) || (p.Summary != null && p.Summary.ToLower().Contains(term))
                || (p.Tags != null && p.Tags.ToLower().Contains(term)) || (p.HowToUseHtml != null && p.HowToUseHtml.ToLower().Contains(term))
                || (p.BuildDocsHtml != null && p.BuildDocsHtml.ToLower().Contains(term))
                || (p.VideoTranscript != null && p.VideoTranscript.ToLower().Contains(term)));
        Projects = (await pq.ToListAsync())
            .OrderBy(p => p.Name.ToLower().Contains(t) ? 0 : 1).ThenBy(p => p.Name).ToList();

        var sq = _db.Solutions.AsQueryable();
        foreach (var term in terms)
            sq = sq.Where(s => s.Title.ToLower().Contains(term) || s.Category.ToLower().Contains(term) || (s.Summary != null && s.Summary.ToLower().Contains(term))
                || (s.Tags != null && s.Tags.ToLower().Contains(term)) || (s.ContentHtml != null && s.ContentHtml.ToLower().Contains(term)));
        Solutions = (await sq.ToListAsync())
            .OrderBy(s => s.Title.ToLower().Contains(t) ? 0 : 1).ThenByDescending(s => s.UpdatedAt).ToList();

        var scq = _db.Scripts.AsQueryable();
        foreach (var term in terms)
            scq = scq.Where(s => s.Title.ToLower().Contains(term) || (s.Description != null && s.Description.ToLower().Contains(term))
                || s.Code.ToLower().Contains(term) || (s.Tags != null && s.Tags.ToLower().Contains(term)) || s.Language.ToLower().Contains(term));
        Scripts = (await scq.ToListAsync())
            .OrderBy(s => s.Title.ToLower().Contains(t) ? 0 : 1).ThenByDescending(s => s.UpdatedAt).ToList();

        var rq = _db.TaskReports.AsQueryable();
        foreach (var term in terms)
            rq = rq.Where(r => r.Title.ToLower().Contains(term) || r.Category.ToLower().Contains(term) || (r.Summary != null && r.Summary.ToLower().Contains(term))
                || (r.Tags != null && r.Tags.ToLower().Contains(term)) || (r.ContentHtml != null && r.ContentHtml.ToLower().Contains(term)));
        TaskReports = (await rq.ToListAsync())
            .OrderBy(r => r.Title.ToLower().Contains(t) ? 0 : 1).ThenByDescending(r => r.UpdatedAt).ToList();

        var rqq = _db.Requests.AsQueryable();
        foreach (var term in terms)
            rqq = rqq.Where(r => r.Title.ToLower().Contains(term) || r.Category.ToLower().Contains(term) || (r.Summary != null && r.Summary.ToLower().Contains(term))
                || (r.Handling != null && r.Handling.ToLower().Contains(term)) || (r.TemplateName != null && r.TemplateName.ToLower().Contains(term))
                || (r.Tags != null && r.Tags.ToLower().Contains(term)) || (r.ContentHtml != null && r.ContentHtml.ToLower().Contains(term)));
        Requests = (await rqq.ToListAsync())
            .OrderBy(r => r.Title.ToLower().Contains(t) ? 0 : 1).ThenBy(r => r.Title).ToList();

        var cq = _db.Contacts.AsQueryable();
        foreach (var term in terms)
            cq = cq.Where(c => c.ServiceName.ToLower().Contains(term) || c.Owners.ToLower().Contains(term)
                || (c.Url != null && c.Url.ToLower().Contains(term)) || (c.Category != null && c.Category.ToLower().Contains(term))
                || (c.Notes != null && c.Notes.ToLower().Contains(term)));
        Contacts = (await cq.ToListAsync())
            .OrderBy(c => c.ServiceName.ToLower().Contains(t) ? 0 : 1).ThenBy(c => c.ServiceName).ToList();

        await SearchAttachmentsAsync(terms);
        await BlendSemanticAsync();
    }

    // If semantic search is on and the model is loaded, append items the keyword pass missed
    // but that are semantically close to the query. Keyword hits keep their positions (no
    // regression); semantic-only items are appended in similarity order and flagged for a badge.
    private async Task BlendSemanticAsync()
    {
        // Semantic search is always on when the local model is available (no toggle).
        if (!_embed.Available || !_index.Available) return;
        var queryVec = _embed.Embed(Q);
        if (queryVec is null) return;

        await BlendAsync("Project", Projects, p => p.Id, ids => _db.Projects.Where(p => ids.Contains(p.Id)));
        await BlendAsync("Solution", Solutions, s => s.Id, ids => _db.Solutions.Where(s => ids.Contains(s.Id)));
        await BlendAsync("Script", Scripts, s => s.Id, ids => _db.Scripts.Where(s => ids.Contains(s.Id)));
        await BlendAsync("TaskReport", TaskReports, r => r.Id, ids => _db.TaskReports.Where(r => ids.Contains(r.Id)));
        await BlendAsync("Request", Requests, r => r.Id, ids => _db.Requests.Where(r => ids.Contains(r.Id)));

        // Append the semantically-close items of one type that the keyword pass missed. Candidate
        // ids come from the vector index; loading them through EF re-applies draft/ACL visibility,
        // so hidden items can't leak. Ordered by similarity; each flagged for the ✨ AI badge.
        async Task BlendAsync<T>(string type, List<T> results, Func<T, int> id, Func<List<int>, IQueryable<T>> load) where T : class
        {
            var known = results.Select(id).ToHashSet();
            var scores = await _index.ScoreAsync(type, queryVec);
            var addIds = scores.Keys.Where(x => !known.Contains(x)).ToList();
            if (addIds.Count == 0) return;
            var items = await load(addIds).ToListAsync();
            foreach (var item in items.OrderByDescending(i => scores[id(i)]))
            {
                results.Add(item);
                SemanticHits.Add($"{type}:{id(item)}");
            }
        }
    }

    // Attachment full-text search: every term must match the file name or extracted content, then
    // keep only those whose owner item the current user is allowed to see (query filters do the gating).
    private async Task SearchAttachmentsAsync(string[] terms)
    {
        var aq = _db.Attachments.AsQueryable();
        foreach (var term in terms)
            aq = aq.Where(a => a.FileName.ToLower().Contains(term) || (a.TextContent != null && a.TextContent.ToLower().Contains(term)));
        var matches = await aq.OrderBy(a => a.FileName).Take(40).ToListAsync();
        if (matches.Count == 0) return;

        var hits = new List<AttachmentHit>();
        foreach (var group in matches.GroupBy(a => a.OwnerType))
        {
            var ids = group.Select(a => a.OwnerId).Distinct().ToList();
            var titles = await _db.ResolveTitlesAsync(group.Key, ids);
            foreach (var a in group)
            {
                if (!titles.TryGetValue(a.OwnerId, out var title)) continue; // owner hidden/deleted
                var fn = a.FileName.ToLower();
                bool inText = !terms.All(term => fn.Contains(term)); // some term matched only the file contents
                hits.Add(new AttachmentHit(a.Id, a.FileName, a.OwnerType, title, $"/{a.OwnerType}s/Details/{a.OwnerId}", inText));
            }
        }
        Attachments = hits.OrderBy(h => h.FileName).ToList();
    }
}
