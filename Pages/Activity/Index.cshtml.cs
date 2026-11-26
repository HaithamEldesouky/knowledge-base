using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Activity;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    public IndexModel(AppDbContext db, IUserContext user) { _db = db; _user = user; }

    public List<ActivityLog> Entries { get; set; } = new();
    public string? Type { get; set; }
    public string? Action { get; set; }
    public string? Actor { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }

    /// <summary>Everything the log records against, not just the content types: attachments,
    /// notes, cross-links, system owners and newcomer steps are mutating paths too.</summary>
    public static IReadOnlyList<string> Types { get; } =
        ContentTypes.All.Concat(new[] { "Attachment", "Comment", "Link", "Contact", "Roadmap", "Revision" }).ToList();

    public static IReadOnlyList<string> Actions { get; } =
        new[] { "Created", "Updated", "Deleted", "Restored", "Submitted", "Approved", "Rejected" };

    /// <summary>Everyone who appears in the log, for the actor filter.</summary>
    public List<string> Actors { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(string? type, string? action, string? user, DateOnly? from, DateOnly? to)
    {
        if (!_user.IsAdmin) return RedirectToPage("/AccessDenied");
        (Type, Action, Actor, From, To) = (type, action, user, from, to);

        var q = _db.ActivityLogs.AsQueryable();
        if (!string.IsNullOrWhiteSpace(type)) q = q.Where(a => a.EntityType == type);
        if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action == action);
        if (!string.IsNullOrWhiteSpace(user)) q = q.Where(a => a.UserName == user);
        if (from is { } f) q = q.Where(a => a.When >= f.ToDateTime(TimeOnly.MinValue).ToUniversalTime());
        // "To" is inclusive of the whole day the admin picked.
        if (to is { } t) q = q.Where(a => a.When < t.AddDays(1).ToDateTime(TimeOnly.MinValue).ToUniversalTime());

        Entries = await q.OrderByDescending(a => a.When).Take(300).ToListAsync();
        Actors = await _db.ActivityLogs.Select(a => a.UserName).Distinct().OrderBy(n => n).ToListAsync();
        return Page();
    }

    public bool IsFiltered => !string.IsNullOrWhiteSpace(Type) || !string.IsNullOrWhiteSpace(Action)
        || !string.IsNullOrWhiteSpace(Actor) || From is not null || To is not null;

    public static string LinkFor(ActivityLog a) => ContentTypes.All.Contains(a.EntityType)
        ? ContentTypes.DetailsUrl(a.EntityType, a.EntityId)
        : "#";

    /// <summary>Does this row point at an item that can still be opened?</summary>
    public static bool HasLink(ActivityLog a)
        => a.Action != "Deleted" && a.EntityId > 0 && ContentTypes.All.Contains(a.EntityType);

    /// <summary>The badge class marking an approval decision apart from an ordinary change.</summary>
    public static string ActionClass(string action) => action switch
    {
        "Approved" => "kb-ok",
        "Rejected" => "kb-no",
        "Submitted" => "kb-wait",
        _ => ""
    };
}
