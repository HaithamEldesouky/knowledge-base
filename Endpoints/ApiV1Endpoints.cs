using System.Security.Cryptography;
using System.Text;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

/// <summary>
/// JSON API under /api/v1, guarded by an admin-generated API key sent in the <c>X-Api-Key</c>
/// header. Reads hide drafts (API callers aren't editors); writes are allowed only in read &amp;
/// write mode. Enable it and generate keys on Account &amp; settings.
/// </summary>
public static partial class ApiV1Endpoints
{
    public static void MapKbApiV1(this WebApplication app)
    {
        var v1 = app.MapGroup("/api/v1").AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var db = http.RequestServices.GetRequiredService<AppDbContext>();
            var settings = await db.Settings.FindAsync(1);
            if (settings is null || !settings.ApiEnabled)
                return Results.Json(new { error = "The API is disabled." }, statusCode: StatusCodes.Status401Unauthorized);
            var provided = http.Request.Headers["X-Api-Key"].ToString();
            if (string.IsNullOrEmpty(provided))
                return Results.Json(new { error = "Missing API key. Send it in the X-Api-Key header." }, statusCode: StatusCodes.Status401Unauthorized);

            // Match the header against any non-revoked key.
            var keys = await db.ApiKeys.Where(k => !k.Revoked).ToListAsync();
            var matched = FindKey(keys, provided);
            if (matched is null)
                return Results.Json(new { error = "Invalid API key." }, statusCode: StatusCodes.Status401Unauthorized);

            matched.LastUsedAt = DateTime.UtcNow;
            try { await db.SaveChangesAsync(); } catch { /* usage stamp is best-effort */ }

            http.Items["ApiWrite"] = settings.ApiWriteEnabled; // read by write endpoints
            http.Items[ActorKey] = $"API: {matched.Name}";    // who a write is attributed to

            // Same length limits as the forms (the models' [StringLength]); only checked when writes are allowed.
            if (settings.ApiWriteEnabled)
                foreach (var arg in ctx.Arguments)
                    if (TooLong(arg) is { } tooLong) return tooLong;

            var result = await next(ctx);

            // Audit successful writes to the Activity log, attributed to the key.
            var method = http.Request.Method;
            if ((method == "POST" || method == "PUT" || method == "DELETE")
                && result is IStatusCodeHttpResult sc && sc.StatusCode is >= 200 and < 300)
            {
                var segs = http.Request.Path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
                var resource = segs.Length >= 3 ? segs[2] : "";
                // Route segments are the plural, lower-case type ("projects" -> "Project").
                var type = resource == "system-owners" ? "Contact"
                    : ContentTypes.All.FirstOrDefault(t => resource == t.ToLowerInvariant() + "s") ?? resource;
                var action = method == "POST" ? "Created" : method == "PUT" ? "Updated" : "Deleted";
                int entityId = http.Request.RouteValues.TryGetValue("id", out var rv) && int.TryParse(rv?.ToString(), out var pid) ? pid : 0;
                // The write endpoint names the item it wrote (Audited); a create has no route id to fall back on.
                var item = http.Items.TryGetValue(nameof(AuditedItem), out var a) ? a as AuditedItem : null;
                var activity = http.RequestServices.GetRequiredService<ActivityService>();
                await activity.LogAsync(action, type, item?.Id ?? entityId, item?.Title ?? "(via API)", Actor(http));
            }
            return result;
        }).DisableAntiforgery().RequireRateLimiting("api-v1");

        MapV1Projects(v1);
        MapV1Solutions(v1);
        MapV1Scripts(v1);
        MapV1TaskReports(v1);
        MapV1Requests(v1);
        MapV1SystemOwners(v1);
        MapV1Search(v1);
    }

    private const string APINAME = "API";

    /// <summary><c>HttpContext.Items</c> key under which the group filter records the matched key's
    /// label, so everything one call writes is attributed the same way.</summary>
    private const string ActorKey = "ApiActor";

    /// <summary>Who this call is, for an activity row or a review stamp: "API: &lt;key name&gt;", or
    /// plain "API" when the filter did not run (no request went through it).</summary>
    private static string Actor(HttpContext http)
        => http.Items.TryGetValue(ActorKey, out var v) && v is string s && s.Length > 0 ? s : APINAME;

    // 403 if the API is in read-only mode; null when writes are allowed.
    private static IResult? Denied(HttpContext http)
        => (http.Items.TryGetValue("ApiWrite", out var v) && v is true)
            ? null
            : Results.Json(new { error = "API is in read-only mode. Switch it to read & write in Account & settings." }, statusCode: StatusCodes.Status403Forbidden);

    private static IResult Bad(string msg) => Results.BadRequest(new { error = msg });

    /// <summary>The item a write endpoint created, updated or deleted, read by the audit in the group filter.</summary>
    private sealed record AuditedItem(int Id, string Title);

    /// <summary>Record the item this write touched, so its Activity log row names it rather than id 0 and "(via API)".</summary>
    private static void Audited(HttpContext http, int id, string title) => http.Items[nameof(AuditedItem)] = new AuditedItem(id, title);

    /// <summary>The tail of DELETE /api/v1/{type}/{id} for a content item the endpoint loaded
    /// (drafts included): its links, attachments (and their files), notes, favourites and list
    /// entries go with it, as on the Edit page, and whatever is still queued against it is closed,
    /// as the UI delete closes it. No approval: v1 writes are exempt.</summary>
    public static async Task<IResult> DeleteItemAsync(string type, IContentItem? item, ContentService content, HttpContext http)
    {
        if (item is null) return Results.NotFound();
        var (id, title) = (item.Id, item.Title);
        await content.RemoveWithDependentsAsync(type, item);
        // Nothing queued against the item can be applied once it is gone, so the queue is cleared
        // for it, exactly as ContentService.DeleteAsync does for a delete from the UI. The service
        // is resolved off the request rather than passed in, so the five per-type delete handlers
        // keep their signature. There is no signed-in user on an API call, so the key's label is
        // passed as the actor — the same name the audit uses — rather than letting each closed
        // change be stamped "Unknown".
        await http.RequestServices.GetRequiredService<ApprovalService>().CloseForDeletedItemAsync(type, id, Actor(http), title);
        Audited(http, id, title);
        return Results.NoContent();
    }

    /// <summary>The same mandatory-field rule the forms apply (<see cref="MandatoryAttribute"/>): a 400 naming
    /// every field that is missing or empty, or null when all are filled in.</summary>
    private static IResult? Missing(params (string Label, string? Value)[] fields)
    {
        var missing = fields.Where(f => !MandatoryAttribute.HasContent(f.Value)).Select(f => f.Label).ToList();
        return missing.Count == 0 ? null : Bad($"{string.Join(", ", missing)} {(missing.Count == 1 ? "is" : "are")} required.");
    }

    /// <summary>The same length limits the forms apply (each model's <c>[StringLength]</c>): a 400 naming every
    /// field of a write body that is too long, or null when all fit (or <paramref name="body"/> is not a write body).</summary>
    public static IResult? TooLong(object? body)
    {
        (string Label, string? Value, int Max)[] fields = body switch
        {
            ProjectInput p => [("Name", p.Name, 150), ("Summary", p.Summary, 400), ("Owner", p.Owner, 120), ("Tags", p.Tags, 300), ("OwnerUsername", p.OwnerUsername, 80)],
            SolutionInput s => [("Title", s.Title, 200), ("Category", s.Category, 80), ("Summary", s.Summary, 400), ("Tags", s.Tags, 300)],
            ScriptInput s => [("Title", s.Title, 200), ("Description", s.Description, 500), ("Language", s.Language, 40), ("Tags", s.Tags, 300)],
            TaskReportInput t => [("Title", t.Title, 200), ("Category", t.Category, 80), ("Summary", t.Summary, 400), ("Tags", t.Tags, 300), ("OwnerUsername", t.OwnerUsername, 80)],
            RequestInput r => [("Title", r.Title, 200), ("Category", r.Category, 80), ("Handling", r.Handling, 300), ("TemplateName", r.TemplateName, 200), ("Summary", r.Summary, 400), ("Tags", r.Tags, 300)],
            ContactInput c => [("ServiceName", c.ServiceName, 200), ("Url", c.Url, 200), ("Owners", c.Owners, 300), ("Category", c.Category, 80), ("Notes", c.Notes, 500)],
            _ => [],
        };
        var over = fields.Where(f => f.Value is { } v && v.Length > f.Max).Select(f => $"{f.Label} (max {f.Max})").ToList();
        return over.Count == 0 ? null : Bad($"{string.Join(", ", over)} {(over.Count == 1 ? "is" : "are")} too long.");
    }

    /// <summary>The key whose stored hash matches the provided header value, or null. Keys are
    /// stored hashed (<see cref="ApiKey.Hash"/>), so the header is hashed and the hashes compared.</summary>
    public static ApiKey? FindKey(IEnumerable<ApiKey> keys, string provided)
    {
        var hash = ApiKey.Hash(provided);
        return keys.FirstOrDefault(k => k.KeyHash is not null && KeysMatch(hash, k.KeyHash));
    }

    private static bool KeysMatch(string provided, string actual)
    {
        var a = Encoding.UTF8.GetBytes(provided);
        var b = Encoding.UTF8.GetBytes(actual);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}

