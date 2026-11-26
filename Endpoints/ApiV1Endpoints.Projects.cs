using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

public static partial class ApiV1Endpoints
{
    private static void MapV1Projects(RouteGroupBuilder v1)
    {
        v1.MapGet("/projects", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Projects.OrderBy(p => p.Name)
                .Select(p => new { p.Id, p.Name, p.Summary, p.Owner, p.OwnerUsername, p.Tags, p.VideoUrl, p.VideoDurationSeconds, p.ViewCount, p.UpdatedAt })
                .ToListAsync(ct)));
        v1.MapGet("/projects/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var p = await db.Projects.Include(x => x.Editors).FirstOrDefaultAsync(x => x.Id == id, ct);
            return p is null ? Results.NotFound() : Results.Ok(new
            {
                p.Id, p.Name, p.Summary, p.Owner, p.OwnerUsername,
                Editors = p.Editors.Select(e => e.Username).ToArray(),
                p.Tags, p.HowToUseHtml, p.BuildDocsHtml,
                p.VideoUrl, p.VideoCaptionsUrl, p.VideoDurationSeconds, p.VideoTranscript, p.UpdatedAt
            });
        });

        v1.MapPost("/projects", async (ProjectInput input, AppDbContext db, HtmlSanitizerService san, FeaturedVideoService video,
            HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            if (Missing(("Name", input.Name), ("Summary", input.Summary), ("How to use", input.HowToUseHtml)) is { } m) return m;
            if (await CheckOwnerAsync(db, NormalizeOwner(input.OwnerUsername), ct) is { } om) return om;
            var p = new Project
            {
                Name = input.Name.Trim(), Summary = input.Summary, Owner = input.Owner, Tags = input.Tags,
                OwnerUsername = NormalizeOwner(input.OwnerUsername),
                HowToUseHtml = san.Sanitize(input.HowToUseHtml), BuildDocsHtml = san.Sanitize(input.BuildDocsHtml),
                VideoUrl = input.VideoUrl, VideoCaptionsUrl = input.VideoCaptionsUrl, VideoDurationSeconds = input.VideoDurationSeconds,
                IsPublished = input.IsPublished ?? true, CreatedBy = APINAME, UpdatedBy = APINAME,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            try { video.Prepare(p); } catch (InvalidOperationException ex) { return Bad(ex.Message); }
            if (input.Editors is { } eds) p.Editors = await ResolveEditorsAsync(db, eds, p.OwnerUsername, ct);
            db.Projects.Add(p); await db.SaveChangesAsync(ct);
            Audited(http, p.Id, p.Name);
            return Results.Created($"/api/v1/projects/{p.Id}", new { p.Id });
        });
        v1.MapPut("/projects/{id:int}", PutProjectAsync);
        v1.MapDelete("/projects/{id:int}", async (int id, AppDbContext db, [FromServices] ContentService content, HttpContext http, CancellationToken ct) =>
        {
            if (Denied(http) is { } d) return d;
            var p = await db.Projects.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
            return await DeleteItemAsync("Project", p, content, http);
        });
    }

    /// <summary>PUT /api/v1/projects/{id}: a partial update. A field left out (null) stays as it is;
    /// "" clears a text field.</summary>
    public static async Task<IResult> PutProjectAsync(int id, ProjectInput input, AppDbContext db, HtmlSanitizerService san, RevisionService rev,
        FeaturedVideoService video, HttpContext http, CancellationToken ct)
    {
        if (Denied(http) is { } d) return d;
        var p = await db.Projects.IgnoreQueryFilters().Include(x => x.Editors).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Results.NotFound();
        rev.Capture("Project", p.Id, p, APINAME);
        if (!string.IsNullOrWhiteSpace(input.Name)) p.Name = input.Name.Trim();
        if (input.Summary != null) p.Summary = input.Summary;
        if (input.Owner != null) p.Owner = input.Owner;
        if (input.Tags != null) p.Tags = input.Tags;
        if (input.OwnerUsername != null) p.OwnerUsername = NormalizeOwner(input.OwnerUsername);
        if (input.Editors != null)
        {
            p.Editors.Clear();
            p.Editors.AddRange(await ResolveEditorsAsync(db, input.Editors, p.OwnerUsername, ct));
        }
        if (input.HowToUseHtml != null) p.HowToUseHtml = san.Sanitize(input.HowToUseHtml);
        if (input.BuildDocsHtml != null) p.BuildDocsHtml = san.Sanitize(input.BuildDocsHtml);
        if (input.IsPublished.HasValue) p.IsPublished = input.IsPublished.Value;
        // Video fields left out stay as they are; "" removes. A new video drops the old length.
        if (input.VideoUrl != null) { p.VideoUrl = input.VideoUrl; p.VideoDurationSeconds = input.VideoDurationSeconds; }
        else if (input.VideoDurationSeconds != null) p.VideoDurationSeconds = input.VideoDurationSeconds;
        if (input.VideoCaptionsUrl != null) p.VideoCaptionsUrl = input.VideoCaptionsUrl;
        try { video.Prepare(p); } catch (InvalidOperationException ex) { return Bad(ex.Message); }
        if (Missing(("Summary", p.Summary), ("How to use", p.HowToUseHtml)) is { } m) return m;
        if (await CheckOwnerAsync(db, p.OwnerUsername, ct) is { } om) return om;
        p.UpdatedBy = APINAME; p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        Audited(http, p.Id, p.Name);
        return Results.Ok(new { p.Id });
    }

    // Normalize a requested project-editor list the same way the UI does: lower-case, trimmed,
    // de-duplicated, never the owner, and only usernames that map to a real user (the API takes
    // raw input, so unknown names are dropped rather than stored as dangling ACL rows).
    private static async Task<List<ProjectEditor>> ResolveEditorsAsync(AppDbContext db, IEnumerable<string> usernames, string? owner, CancellationToken ct)
    {
        var wanted = usernames.Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim().ToLowerInvariant())
            .Where(u => u != owner)
            .Distinct().ToList();
        if (wanted.Count == 0) return new();
        var real = await db.Users.Where(u => wanted.Contains(u.Username)).Select(u => u.Username).ToListAsync(ct);
        return real.Select(u => new ProjectEditor { Username = u }).ToList();
    }

    /// <summary>A login id (lower-cased) or "N/A"; null when blank.</summary>
    private static string? NormalizeOwner(string? username)
        => OwnerRef.Clean(username) is { } o ? (OwnerRef.HasOwner(o) ? o.ToLowerInvariant() : OwnerRef.NA) : null;

    /// <summary>The 400 for an owner that is missing or names nobody: it is mandatory, and "N/A" is how to say there is none.
    /// A named owner must hold Write, as in the UI's owner picker.</summary>
    public static async Task<IResult?> CheckOwnerAsync(AppDbContext db, string? owner, CancellationToken ct)
    {
        if (!await OwnerRef.IsValidAsync(db, owner, ct))
            return Bad("OwnerUsername is required: an existing username, or \"N/A\" for none.");
        if (!OwnerRef.HasOwner(owner)) return null;
        var name = owner!.Trim().ToLower();
        return await db.Users.AnyAsync(u => u.Username.ToLower() == name && u.CanWrite, ct)
            ? null : Bad("OwnerUsername must be a user with Write access.");
    }
}
