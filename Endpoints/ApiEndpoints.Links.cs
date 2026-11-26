using ITKnowledgeBase.Data;
using ITKnowledgeBase.Services;

namespace ITKnowledgeBase.Endpoints;

// Cross-links between content items (related-items panel + the add-link picker).
// A non-admin's link change waits for approval.
public static partial class ApiEndpoints
{
    private static void MapLinks(WebApplication app, bool requireLogin)
    {
        // Related items for (type,id). Any signed-in user.
        var epLinks = app.MapGet("/api/links", async (string type, int id, LinkService links, CancellationToken ct) =>
        {
            if (!LinkService.Types.Contains(type)) return Results.BadRequest(new { error = "Invalid type." });
            return Results.Ok(await links.GetRelatedAsync(type, id, ct));
        });
        if (requireLogin) epLinks.RequireAuthorization();

        // Search for a link target. Editors only (used by the add-link picker).
        var epLinkSearch = app.MapGet("/api/link-search", async (string? q, string? excludeType, int? excludeId, LinkService links, IUserContext user, CancellationToken ct) =>
        {
            if (!user.CanWrite) return Results.StatusCode(403);
            return Results.Ok(await links.SearchAsync(q ?? "", excludeType, excludeId, ct));
        });
        if (requireLogin) epLinkSearch.RequireAuthorization();

        // Add a link. Editors only.
        var epLinkAdd = app.MapPost("/api/links", AddLinkAsync).DisableAntiforgery();
        if (requireLogin) epLinkAdd.RequireAuthorization();

        // Remove a link. Editors only.
        var epLinkDel = app.MapPost("/api/links/{id:int}/delete", DeleteLinkAsync).DisableAntiforgery();
        if (requireLogin) epLinkDel.RequireAuthorization();
    }

    /// <summary>The add-link handler. A project end must be one the user may edit (its access
    /// list), so a link can't change a project its Edit page refuses them.</summary>
    public static async Task<IResult> AddLinkAsync(HttpRequest req, AppDbContext db, LinkService links,
        IUserContext user, ApprovalService approvals, ActivityService activity, CancellationToken ct)
    {
        if (!user.CanWrite) return Results.StatusCode(403);
        var form = await req.ReadFormAsync(ct);
        var fromType = form["fromType"].ToString();
        var toType = form["toType"].ToString();
        if (!int.TryParse(form["fromId"], out var fromId) || !int.TryParse(form["toId"], out var toId))
            return Results.BadRequest(new { error = "Invalid ids." });
        if (!LinkService.Types.Contains(fromType) || !LinkService.Types.Contains(toType))
            return Results.BadRequest(new { error = "Invalid type." });
        if (!await ProjectAccess.MayEditAsync(db, fromType, fromId, user, ct)
            || !await ProjectAccess.MayEditAsync(db, toType, toId, user, ct))
            return Results.StatusCode(403);

        var title = await db.ResolveTitleAsync(fromType, fromId, ct: ct) ?? fromType;
        // A link joins two cards: it applies directly only when the user decides both.
        var card = await approvals.LinkApprovalCardAsync(fromType, toType, ct);
        if (card is not null)
        {
            var (cardId, cardTitle) = card == fromType ? (fromId, title)
                : (toId, await db.ResolveTitleAsync(toType, toId, ct: ct) ?? toType);
            await approvals.SubmitAsync("Link", "Create", card, cardId, cardTitle,
                new { FromType = fromType, FromId = fromId, ToType = toType, ToId = toId }, ct: ct);
            return Results.Ok(new { pending = true, message = ApprovalService.SubmittedMessage });
        }

        var ok = await links.AddAsync(fromType, fromId, toType, toId, user.Name, ct);
        if (ok) await activity.LogAsync("Created", "Link", fromId, title);
        return Results.Ok(new { ok });
    }

    /// <summary>The remove-link handler. Gated on its project end(s) as <see cref="AddLinkAsync"/> is.</summary>
    public static async Task<IResult> DeleteLinkAsync(int id, AppDbContext db, LinkService links,
        IUserContext user, ApprovalService approvals, ActivityService activity, CancellationToken ct)
    {
        if (!user.CanWrite) return Results.StatusCode(403);
        var link = await db.Links.FindAsync(new object[] { id }, ct);
        if (link is null) return Results.NotFound();
        if (!await ProjectAccess.MayEditAsync(db, link.FromType, link.FromId, user, ct)
            || !await ProjectAccess.MayEditAsync(db, link.ToType, link.ToId, user, ct))
            return Results.StatusCode(403);
        var title = await db.ResolveTitleAsync(link.FromType, link.FromId, ct: ct) ?? link.FromType;

        // Links are normalized, so FromType may be either end: check both stored ends.
        var card = await approvals.LinkApprovalCardAsync(link.FromType, link.ToType, ct);
        if (card is not null)
        {
            var (cardId, cardTitle) = card == link.FromType ? (link.FromId, title)
                : (link.ToId, await db.ResolveTitleAsync(link.ToType, link.ToId, ct: ct) ?? link.ToType);
            await approvals.SubmitAsync("Link", "Delete", card, cardId, cardTitle,
                // Both ends ride along, so the queue and the bells name the link, and deleting
                // either end closes this change.
                new { LinkId = id, link.FromType, link.FromId, link.ToType, link.ToId }, ct: ct);
            return Results.Ok(new { pending = true, message = ApprovalService.SubmittedDeleteMessage });
        }

        await links.RemoveAsync(id, ct);
        await activity.LogAsync("Deleted", "Link", link.FromId, title);
        return Results.Ok(new { ok = true });
    }
}