// ---- Write input DTOs (JSON bodies) ----
// Owner/Editors mirror the UI model: OwnerUsername is a user login id; Editors is that project's
// allow-list of user login ids. Both are optional — omit them to leave a project's access unchanged.
public record ProjectInput(string Name, string? Summary, string? Owner, string? HowToUseHtml, string? BuildDocsHtml, string? Tags, bool? IsPublished, string? OwnerUsername = null, List<string>? Editors = null,
    string? VideoUrl = null, string? VideoCaptionsUrl = null, int? VideoDurationSeconds = null);
public record SolutionInput(string Title, string Category, string? Summary, string? ContentHtml, string? Tags, int? ProjectId, bool? IsPublished);
public record ScriptInput(string Title, string? Description, string Language, string Code, string? Tags, int? SolutionId, int? ProjectId, bool? IsPublished);
public record TaskReportInput(string Title, string Category, string? Summary, string? ContentHtml, string? Tags, int? ProjectId, bool? IsPublished, string? OwnerUsername = null);
public record RequestInput(string Title, string Category, string? Handling, string? TemplateName, string? Summary, string? ContentHtml, string? Tags, bool? IsPublished, bool? IsPinned = null);
public record ContactInput(string ServiceName, string? Url, string Owners, string? Category, string? Notes);
