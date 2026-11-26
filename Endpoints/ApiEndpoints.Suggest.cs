using ITKnowledgeBase.Data;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

// Header search-box typeahead: keyword matches across all content types + contacts.
public static partial class ApiEndpoints
{
    private static void MapSuggest(WebApplication app, bool requireLogin)
    {
        // Search suggestions (typeahead). Signed-in users only (when login is on).
        var epSuggest = app.MapGet("/api/suggest", async (string? q, AppDbContext db, CancellationToken ct) =>
        {
            q = (q ?? string.Empty).Trim();
            if (q.Length < 1) return Results.Ok(Array.Empty<object>());
            var ql = q.ToLower();

            var projects = await db.Projects.Where(p => p.Name.ToLower().Contains(ql))
                .OrderBy(p => p.Name).Take(6)
                .Select(p => new { type = "Project", title = p.Name, id = p.Id }).ToListAsync(ct);
            var solutions = await db.Solutions.Where(s => s.Title.ToLower().Contains(ql) || s.Category.ToLower().Contains(ql))
                .OrderBy(s => s.Title).Take(6)
                .Select(s => new { type = "Solution", title = s.Title, id = s.Id }).ToListAsync(ct);
            var scripts = await db.Scripts.Where(s => s.Title.ToLower().Contains(ql) || s.Language.ToLower().Contains(ql))
                .OrderBy(s => s.Title).Take(6)
                .Select(s => new { type = "Script", title = s.Title, id = s.Id }).ToListAsync(ct);
            var reports = await db.TaskReports.Where(r => r.Title.ToLower().Contains(ql) || r.Category.ToLower().Contains(ql))
                .OrderBy(r => r.Title).Take(6)
                .Select(r => new { type = "TaskReport", title = r.Title, id = r.Id }).ToListAsync(ct);
            var requests = await db.Requests.Where(r => r.Title.ToLower().Contains(ql) || r.Category.ToLower().Contains(ql)
                    || (r.Handling != null && r.Handling.ToLower().Contains(ql)))
                .OrderBy(r => r.Title).Take(6)
                .Select(r => new { type = "Queue", title = r.Title, id = r.Id }).ToListAsync(ct);
            var contacts = await db.Contacts.Where(c => c.ServiceName.ToLower().Contains(ql) || c.Owners.ToLower().Contains(ql))
                .OrderBy(c => c.ServiceName).Take(6)
                .Select(c => new { type = "Owner", title = c.ServiceName }).ToListAsync(ct);

            var results = projects.Select(x => new { x.type, x.title, url = $"/Projects/Details/{x.id}" })
                .Concat(solutions.Select(x => new { x.type, x.title, url = $"/Solutions/Details/{x.id}" }))
                .Concat(scripts.Select(x => new { x.type, x.title, url = $"/Scripts/Details/{x.id}" }))
                .Concat(reports.Select(x => new { x.type, x.title, url = $"/TaskReports/Details/{x.id}" }))
                .Concat(requests.Select(x => new { x.type, x.title, url = $"/Requests/Details/{x.id}" }))
                .Concat(contacts.Select(x => new { x.type, x.title, url = $"/Contacts?q={Uri.EscapeDataString(x.title)}" }))
                .Take(10);
            return Results.Ok(results);
        });
        if (requireLogin) epSuggest.RequireAuthorization();
    }
}
