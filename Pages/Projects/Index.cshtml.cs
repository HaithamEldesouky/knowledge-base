using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Projects;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly ApprovalService _approvals;
    public IndexModel(AppDbContext db, ApprovalService approvals) { _db = db; _approvals = approvals; }

    public IList<Project> Projects { get; set; } = new List<Project>();
    public string? Q { get; set; }
    public string? Tag { get; set; }
    public string? Owner { get; set; }
    /// <summary>The owners that have at least one project: the value to filter on (login id or N/A) and the name to show.</summary>
    public IList<(string Value, string Label)> Owners { get; set; } = new List<(string, string)>();
    /// <summary>Ids whose card shows the "Pending approval" badge.</summary>
    public HashSet<int> PendingIds { get; set; } = new();

    public string Sort { get; set; } = "name";

    public async Task OnGetAsync(string? q, string? tag, string? sort, string? owner)
    {
        Q = q;
        Owner = owner;
        Tag = tag;
        Sort = string.IsNullOrWhiteSpace(sort) ? "name" : sort;
        Owners = await OwnerRef.OptionsAsync(_db, _db.Projects);
        var query = OwnerRef.WhereOwner(_db.Projects.AsQueryable(), owner);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(term) || (p.Summary != null && p.Summary.ToLower().Contains(term)));
        }
        if (!string.IsNullOrWhiteSpace(tag))
            query = query.Where(p => p.Tags != null && p.Tags.Contains(tag));
        query = Sort switch
        {
            "updated" => query.OrderByDescending(p => p.UpdatedAt),
            "views" => query.OrderByDescending(p => p.ViewCount),
            _ => query.OrderBy(p => p.Name),
        };
        Projects = await query.ToListAsync();
        PendingIds = await _approvals.PendingIdsAsync("Project", Projects.Select(x => x.Id));
    }
}
