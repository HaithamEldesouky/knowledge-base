using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

public static partial class ApiV1Endpoints
{
    private static void MapV1Solutions(RouteGroupBuilder v1)
    {
        v1.MapGet("/solutions", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Solutions.OrderBy(s => s.Title)
                .Select(s => new { s.Id, s.Title, s.Category, s.Summary, s.Tags, s.ViewCount, s.UpdatedAt }).ToListAsync(ct)));
        v1.MapGet("/solutions/{id:int}", GetSolutionAsync);

        v1.MapPost("/solutions", async (SolutionInput input, AppDbContext db, HtmlSanitizerService san, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            if (Missing(("Title", input.Title), ("Category", input.Category), ("Summary", input.Summary), ("Details", input.ContentHtml)) is { } m) return m;
            if (await UnknownProjectAsync(db, input.ProjectId, ct) is { } up) return up;
            var e = new Solution
            {
                Title = input.Title.Trim(), Category = input.Category.Trim(), Summary = input.Summary,
                ContentHtml = san.Sanitize(input.ContentHtml), Tags = input.Tags, ProjectId = input.ProjectId,
                IsPublished = input.IsPublished ?? true, CreatedBy = APINAME, UpdatedBy = APINAME,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            db.Solutions.Add(e); await db.SaveChangesAsync(ct);
            Audited(http, e.Id, e.Title);
            return Results.Created($"/api/v1/solutions/{e.Id}", new { e.Id });
        });
        v1.MapPut("/solutions/{id:int}", PutSolutionAsync);
        v1.MapDelete("/solutions/{id:int}", async (int id, AppDbContext db, [FromServices] ContentService content, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            var e = await db.Solutions.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
            return await DeleteItemAsync("Solution", e, content, http);
        });
    }

    /// <summary>One solution, with ProjectId and IsPublished so a read-then-PUT loses nothing.</summary>
    public static async Task<IResult> GetSolutionAsync(int id, AppDbContext db, CancellationToken ct)
    {
        var s = await db.Solutions.FirstOrDefaultAsync(x => x.Id == id, ct);
        return s is null ? Results.NotFound() : Results.Ok(new { s.Id, s.Title, s.Category, s.Summary, s.ContentHtml, s.Tags, s.ProjectId, s.IsPublished, s.UpdatedAt });
    }

    /// <summary>PUT /api/v1/solutions/{id}: a partial update. A field left out (null) stays as it is;
    /// "" clears a text field and ProjectId 0 unlinks the project.</summary>
    public static async Task<IResult> PutSolutionAsync(int id, SolutionInput input, AppDbContext db, HtmlSanitizerService san, RevisionService rev, HttpContext http, CancellationToken ct)
    {
        if (Denied(http) is { } d) return d;
        var e = await db.Solutions.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return Results.NotFound();
        if (await UnknownProjectAsync(db, LinkedId(input.ProjectId), ct) is { } up) return up;
        rev.Capture("Solution", e.Id, e, APINAME);
        if (!string.IsNullOrWhiteSpace(input.Title)) e.Title = input.Title.Trim();
        if (!string.IsNullOrWhiteSpace(input.Category)) e.Category = input.Category.Trim();
        if (input.Summary != null) e.Summary = input.Summary;
        if (input.Tags != null) e.Tags = input.Tags;
        if (input.ProjectId != null) e.ProjectId = LinkedId(input.ProjectId);
        if (input.ContentHtml != null) e.ContentHtml = san.Sanitize(input.ContentHtml);
        if (input.IsPublished.HasValue) e.IsPublished = input.IsPublished.Value;
        if (Missing(("Summary", e.Summary), ("Details", e.ContentHtml)) is { } m) return m;
        e.UpdatedBy = APINAME; e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        Audited(http, e.Id, e.Title);
        return Results.Ok(new { e.Id });
    }

    /// <summary>A link id from a PUT body: 0 means "unlink", so it becomes null. PUT callers apply it only
    /// when the body carries the id, since a left-out id keeps the link.</summary>
    private static int? LinkedId(int? id) => id == 0 ? null : id;

    /// <summary>A 400 when <paramref name="projectId"/> names no project (drafts included), or null
    /// when it is empty or exists. Without it an unknown id fails the save on its foreign key as a 500.
    /// Solutions, scripts and task reports all call it before saving.</summary>
    public static async Task<IResult?> UnknownProjectAsync(AppDbContext db, int? projectId, CancellationToken ct)
        => projectId is not int pid || await db.Projects.IgnoreQueryFilters().AnyAsync(p => p.Id == pid, ct)
            ? null
            : Bad($"ProjectId {pid} does not exist.");
}
