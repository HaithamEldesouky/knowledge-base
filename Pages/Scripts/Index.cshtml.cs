using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Scripts;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly ApprovalService _approvals;
    public IndexModel(AppDbContext db, ApprovalService approvals) { _db = db; _approvals = approvals; }

    public IList<Script> Scripts { get; set; } = new List<Script>();
    public IList<string> Languages { get; set; } = new List<string>();
    public string? Q { get; set; }
    public string? Language { get; set; }
    public string? Tag { get; set; }
    /// <summary>Ids whose card shows the "Pending approval" badge.</summary>
    public HashSet<int> PendingIds { get; set; } = new();

    /// <summary>"common" (default: ranked by the linked solution's ticket count), "updated", "title", "views" or "language".</summary>
    public string Sort { get; set; } = "common";

    public async Task OnGetAsync(string? q, string? language, string? tag, string? sort)
    {
        Q = q;
        Language = language;
        Tag = tag;
        Sort = string.IsNullOrWhiteSpace(sort) ? "common" : sort;
        Languages = await _db.Scripts.Select(s => s.Language).Distinct().OrderBy(l => l).ToListAsync();

        var query = _db.Scripts.Include(s => s.Solution).AsQueryable();
        if (!string.IsNullOrWhiteSpace(language))
            query = query.Where(s => s.Language == language);
        if (!string.IsNullOrWhiteSpace(tag))
            query = query.Where(s => s.Tags != null && s.Tags.Contains(tag));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(s => s.Title.ToLower().Contains(term) || (s.Description != null && s.Description.ToLower().Contains(term)));
        }
        query = Sort switch
        {
            "title" => query.OrderBy(s => s.Title),
            "views" => query.OrderByDescending(s => s.ViewCount),
            "language" => query.OrderBy(s => s.Language).ThenBy(s => s.Title),
            "updated" => query.OrderByDescending(s => s.UpdatedAt),
            // A script ranks by the solution it is linked to; no solution, or an uncounted one, goes last.
            _ => query.OrderByDescending(s => s.Solution != null ? s.Solution.TicketCount ?? -1 : -1).ThenByDescending(s => s.UpdatedAt),
        };
        Scripts = await query.ToListAsync();
        PendingIds = await _approvals.PendingIdsAsync("Script", Scripts.Select(x => x.Id));
    }
}
