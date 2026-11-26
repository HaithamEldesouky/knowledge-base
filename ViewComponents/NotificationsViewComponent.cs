using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;

namespace ITKnowledgeBase.ViewComponents;

public record NotificationsVm(int Unread, List<Notification> Recent);

/// <summary>The header bell: unread count + a dropdown of recent notifications.</summary>
public class NotificationsViewComponent : ViewComponent
{
    private readonly NotificationService _notifications;
    private readonly IUserContext _user;
    public NotificationsViewComponent(NotificationService notifications, IUserContext user)
    {
        _notifications = notifications; _user = user;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!_user.IsAuthenticated) return Content(string.Empty);
        var unread = await _notifications.UnreadCountAsync(_user.Username);
        var recent = await _notifications.RecentAsync(_user.Username, 8);
        return View(new NotificationsVm(unread, recent));
    }
}
