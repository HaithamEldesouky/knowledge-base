using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages.GetStarted;

/// <summary>One newcomer's roadmap checklist. Whose it is comes from <c>?newcomer=</c>: your own by
/// default, or — for a mentor following their newcomers, and for an admin following anyone — the one
/// picked from the list. A mentor or admin who is not a newcomer themselves has no checklist of their
/// own and lands on the picker instead. <see cref="MentorService.ResolveTargetAsync"/> is the only gate.
/// The steps shown are that newcomer's own — the shared template as their mentor tailored it.</summary>
public class IndexModel : PageModel
{
    private readonly RoadmapService _roadmap;
    private readonly IUserContext _user;
    private readonly MentorService _mentors;
    public IndexModel(RoadmapService roadmap, IUserContext user, MentorService mentors)
    {
        _roadmap = roadmap; _user = user; _mentors = mentors;
    }

    /// <summary>The newcomer whose checklist to show; empty means "work it out from who I am".</summary>
    [BindProperty(SupportsGet = true)] public string? Newcomer { get; set; }

    public List<RoadmapItem> Items { get; set; } = new();
    public HashSet<int> Done { get; set; } = new();
    public bool CanManage => RoadmapService.CanManage(_user);

    /// <summary>The day this newcomer was paired with a mentor, which their deadlines count from; null if unpaired.</summary>
    public DateTime? PairedAt { get; private set; }
    public DateTime Now { get; } = DateTime.UtcNow;
    public int OverdueCount => RoadmapDeadline.CountOverdue(Items, Done, PairedAt, Now);

    /// <summary>Whose progress is on screen, or null when a supervisor hasn't picked anyone yet.</summary>
    public string? Target { get; private set; }
    public string TargetName { get; private set; } = "";
    public bool IsSelf => Target is not null && string.Equals(Target, _user.Username, StringComparison.OrdinalIgnoreCase);

    /// <summary>The newcomers this user may switch between: theirs if a mentor, all of them for an admin.</summary>
    public List<MenteeProgress> Choices { get; private set; } = new();

    public int Total => Items.Count;
    public int CompletedCount => Items.Count(i => Done.Contains(i.Id));
    public int Percent => Total == 0 ? 0 : (int)Math.Round(100.0 * CompletedCount / Total);
    public bool AllDone => Total > 0 && CompletedCount == Total;

    public IEnumerable<IGrouping<string, RoadmapItem>> Stages =>
        Items.GroupBy(i => string.IsNullOrWhiteSpace(i.Stage) ? "Steps" : i.Stage!.Trim());

    public async Task<IActionResult> OnGetAsync()
    {
        if (await ResolveTargetAsync() is { } denied) return denied;

        if (_mentors.CanMentor) Choices = await _mentors.MenteesAsync();
        if (Target is not null)
        {
            Items = await _roadmap.GetItemsForAsync(Target);
            Done = await _roadmap.CompletedItemIdsAsync(Target);
            PairedAt = await _roadmap.PairedAtAsync(Target);
            TargetName = IsSelf ? _user.Name : await _mentors.DisplayNameAsync(Target);
        }
        return Page();
    }

    public async Task<IActionResult> OnPostToggleAsync(int id)
    {
        if (!_user.IsAuthenticated) return RedirectToPage("/Account/Login");
        if (await ResolveTargetAsync() is { } denied) return denied;
        if (Target is null) return RedirectToPage("/AccessDenied");

        await _roadmap.ToggleAsync(Target, id, _user.Username);
        return RedirectToPage(new { newcomer = Newcomer });
    }

    /// <summary>Fills <see cref="Target"/> from <see cref="MentorService.ResolveTargetAsync"/>, or
    /// returns the redirect to answer with.</summary>
    private async Task<IActionResult?> ResolveTargetAsync()
    {
        var target = await _mentors.ResolveTargetAsync(Newcomer);
        if (target.Denied) return RedirectToPage("/AccessDenied");
        Target = target.Username;
        return null;
    }
}
