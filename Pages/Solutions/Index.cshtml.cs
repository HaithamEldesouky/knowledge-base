using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Solutions;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly ApprovalService _approvals;
    public IndexModel(AppDbContext db, ApprovalService approvals) { _db = db; _approvals = approvals; }

    public IList<Solution> Solutions { get; set; } = new List<Solution>();
    public IList<string> Categories { get; set; } = new List<string>();
    public string? Q { get; set; }
    public string? Category { get; set; }
    public string? Tag { get; set; }
    /// <summary>Ids whose card shows the "Pending approval" badge.</summary>
    public HashSet<int> PendingIds { get; set; } = new();

    /// <summary>"common" (default: most tickets resolved first), "updated", "title", "views" or "category".</summary>
    public string Sort { get; set; } = "common";

    public async Task OnGetAsync(string? q, string? category, string? tag, string? sort)
    {
        Q = q;
        Category = category;
        Tag = tag;
        Sort = string.IsNullOrWhiteSpace(sort) ? "common" : sort;
        Categories = await _db.Solutions.Select(s => s.Category)
            .Distinct().OrderBy(c => c).ToListAsync();

        var query = _db.Solutions.AsQueryable();
        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(s => s.Category == category);
        if (!string.IsNullOrWhiteSpace(tag))
            query = query.Where(s => s.Tags != null && s.Tags.Contains(tag));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(s => s.Title.ToLower().Contains(term) || (s.Summary != null && s.Summary.ToLower().Contains(term)));
        }
        query = Sort switch
        {
            "title" => query.OrderBy(s => s.Title),
            "views" => query.OrderByDescending(s => s.ViewCount),
            "category" => query.OrderBy(s => s.Category).ThenBy(s => s.Title),
            "updated" => query.OrderByDescending(s => s.UpdatedAt),
            // Uncounted solutions (null) go after every counted one, newest first.
            _ => query.OrderByDescending(s => s.TicketCount ?? -1).ThenByDescending(s => s.UpdatedAt),
        };
        Solutions = await query.ToListAsync();
        PendingIds = await _approvals.PendingIdsAsync("Solution", Solutions.Select(x => x.Id));
    }
}
