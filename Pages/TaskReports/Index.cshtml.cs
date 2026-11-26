using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.TaskReports;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly ApprovalService _approvals;
    public IndexModel(AppDbContext db, ApprovalService approvals) { _db = db; _approvals = approvals; }

    public IList<TaskReport> TaskReports { get; set; } = new List<TaskReport>();
    public IList<string> Categories { get; set; } = new List<string>();
    public string? Q { get; set; }
    public string? Category { get; set; }
    public string? Tag { get; set; }
    public string? Owner { get; set; }
    /// <summary>The owners that have at least one task or report: the value to filter on (login id or N/A) and the name to show.</summary>
    public IList<(string Value, string Label)> Owners { get; set; } = new List<(string, string)>();
    /// <summary>Ids whose card shows the "Pending approval" badge.</summary>
    public HashSet<int> PendingIds { get; set; } = new();

    public string Sort { get; set; } = "updated";

    public async Task OnGetAsync(string? q, string? category, string? tag, string? sort, string? owner)
    {
        Q = q;
        Owner = owner;
        Category = category;
        Tag = tag;
        Sort = string.IsNullOrWhiteSpace(sort) ? "updated" : sort;
        Categories = await _db.TaskReports.Select(r => r.Category).Distinct().OrderBy(c => c).ToListAsync();

        Owners = await OwnerRef.OptionsAsync(_db, _db.TaskReports);

        var query = OwnerRef.WhereOwner(_db.TaskReports.AsQueryable(), owner);
        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(r => r.Category == category);
        if (!string.IsNullOrWhiteSpace(tag))
            query = query.Where(r => r.Tags != null && r.Tags.Contains(tag));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(r => r.Title.ToLower().Contains(term) || (r.Summary != null && r.Summary.ToLower().Contains(term)));
        }
        query = Sort switch
        {
            "title" => query.OrderBy(r => r.Title),
            "views" => query.OrderByDescending(r => r.ViewCount),
            "category" => query.OrderBy(r => r.Category).ThenBy(r => r.Title),
            _ => query.OrderByDescending(r => r.UpdatedAt),
        };
        TaskReports = await query.ToListAsync();
        PendingIds = await _approvals.PendingIdsAsync("TaskReport", TaskReports.Select(x => x.Id));
    }
}
