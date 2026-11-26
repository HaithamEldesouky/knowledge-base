using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

public static partial class ApiV1Endpoints
{
    /// <summary>The Queue: one entry per kind of ticket, and how it is handled.
    /// The route segment is the plural lower-case type name, which is what the
    /// write audit label is derived from.</summary>
    private static void MapV1Requests(RouteGroupBuilder v1)
    {
        v1.MapGet("/requests", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Requests.OrderBy(r => r.Title)
                .Select(r => new { r.Id, r.Title, r.Category, r.Handling, r.TemplateName, r.Summary, r.Tags, r.IsPinned, r.ViewCount, r.UpdatedAt }).ToListAsync(ct)));
        v1.MapGet("/requests/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var r = await db.Requests.FirstOrDefaultAsync(x => x.Id == id, ct);
            return r is null ? Results.NotFound() : Results.Ok(new { r.Id, r.Title, r.Category, r.Handling, r.TemplateName, r.Summary, r.ContentHtml, r.Tags, r.IsPinned, r.UpdatedAt });
        });

        v1.MapPost("/requests", async (RequestInput input, AppDbContext db, HtmlSanitizerService san, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            if (string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.Category)) return Bad("Title and Category are required.");
            var e = new Request
            {
                Title = input.Title.Trim(), Category = input.Category.Trim(),
                Handling = input.Handling, TemplateName = input.TemplateName, Summary = input.Summary,
                ContentHtml = san.Sanitize(input.ContentHtml), Tags = input.Tags,
                IsPublished = input.IsPublished ?? true, IsPinned = input.IsPinned ?? false, CreatedBy = APINAME, UpdatedBy = APINAME,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            db.Requests.Add(e); await db.SaveChangesAsync(ct);
            Audited(http, e.Id, e.Title);
            return Results.Created($"/api/v1/requests/{e.Id}", new { e.Id });
        });
        v1.MapPut("/requests/{id:int}", PutRequestAsync);
        v1.MapDelete("/requests/{id:int}", async (int id, AppDbContext db, [FromServices] ContentService content, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            var e = await db.Requests.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
            return await DeleteItemAsync("Request", e, content, http);
        });
    }

    /// <summary>PUT /api/v1/requests/{id}: a partial update. A field left out (null) stays as it is;
    /// "" clears a text field.</summary>
    public static async Task<IResult> PutRequestAsync(int id, RequestInput input, AppDbContext db, HtmlSanitizerService san, RevisionService rev, HttpContext http, CancellationToken ct)
    {
        if (Denied(http) is { } d) return d;
        var e = await db.Requests.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return Results.NotFound();
        rev.Capture("Request", e.Id, e, APINAME);
        if (!string.IsNullOrWhiteSpace(input.Title)) e.Title = input.Title.Trim();
        if (!string.IsNullOrWhiteSpace(input.Category)) e.Category = input.Category.Trim();
        if (input.Handling != null) e.Handling = input.Handling;
        if (input.TemplateName != null) e.TemplateName = input.TemplateName;
        if (input.Summary != null) e.Summary = input.Summary;
        if (input.Tags != null) e.Tags = input.Tags;
        if (input.ContentHtml != null) e.ContentHtml = san.Sanitize(input.ContentHtml);
        if (input.IsPublished.HasValue) e.IsPublished = input.IsPublished.Value;
        if (input.IsPinned.HasValue) e.IsPinned = input.IsPinned.Value;
        e.UpdatedBy = APINAME; e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        Audited(http, e.Id, e.Title);
        return Results.Ok(new { e.Id });
    }
}
