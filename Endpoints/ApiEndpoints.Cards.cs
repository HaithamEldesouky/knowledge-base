using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

// Inline card editing from a grid: the photo, the title and the one-line description, without
// opening the item. Both endpoints save through ContentService, so an admin's edit lands
// immediately and anyone else's becomes a pending change — same as editing the full item.
public static partial class ApiEndpoints
{
    private static void MapCards(WebApplication app, bool requireLogin)
    {
        // Update a card thumbnail from the grid (all content types). Editors only.
        app.MapPost("/api/thumbnail", async (HttpRequest req, AppDbContext db, FileStorageService storage,
            IUserContext user, ContentService content, CancellationToken ct) =>
        {
            if (!user.CanWrite) return Results.StatusCode(403);
            var form = await req.ReadFormAsync(ct);
            var file = form.Files["file"];
            var ownerType = form["ownerType"].ToString();
            if (file is null) return Results.BadRequest(new { error = "No file provided." });
            if (!int.TryParse(form["ownerId"], out var id)) return Results.BadRequest(new { error = "Invalid id." });
            if (!ContentTypes.All.Contains(ownerType)) return Results.BadRequest(new { error = "Invalid owner type." });

            var item = await db.FindEditableAsync(ownerType, id, ct: ct);
            if (item is null) return Results.NotFound();
            if (!ProjectAccess.MayEdit(item, user)) return Results.StatusCode(403);

            try
            {
                var (url, _) = await storage.SaveAsync(file, ct); // image whitelist
                var outcome = await content.UpdateAsync(ownerType, item, (IContentItem x) => x.ThumbnailUrl = url, null);
                return outcome == SaveOutcome.PendingApproval
                    ? Results.Ok(new { pending = true, url, message = ApprovalService.SubmittedMessage })
                    : Results.Ok(new { url });
            }
            catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
        }).DisableAntiforgery();

        // Inline title / description edit from the card. Editors only.
        app.MapPost("/api/card", async (HttpRequest req, AppDbContext db, IUserContext user,
            ContentService content, CancellationToken ct) =>
        {
            if (!user.CanWrite) return Results.StatusCode(403);
            var form = await req.ReadFormAsync(ct);
            var ownerType = form["ownerType"].ToString();
            if (!ContentTypes.All.Contains(ownerType)) return Results.BadRequest(new { error = "Invalid owner type." });
            if (!int.TryParse(form["ownerId"], out var id)) return Results.BadRequest(new { error = "Invalid id." });

            // A field the form didn't send stays as it was; one sent empty is cleared.
            var title = form.ContainsKey("title") ? HtmlSanitizerService.PlainText(form["title"].ToString()) ?? "" : null;
            var description = form.ContainsKey("description") ? HtmlSanitizerService.PlainText(form["description"].ToString()) ?? "" : null;
            if (title is not null && title.Length == 0) return Results.BadRequest(new { error = "A title is required." });
            if (title is null && description is null) return Results.BadRequest(new { error = "Nothing to change." });
            if (title is { Length: > 200 }) title = title[..200];
            if (description is { Length: > 400 }) description = description[..400];

            var item = await db.FindEditableAsync(ownerType, id, ct: ct);
            if (item is null) return Results.NotFound();
            if (!ProjectAccess.MayEdit(item, user)) return Results.StatusCode(403);

            var outcome = await content.UpdateAsync(ownerType, item,
                (IContentItem x) => ContentTypes.SetCardFields(x, title, description), null);

            // Echo what the card should now show: the live values, or the submitted ones with a
            // note that they aren't live yet.
            var live = ContentTypes.CardFields(item);
            return Results.Ok(new
            {
                pending = outcome == SaveOutcome.PendingApproval,
                title = title ?? live.Title,
                description = description ?? live.Description,
                message = outcome == SaveOutcome.PendingApproval ? ApprovalService.SubmittedMessage : null
            });
        }).DisableAntiforgery();
    }
}
