using ITKnowledgeBase.Services;

namespace ITKnowledgeBase.Endpoints;

// Notification bell actions: mark-all-read and opening a single notification link.
public static partial class ApiEndpoints
{
    private static void MapNotifications(WebApplication app, bool requireLogin)
    {
        // Mark all of the current user's notifications read.
        var epNotifReadAll = app.MapPost("/api/notifications/read-all", async (NotificationService notifications, IUserContext user, CancellationToken ct) =>
        {
            await notifications.MarkAllReadAsync(user.Username, ct);
            return Results.Ok(new { ok = true });
        }).DisableAntiforgery();
        if (requireLogin) epNotifReadAll.RequireAuthorization();

        // Open a notification: mark it read, then redirect to the item it points at.
        var epNotifOpen = app.MapGet("/n/{id:int}", async (int id, NotificationService notifications, IUserContext user, CancellationToken ct) =>
        {
            var url = await notifications.MarkReadAsync(id, user.Username, ct);
            return Results.Redirect(string.IsNullOrWhiteSpace(url) ? "/Notifications" : url);
        });
        if (requireLogin) epNotifOpen.RequireAuthorization();
    }
}
