using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages;

public class NotificationsModel : PageModel
{
    private readonly NotificationService _notifications;
    private readonly IUserContext _user;
    public NotificationsModel(NotificationService notifications, IUserContext user)
    {
        _notifications = notifications; _user = user;
    }

    public List<Notification> Items { get; set; } = new();

    public async Task<IActionResult> OnGetAsync()
    {
        if (!_user.IsAuthenticated) return RedirectToPage("/Account/Login");
        Items = await _notifications.AllAsync(_user.Username);
        return Page();
    }

    public async Task<IActionResult> OnPostReadAllAsync()
    {
        if (!_user.IsAuthenticated) return RedirectToPage("/Account/Login");
        await _notifications.MarkAllReadAsync(_user.Username);
        return RedirectToPage();
    }
}
