using ITKnowledgeBase.Data;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

public static partial class ApiV1Endpoints
{
    // ---- Cross-type search ----
    private static void MapV1Search(RouteGroupBuilder v1)
    {
        v1.MapGet("/search", async (string? q, AppDbContext db, CancellationToken ct) =>
        {
            var t = (q ?? "").Trim().ToLower();
            if (t.Length < 1) return Results.Ok(Array.Empty<object>());
            var projects = await db.Projects.Where(p => p.Name.ToLower().Contains(t)
                    || (p.VideoTranscript != null && p.VideoTranscript.ToLower().Contains(t)))
                .Select(p => new { type = "Project", p.Id, title = p.Name }).ToListAsync(ct);
            var solutions = await db.Solutions.Where(s => s.Title.ToLower().Contains(t) || s.Category.ToLower().Contains(t))
                .Select(s => new { type = "Solution", s.Id, title = s.Title }).ToListAsync(ct);
            var scripts = await db.Scripts.Where(s => s.Title.ToLower().Contains(t) || s.Language.ToLower().Contains(t))
                .Select(s => new { type = "Script", s.Id, title = s.Title }).ToListAsync(ct);
            var reports = await db.TaskReports.Where(r => r.Title.ToLower().Contains(t) || r.Category.ToLower().Contains(t))
                .Select(r => new { type = "TaskReport", r.Id, title = r.Title }).ToListAsync(ct);
            var requests = await db.Requests.Where(r => r.Title.ToLower().Contains(t) || r.Category.ToLower().Contains(t)
                    || (r.Handling != null && r.Handling.ToLower().Contains(t)))
                .Select(r => new { type = "Request", r.Id, title = r.Title }).ToListAsync(ct);
            return Results.Ok(projects.Concat(solutions).Concat(scripts).Concat(reports).Concat(requests));
        });
    }
}
