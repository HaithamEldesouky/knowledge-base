using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

public static partial class ApiV1Endpoints
{
    // ---- Scripts (code included — that's the point of the API) ----
    private static void MapV1Scripts(RouteGroupBuilder v1)
    {
        v1.MapGet("/scripts", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Scripts.OrderBy(s => s.Title)
                .Select(s => new { s.Id, s.Title, s.Description, s.Language, s.Tags, s.ViewCount, s.UpdatedAt }).ToListAsync(ct)));
        v1.MapGet("/scripts/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var s = await db.Scripts.FirstOrDefaultAsync(x => x.Id == id, ct);
            return s is null ? Results.NotFound() : Results.Ok(new { s.Id, s.Title, s.Description, s.Language, s.Code, s.Tags, s.UpdatedAt });
        });

        v1.MapPost("/scripts", async (ScriptInput input, AppDbContext db, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            if (Missing(("Title", input.Title), ("Description", input.Description), ("Language", input.Language), ("Code", input.Code)) is { } m) return m;
            if (await UnknownProjectAsync(db, input.ProjectId, ct) is { } up) return up;
            if (await UnknownSolutionAsync(db, input.SolutionId, ct) is { } us) return us;
            var e = new Script
            {
                Title = input.Title.Trim(), Description = input.Description, Language = input.Language.Trim(),
                Code = input.Code, Tags = input.Tags, SolutionId = input.SolutionId, ProjectId = input.ProjectId,
                IsPublished = input.IsPublished ?? true, CreatedBy = APINAME, UpdatedBy = APINAME,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            db.Scripts.Add(e); await db.SaveChangesAsync(ct);
            Audited(http, e.Id, e.Title);
            return Results.Created($"/api/v1/scripts/{e.Id}", new { e.Id });
        });
        v1.MapPut("/scripts/{id:int}", PutScriptAsync);
        v1.MapDelete("/scripts/{id:int}", async (int id, AppDbContext db, [FromServices] ContentService content, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            var e = await db.Scripts.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
            return await DeleteItemAsync("Script", e, content, http);
        });
    }

    /// <summary>PUT /api/v1/scripts/{id}: a partial update. A field left out (null) stays as it is;
    /// "" clears a text field and SolutionId/ProjectId 0 unlinks.</summary>
    public static async Task<IResult> PutScriptAsync(int id, ScriptInput input, AppDbContext db, RevisionService rev, HttpContext http, CancellationToken ct)
    {
        if (Denied(http) is { } d) return d;
        var e = await db.Scripts.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return Results.NotFound();
        if (await UnknownProjectAsync(db, LinkedId(input.ProjectId), ct) is { } up) return up;
        if (await UnknownSolutionAsync(db, LinkedId(input.SolutionId), ct) is { } us) return us;
        rev.Capture("Script", e.Id, e, APINAME);
        if (!string.IsNullOrWhiteSpace(input.Title)) e.Title = input.Title.Trim();
        if (!string.IsNullOrWhiteSpace(input.Language)) e.Language = input.Language.Trim();
        if (input.Code != null) e.Code = input.Code;
        if (input.Description != null) e.Description = input.Description;
        if (input.Tags != null) e.Tags = input.Tags;
        if (input.SolutionId != null) e.SolutionId = LinkedId(input.SolutionId);
        if (input.ProjectId != null) e.ProjectId = LinkedId(input.ProjectId);
        if (input.IsPublished.HasValue) e.IsPublished = input.IsPublished.Value;
        if (Missing(("Description", e.Description), ("Code", e.Code)) is { } m) return m;
        e.UpdatedBy = APINAME; e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        Audited(http, e.Id, e.Title);
        return Results.Ok(new { e.Id });
    }

    /// <summary>A 400 when <paramref name="solutionId"/> names no solution (drafts included), or null
    /// when it is empty or exists. Without it an unknown id fails the save on its foreign key as a 500.</summary>
    public static async Task<IResult?> UnknownSolutionAsync(AppDbContext db, int? solutionId, CancellationToken ct)
        => solutionId is not int sid || await db.Solutions.IgnoreQueryFilters().AnyAsync(s => s.Id == sid, ct)
            ? null
            : Bad($"SolutionId {sid} does not exist.");
}
