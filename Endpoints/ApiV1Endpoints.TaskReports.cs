using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

public static partial class ApiV1Endpoints
{
    private static void MapV1TaskReports(RouteGroupBuilder v1)
    {
        v1.MapGet("/taskreports", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.TaskReports.OrderBy(r => r.Title)
                .Select(r => new { r.Id, r.Title, r.Category, r.OwnerUsername, r.Summary, r.Tags, r.ViewCount, r.UpdatedAt }).ToListAsync(ct)));
        v1.MapGet("/taskreports/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var r = await db.TaskReports.FirstOrDefaultAsync(x => x.Id == id, ct);
            return r is null ? Results.NotFound() : Results.Ok(new { r.Id, r.Title, r.Category, r.OwnerUsername, r.Summary, r.ContentHtml, r.Tags, r.UpdatedAt });
        });

        v1.MapPost("/taskreports", async (TaskReportInput input, AppDbContext db, HtmlSanitizerService san, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            if (Missing(("Title", input.Title), ("Category", input.Category), ("Summary", input.Summary), ("Details", input.ContentHtml)) is { } m) return m;
            if (await CheckOwnerAsync(db, NormalizeOwner(input.OwnerUsername), ct) is { } om) return om;
            if (await UnknownProjectAsync(db, input.ProjectId, ct) is { } up) return up;
            var e = new TaskReport
            {
                Title = input.Title.Trim(), Category = input.Category.Trim(), OwnerUsername = NormalizeOwner(input.OwnerUsername), Summary = input.Summary,
                ContentHtml = san.Sanitize(input.ContentHtml), Tags = input.Tags, ProjectId = input.ProjectId,
                IsPublished = input.IsPublished ?? true, CreatedBy = APINAME, UpdatedBy = APINAME,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            db.TaskReports.Add(e); await db.SaveChangesAsync(ct);
            Audited(http, e.Id, e.Title);
            return Results.Created($"/api/v1/taskreports/{e.Id}", new { e.Id });
        });
        v1.MapPut("/taskreports/{id:int}", PutTaskReportAsync);
        v1.MapDelete("/taskreports/{id:int}", async (int id, AppDbContext db, [FromServices] ContentService content, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            var e = await db.TaskReports.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
            return await DeleteItemAsync("TaskReport", e, content, http);
        });
    }

    /// <summary>PUT /api/v1/taskreports/{id}: a partial update. A field left out (null) stays as it is;
    /// "" clears a text field and ProjectId 0 unlinks the project.</summary>
    public static async Task<IResult> PutTaskReportAsync(int id, TaskReportInput input, AppDbContext db, HtmlSanitizerService san, RevisionService rev, HttpContext http, CancellationToken ct)
    {
        if (Denied(http) is { } d) return d;
        var e = await db.TaskReports.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return Results.NotFound();
        if (await UnknownProjectAsync(db, LinkedId(input.ProjectId), ct) is { } up) return up;
        rev.Capture("TaskReport", e.Id, e, APINAME);
        if (!string.IsNullOrWhiteSpace(input.Title)) e.Title = input.Title.Trim();
        if (!string.IsNullOrWhiteSpace(input.Category)) e.Category = input.Category.Trim();
        if (input.OwnerUsername != null) e.OwnerUsername = NormalizeOwner(input.OwnerUsername);
        if (input.Summary != null) e.Summary = input.Summary;
        if (input.Tags != null) e.Tags = input.Tags;
        if (input.ProjectId != null) e.ProjectId = LinkedId(input.ProjectId);
        if (input.ContentHtml != null) e.ContentHtml = san.Sanitize(input.ContentHtml);
        if (input.IsPublished.HasValue) e.IsPublished = input.IsPublished.Value;
        if (Missing(("Summary", e.Summary), ("Details", e.ContentHtml)) is { } m) return m;
        if (await CheckOwnerAsync(db, e.OwnerUsername, ct) is { } om) return om;
        e.UpdatedBy = APINAME; e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        Audited(http, e.Id, e.Title);
        return Results.Ok(new { e.Id });
    }
}
