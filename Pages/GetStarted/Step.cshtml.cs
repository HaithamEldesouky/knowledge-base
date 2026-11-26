using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages.GetStarted;

/// <summary>One newcomer step's own page: its rich body and attachments. Admins and mentors see
/// inactive steps too and may attach or remove files here directly. The tick follows the checklist
/// it was opened from — <c>?newcomer=</c> carries whose progress is being marked, gated by
/// <see cref="MentorService.ResolveTargetAsync"/>.</summary>
public class StepModel : PageModel
{
    private readonly RoadmapService _roadmap;
    private readonly IUserContext _user;
    private readonly MentorService _mentors;
    public StepModel(RoadmapService roadmap, IUserContext user, MentorService mentors)
    {
        _roadmap = roadmap; _user = user; _mentors = mentors;
    }

    /// <summary>The newcomer whose progress this step's tick belongs to; empty means your own.</summary>
    [BindProperty(SupportsGet = true)] public string? Newcomer { get; set; }

    public RoadmapItem Item { get; set; } = new();
    public List<Attachment> Attachments { get; set; } = new();
    public bool Done { get; set; }
    public DateTime? PairedAt { get; private set; }
    public DateTime Now { get; } = DateTime.UtcNow;
    public bool CanManage => RoadmapService.CanManage(_user);

    /// <summary>Whose progress the tick records, or null when a supervisor opened the step without
    /// picking a newcomer — then there is nothing to tick.</summary>
    public string? Target { get; private set; }
    public string TargetName { get; private set; } = "";
    public bool IsSelf => Target is not null && string.Equals(Target, _user.Username, StringComparison.OrdinalIgnoreCase);

    /// <summary>A still-shared template step viewed in a specific newcomer's context can't be
    /// edited in place here (Manage's "own this step" check would reject the save) — offer tailoring
    /// a copy for that newcomer instead of Edit.</summary>
    public bool ShowCustomise => CanManage && Item.IsTemplate && Target is not null;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (await ResolveTargetAsync() is { } denied) return denied;

        var item = await _roadmap.GetAsync(id);
        if (item is null || (!item.IsActive && !CanManage)) return NotFound();
        // A step written for one newcomer is only reachable from their roadmap.
        if (!RoadmapService.BelongsTo(item, Target)) return NotFound();
        Item = item;
        Attachments = await _roadmap.AttachmentsAsync(id);
        if (Target is not null)
        {
            Done = (await _roadmap.CompletedItemIdsAsync(Target)).Contains(id);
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
        return RedirectToPage(new { id, newcomer = Newcomer });
    }

    /// <summary>Give the newcomer behind this view their own copy of this template step, then send
    /// the caller to edit that copy on Manage — the template itself stays untouched from here.</summary>
    public async Task<IActionResult> OnPostCustomiseAsync(int id)
    {
        if (!RoadmapService.CanManage(_user)) return RedirectToPage("/AccessDenied");
        if (await ResolveTargetAsync() is { } denied) return denied;
        if (Target is null) return RedirectToPage(new { id, newcomer = Newcomer });

        var own = await _roadmap.TailorAsync(id, Target);
        return RedirectToPage("Manage", new { newcomer = Newcomer, edit = own.Id });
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
