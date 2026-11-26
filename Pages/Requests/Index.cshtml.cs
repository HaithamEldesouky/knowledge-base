using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Requests;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly ApprovalService _approvals;
    public IndexModel(AppDbContext db, ApprovalService approvals) { _db = db; _approvals = approvals; }

    public IList<Request> Requests { get; set; } = new List<Request>();
    public IList<string> Categories { get; set; } = new List<string>();
    public string? Q { get; set; }
    public string? Category { get; set; }
    public string? Tag { get; set; }
    /// <summary>Ids whose card shows the "Pending approval" badge.</summary>
    public HashSet<int> PendingIds { get; set; } = new();

    public string Sort { get; set; } = "title";

    public async Task OnGetAsync(string? q, string? category, string? tag, string? sort)
    {
        Q = q;
        Category = category;
        Tag = tag;
        Sort = string.IsNullOrWhiteSpace(sort) ? "title" : sort;
        Categories = await _db.Requests.Select(r => r.Category).Distinct().OrderBy(c => c).ToListAsync();

        var query = _db.Requests.AsQueryable();
        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(r => r.Category == category);
        if (!string.IsNullOrWhiteSpace(tag))
            query = query.Where(r => r.Tags != null && r.Tags.Contains(tag));
        if (!string.IsNullOrWhiteSpace(q))
        {
            // Handling is searched too: "who do I send this to" is the question this page answers.
            var term = q.Trim().ToLower();
            query = query.Where(r => r.Title.ToLower().Contains(term)
                || (r.Summary != null && r.Summary.ToLower().Contains(term))
                || (r.Handling != null && r.Handling.ToLower().Contains(term))
                || (r.TemplateName != null && r.TemplateName.ToLower().Contains(term)));
        }
        // Pinned entries always come first; the chosen sort orders each group.
        var pinnedFirst = query.OrderByDescending(r => r.IsPinned);
        query = Sort switch
        {
            "updated" => pinnedFirst.ThenByDescending(r => r.UpdatedAt),
            "views" => pinnedFirst.ThenByDescending(r => r.ViewCount),
            "category" => pinnedFirst.ThenBy(r => r.Category).ThenBy(r => r.Title),
            _ => pinnedFirst.ThenBy(r => r.Title),
        };
        Requests = await query.ToListAsync();
        PendingIds = await _approvals.PendingIdsAsync("Request", Requests.Select(x => x.Id));
    }
}
