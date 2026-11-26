using ITKnowledgeBase.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly ITKnowledgeBase.Services.IUserContext _user;
    public IndexModel(AppDbContext db, ITKnowledgeBase.Services.IUserContext user) { _db = db; _user = user; }

    public record Item(string Type, int Id, string Title, string? Meta, DateTime UpdatedAt, int ViewCount);

    public int ProjectCount { get; set; }
    public int SolutionCount { get; set; }
    public int ScriptCount { get; set; }
    public int TaskReportCount { get; set; }
    public int RequestCount { get; set; }
    public int ContactCount { get; set; }
    public int RoadmapCount { get; set; }
    public List<Item> Recent { get; set; } = new();
    public List<Item> MostViewed { get; set; } = new();
    public List<Item> Favorites { get; set; } = new();
    public List<string> Topics { get; set; } = new();

    /// <summary>Stale items for the Audit badge; null for users who can't reach the Audit page.</summary>
    public int? StaleCount { get; set; }

    public async Task OnGetAsync([Microsoft.AspNetCore.Mvc.FromServices] ITKnowledgeBase.Services.ReviewService reviews)
    {
        if (_user.CanWrite) StaleCount = await reviews.StaleCountAsync();
        ProjectCount = await _db.Projects.CountAsync();
        SolutionCount = await _db.Solutions.CountAsync();
        ScriptCount = await _db.Scripts.CountAsync();
        TaskReportCount = await _db.TaskReports.CountAsync();
        RequestCount = await _db.Requests.CountAsync();
        ContactCount = await _db.Contacts.CountAsync();
        // The shared template, not the copies tailored to individual newcomers.
        RoadmapCount = await _db.RoadmapItems.CountAsync(i => i.IsActive && i.NewcomerUsername == null);

        // Pull a handful from each table, then merge in memory.
        var projects = await _db.Projects
            .Select(p => new Item("Project", p.Id, p.Name, p.Summary, p.UpdatedAt, p.ViewCount)).ToListAsync();
        var solutions = await _db.Solutions
            .Select(s => new Item("Solution", s.Id, s.Title, s.Category, s.UpdatedAt, s.ViewCount)).ToListAsync();
        var scripts = await _db.Scripts
            .Select(s => new Item("Script", s.Id, s.Title, s.Language, s.UpdatedAt, s.ViewCount)).ToListAsync();
        var reports = await _db.TaskReports
            .Select(r => new Item("TaskReport", r.Id, r.Title, r.Category, r.UpdatedAt, r.ViewCount)).ToListAsync();
        var requests = await _db.Requests
            .Select(r => new Item("Request", r.Id, r.Title, r.Category, r.UpdatedAt, r.ViewCount)).ToListAsync();

        var all = projects.Concat(solutions).Concat(scripts).Concat(reports).Concat(requests).ToList();
        Recent = all.OrderByDescending(i => i.UpdatedAt).Take(6).ToList();
        MostViewed = all.Where(i => i.ViewCount > 0).OrderByDescending(i => i.ViewCount).Take(6).ToList();

        var favKeys = (await _db.Favorites.Where(f => f.Username == _user.Username).ToListAsync())
            .Select(f => (f.ItemType, f.ItemId)).ToHashSet();
        Favorites = all.Where(i => favKeys.Contains((i.Type, i.Id))).OrderBy(i => i.Title).ToList();

        // Top topics (categories) across Solutions and TaskReports, by item count.
        var solCats = await _db.Solutions.Select(s => s.Category).ToListAsync();
        var repCats = await _db.TaskReports.Select(r => r.Category).ToListAsync();
        Topics = solCats.Concat(repCats)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .GroupBy(c => c, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => g.Key).Take(12).ToList();
    }
}
