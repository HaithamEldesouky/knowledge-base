using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

// Comments/notes on content items, their deletion, and the @mention user-search
// used by the comment editor's autocomplete. A non-admin's note waits for approval.
public static partial class ApiEndpoints
{
    private static void MapComments(WebApplication app, bool requireLogin)
    {
        // Add a comment/note. Any signed-in user.
        var epComment = app.MapPost("/api/comment", AddCommentAsync).DisableAntiforgery();
        if (requireLogin) epComment.RequireAuthorization();

        // Delete a comment (author or admin). Any signed-in user (checked inside).
        var epCommentDel = app.MapPost("/api/comment/{id:int}/delete", async (int id, AppDbContext db, IUserContext user,
            ApprovalService approvals, ActivityService activity, CancellationToken ct) =>
        {
            var c = await db.Comments.FindAsync(new object[] { id }, ct);
            if (c is null) return Results.NotFound();
            if (c.Author != user.Name && !user.IsAdmin) return Results.StatusCode(403);
            var title = await db.ResolveTitleAsync(c.ItemType, c.ItemId, ct: ct) ?? c.ItemType;

            if (await approvals.RequiresApprovalAsync(c.ItemType, ct))
            {
                await approvals.SubmitAsync("Comment", "Delete", c.ItemType, c.ItemId, title,
                    // The text rides along so the queue can say which note goes.
                    new { CommentId = c.Id, c.Body }, ct: ct);
                return Results.Ok(new { pending = true, message = ApprovalService.SubmittedDeleteMessage });
            }

            db.Comments.Remove(c);
            await db.SaveChangesAsync(ct);
            await activity.LogAsync("Deleted", "Comment", c.ItemId, title);
            return Results.Ok(new { ok = true });
        }).DisableAntiforgery();
        if (requireLogin) epCommentDel.RequireAuthorization();

        // Users matching a token, for the comment @mention picker. Any signed-in user.
        var epMention = app.MapGet("/api/mention-search", async (string? q, AppDbContext db, CancellationToken ct) =>
        {
            var t = (q ?? "").Trim().ToLower();
            if (t.Length < 1) return Results.Ok(Array.Empty<object>());
            var users = await db.Users
                .Where(u => u.Username.ToLower().Contains(t) || u.DisplayName.ToLower().Contains(t))
                .OrderBy(u => u.DisplayName).Take(6)
                .Select(u => new { username = u.Username, displayName = u.DisplayName })
                .ToListAsync(ct);
            return Results.Ok(users);
        });
        if (requireLogin) epMention.RequireAuthorization();
    }

    /// <summary>/api/comment: add a note to a content item the caller can see, or queue it for
    /// approval. A missing (or hidden) item is a 404, so no orphan note is stored or queued.</summary>
    public static async Task<IResult> AddCommentAsync(HttpRequest req, AppDbContext db, IUserContext user,
        NotificationService notifications, ApprovalService approvals, ActivityService activity, CancellationToken ct)
    {
        var form = await req.ReadFormAsync(ct);
        var itemType = form["itemType"].ToString();
        var body = form["body"].ToString();
        if (!ContentTypes.All.Contains(itemType)) return Results.BadRequest(new { error = "Invalid item type." });
        if (!int.TryParse(form["itemId"], out var itemId)) return Results.BadRequest(new { error = "Invalid item id." });
        if (string.IsNullOrWhiteSpace(body)) return Results.BadRequest(new { error = "Empty comment." });
        if (body.Length > 4000) body = body[..4000];
        body = body.Trim();
        var title = await db.ResolveTitleAsync(itemType, itemId, ct: ct);
        if (title is null) return Results.NotFound(new { error = "That item no longer exists." });

        if (await approvals.RequiresApprovalAsync(itemType, ct))
        {
            await approvals.SubmitAsync("Comment", "Create", itemType, itemId, title, new { Body = body }, ct: ct);
            return Results.Ok(new { pending = true, message = ApprovalService.SubmittedMessage });
        }

        db.Comments.Add(new Comment { ItemType = itemType, ItemId = itemId, Author = user.Name, Body = body });
        await db.SaveChangesAsync(ct);
        await notifications.CreateMentionsAsync(body, user.Name, user.Username, itemType, itemId, ct);
        await activity.LogAsync("Created", "Comment", itemId, title);
        return Results.Ok(new { ok = true });
    }
}
