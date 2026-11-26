using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Endpoints;

// Favorites (pin toggle) and My Lists (per-user named item collections).
public static partial class ApiEndpoints
{
    private static void MapCollections(WebApplication app, bool requireLogin)
    {
        // Toggle a favorite/pin for the current user. Any signed-in user.
        var epFav = app.MapPost("/api/favorite", async (HttpRequest req, AppDbContext db, IUserContext user, CancellationToken ct) =>
        {
            var form = await req.ReadFormAsync(ct);
            var itemType = form["itemType"].ToString();
            if (!ContentTypes.All.Contains(itemType)) return Results.BadRequest(new { error = "Invalid item type." });
            if (!int.TryParse(form["itemId"], out var itemId)) return Results.BadRequest(new { error = "Invalid item id." });

            var existing = await db.Favorites.FirstOrDefaultAsync(
                f => f.Username == user.Username && f.ItemType == itemType && f.ItemId == itemId, ct);
            bool favorited;
            if (existing is not null) { db.Favorites.Remove(existing); favorited = false; }
            else { db.Favorites.Add(new Favorite { Username = user.Username, ItemType = itemType, ItemId = itemId }); favorited = true; }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { favorited });
        }).DisableAntiforgery();
        if (requireLogin) epFav.RequireAuthorization();

        // ---- Personal lists (named collections of items) ----

        // The current user's lists (with a flag for whether each contains type/id). Any signed-in user.
        var epLists = app.MapGet("/api/lists", async (string? type, int? id, ListService lists, IUserContext user, CancellationToken ct) =>
            Results.Ok(await lists.SummariesForItemAsync(user.Username, type, id, ct)));
        if (requireLogin) epLists.RequireAuthorization();

        // Create a list.
        var epListCreate = app.MapPost("/api/lists", async (HttpRequest req, ListService lists, IUserContext user, CancellationToken ct) =>
        {
            var form = await req.ReadFormAsync(ct);
            var name = form["name"].ToString().Trim();
            if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest(new { error = "Name is required." });
            if (name.Length > 100) name = name[..100];
            var list = await lists.CreateAsync(user.Username, name, ct);
            return Results.Ok(new { id = list.Id, name = list.Name });
        }).DisableAntiforgery();
        if (requireLogin) epListCreate.RequireAuthorization();

        // Add an item to a list.
        var epListAdd = app.MapPost("/api/lists/{id:int}/add", async (int id, HttpRequest req, ListService lists, IUserContext user, CancellationToken ct) =>
        {
            var form = await req.ReadFormAsync(ct);
            var type = form["type"].ToString();
            if (!int.TryParse(form["itemId"], out var itemId)) return Results.BadRequest(new { error = "Invalid item id." });
            var ok = await lists.AddAsync(id, user.Username, type, itemId, ct);
            return Results.Ok(new { ok });
        }).DisableAntiforgery();
        if (requireLogin) epListAdd.RequireAuthorization();

        // Remove an item from a list.
        var epListRemove = app.MapPost("/api/lists/{id:int}/remove", async (int id, HttpRequest req, ListService lists, IUserContext user, CancellationToken ct) =>
        {
            var form = await req.ReadFormAsync(ct);
            var type = form["type"].ToString();
            if (!int.TryParse(form["itemId"], out var itemId)) return Results.BadRequest(new { error = "Invalid item id." });
            await lists.RemoveAsync(id, user.Username, type, itemId, ct);
            return Results.Ok(new { ok = true });
        }).DisableAntiforgery();
        if (requireLogin) epListRemove.RequireAuthorization();

        // Delete a whole list.
        var epListDelete = app.MapPost("/api/lists/{id:int}/delete", async (int id, ListService lists, IUserContext user, CancellationToken ct) =>
        {
            await lists.DeleteListAsync(id, user.Username, ct);
            return Results.Ok(new { ok = true });
        }).DisableAntiforgery();
        if (requireLogin) epListDelete.RequireAuthorization();
    }
}
