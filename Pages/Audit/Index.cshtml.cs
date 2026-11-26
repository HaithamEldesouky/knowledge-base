using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages.Audit;

/// <summary>The content audit (editors and admins): every stale item across the content types —
/// not edited or reviewed within the review period — filterable by type and owner, sortable, each
/// with a Mark as reviewed button. The rule and the stamp live in <see cref="ReviewService"/>.</summary>
public class IndexModel : PageModel
{
    private readonly ReviewService _reviews;
    private readonly IUserContext _user;
    public IndexModel(ReviewService reviews, IUserContext user) { _reviews = reviews; _user = user; }

    public List<ReviewService.StaleItem> Items { get; set; } = new();
    public int PeriodMonths { get; set; }
    public string? Type { get; set; }
    public string? Owner { get; set; }
    public string Sort { get; set; } = "touched";

    /// <summary>Owners appearing among the stale items (login id → display name), for the owner filter.</summary>
    public List<(string Username, string Name)> Owners { get; set; } = new();

    public static IReadOnlyList<(string Key, string Label)> Sorts { get; } = new[]
    {
        ("touched", "Least recently touched"), ("type", "Type"), ("title", "Title"),
        ("edited", "Last edited"), ("owner", "Owner")
    };

    public async Task<IActionResult> OnGetAsync(string? type, string? owner, string? sort)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        (Type, Owner) = (type, owner);
        Sort = Sorts.Any(s => s.Key == sort) ? sort! : "touched";
        PeriodMonths = await _reviews.PeriodMonthsAsync();

        var all = await _reviews.StaleAsync();
        Owners = all.GroupBy(i => i.OwnerUsername!, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.First().Owner))
            .OrderBy(o => o.Item2, StringComparer.OrdinalIgnoreCase).ToList();

        IEnumerable<ReviewService.StaleItem> q = all;
        if (!string.IsNullOrWhiteSpace(type)) q = q.Where(i => i.Type == type);
        if (!string.IsNullOrWhiteSpace(owner)) q = q.Where(i => string.Equals(i.OwnerUsername, owner, StringComparison.OrdinalIgnoreCase));
        Items = (Sort switch
        {
            "type" => q.OrderBy(i => Label(i.Type)).ThenBy(i => i.LastTouched),
            "title" => q.OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase),
            "edited" => q.OrderByDescending(i => i.UpdatedAt),
            "owner" => q.OrderBy(i => i.Owner, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.LastTouched),
            _ => q.OrderBy(i => i.LastTouched)
        }).ToList();
        return Page();
    }

    /// <summary>Mark as reviewed: stamps the item (no revision, no approval) and returns to the same view.</summary>
    public async Task<IActionResult> OnPostReviewAsync(string itemType, int id, string? type, string? owner, string? sort)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        try
        {
            if (await _reviews.MarkReviewedAsync(itemType, id, _user)) TempData["Msg"] = "Marked as reviewed.";
            else TempData["Err"] = "That item no longer exists.";
        }
        catch (InvalidOperationException ex) { TempData["Err"] = ex.Message; }
        return RedirectToPage(new { type, owner, sort });
    }

    public bool IsFiltered => !string.IsNullOrWhiteSpace(Type) || !string.IsNullOrWhiteSpace(Owner);

    /// <summary>A content type's name as the dashboard shows it.</summary>
    public static string Label(string type) => Account.SettingsModel.CardLabel(type);
}
