using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages;

/// <summary>
/// Browse-by-topic: shows every category across Solutions, TaskReports and FAQ, and
/// (when one is selected) all the items in that category, grouped by type.
/// A topic-based entry point that ties the content types together.
/// </summary>
public class BrowseModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    public BrowseModel(AppDbContext db, IUserContext user) { _db = db; _user = user; }

    public record CategoryCount(string Name, int Count);

    public string? Category { get; set; }
    public List<CategoryCount> Categories { get; set; } = new();
    public List<Solution> Solutions { get; set; } = new();
    public List<TaskReport> TaskReports { get; set; } = new();
    public int Total => Solutions.Count + TaskReports.Count;

    public async Task OnGetAsync(string? category)
    {
        Category = category?.Trim();
        bool pub = !_user.CanWrite;

        var solCats = await _db.Solutions.Where(s => !pub || s.IsPublished).Select(s => s.Category).ToListAsync();
        var repCats = await _db.TaskReports.Where(r => !pub || r.IsPublished).Select(r => r.Category).ToListAsync();

        Categories = solCats.Concat(repCats)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .GroupBy(c => c, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CategoryCount(g.Key, g.Count()))
            .OrderBy(c => c.Name)
            .ToList();

        if (string.IsNullOrWhiteSpace(Category)) return;

        Solutions = await _db.Solutions
            .Where(s => (!pub || s.IsPublished) && s.Category == Category)
            .OrderBy(s => s.Title).ToListAsync();
        TaskReports = await _db.TaskReports
            .Where(r => (!pub || r.IsPublished) && r.Category == Category)
            .OrderBy(r => r.Title).ToListAsync();
    }
}
