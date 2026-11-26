using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages.GetStarted;

/// <summary>Where admins and mentors write the roadmap. Without <c>?newcomer=</c> it edits the
/// shared template every newcomer starts from; with one it tailors that newcomer's copy — swap a
/// template step for their own version, skip one, or add a step only they get. The template is
/// never touched from a newcomer's view, and <see cref="MentorService.ResolveTailorTargetAsync"/>
/// is the gate on whose roadmap a mentor may open.</summary>
public class ManageModel : PageModel
{
    private readonly RoadmapService _roadmap;
    private readonly IUserContext _user;
    private readonly ActivityService _activity;
    private readonly HtmlSanitizerService _san;
    private readonly MentorService _mentors;
    private readonly FeaturedVideoService _video;
    public ManageModel(RoadmapService roadmap, IUserContext user, ActivityService activity,
        HtmlSanitizerService san, MentorService mentors, FeaturedVideoService video)
    {
        _roadmap = roadmap; _user = user; _activity = activity; _san = san; _mentors = mentors; _video = video;
    }

    /// <summary>The newcomer being tailored for; empty means the shared template.</summary>
    [BindProperty(SupportsGet = true)] public string? Newcomer { get; set; }

    public List<RoadmapItem> Items { get; set; } = new();
    [BindProperty] public RoadmapItem Input { get; set; } = new();
    public bool Editing => Input.Id != 0;
    /// <summary>The edited step's files (empty for a new step — it has no id to attach to yet).</summary>
    public List<Attachment> Attachments { get; set; } = new();

    /// <summary>Whose roadmap is being tailored, or null when editing the shared template.</summary>
    public string? Target { get; private set; }
    public string TargetName { get; private set; } = "";
    public bool Tailoring => Target is not null;

    /// <summary>The newcomers this manager may switch between, for the picker.</summary>
    public List<MenteeProgress> Choices { get; private set; } = new();

    private IActionResult? RequireManager() => RoadmapService.CanManage(_user) ? null : RedirectToPage("/AccessDenied");

    public async Task<IActionResult> OnGetAsync(int? edit)
    {
        if (RequireManager() is { } r) return r;
        if (await ResolveAsync() is { } denied) return denied;

        Items = Tailoring
            ? await _roadmap.GetItemsForAsync(Target, includeInactive: true)
            : await _roadmap.GetItemsAsync(includeInactive: true);

        Input = (edit is int id ? Items.FirstOrDefault(i => i.Id == id) : null)
                ?? new RoadmapItem { SortOrder = NextOrder(), IsActive = true, NewcomerUsername = Target };
        if (Editing) Attachments = await _roadmap.AttachmentsAsync(Input.Id);
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (RequireManager() is { } r) return r;
        if (await ResolveAsync() is { } denied) return denied;
        if (string.IsNullOrWhiteSpace(Input.Title))
        {
            TempData["Err"] = "Step title is required.";
            return RedirectToPage(new { newcomer = Newcomer, edit = Input.Id == 0 ? (int?)null : Input.Id });
        }
        if (Input.DueOffsetDays is not int due || due < 1 || due > 365)
        {
            TempData["Err"] = "Every step needs a deadline: 1 to 365 days after the newcomer is paired with a mentor.";
            return RedirectToPage(new { newcomer = Newcomer, edit = Input.Id == 0 ? (int?)null : Input.Id });
        }
        // Only the form's fields go on: a posted TemplateItemId, NewcomerUsername, Url or CreatedAt is dropped.
        var step = EditableFields(Input);
        step.ContentHtml = _san.Sanitize(step.ContentHtml);
        try { _video.Prepare(step); }
        catch (InvalidOperationException ex)
        {
            TempData["Err"] = ex.Message;
            return RedirectToPage(new { newcomer = Newcomer, edit = step.Id == 0 ? (int?)null : step.Id });
        }
        var isNew = step.Id == 0;
        if (!isNew)
        {
            var existing = await _roadmap.GetAsync(step.Id);
            if (existing is null || !Owns(existing)) return NotFound();
        }
        // A step added while tailoring belongs to that newcomer alone; otherwise it joins the template.
        if (isNew) step.NewcomerUsername = Target;
        await _roadmap.SaveAsync(step);
        await _activity.LogAsync(isNew ? "Created" : "Updated", "Roadmap", step.Id, Label(step.Title));
        if (isNew)
        {
            // Stay on the new step so its attachments can be added (it now has an id).
            TempData["Msg"] = "Step added. You can attach files to it below.";
            return RedirectToPage(new { newcomer = Newcomer, edit = step.Id });
        }
        TempData["Msg"] = "Step updated.";
        return RedirectToPage(new { newcomer = Newcomer });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (RequireManager() is { } r) return r;
        if (await ResolveAsync() is { } denied) return denied;
        var step = await _roadmap.GetAsync(id);
        if (step is null || !Owns(step)) return NotFound();
        await _roadmap.DeleteAsync(id);
        await _activity.LogAsync("Deleted", "Roadmap", id, Label(step.Title));
        TempData["Msg"] = "Step deleted.";
        return RedirectToPage(new { newcomer = Newcomer });
    }

    /// <summary>Give this newcomer their own copy of a template step — to edit it (<paramref name="hide"/>
    /// false, which opens the copy for editing) or to skip it for them (true).</summary>
    public async Task<IActionResult> OnPostTailorAsync(int id, bool hide)
    {
        if (RequireManager() is { } r) return r;
        if (await ResolveAsync() is { } denied) return denied;
        if (Target is null) return RedirectToPage();
        try
        {
            var own = await _roadmap.TailorAsync(id, Target, hide);
            await _activity.LogAsync(hide ? "Skipped" : "Tailored", "Roadmap", own.Id, Label(own.Title));
            TempData["Msg"] = hide
                ? $"Skipped for {TargetName}. Everyone else still has it."
                : $"This step is now {TargetName}’s own copy — edit it below.";
            return RedirectToPage(new { newcomer = Newcomer, edit = hide ? (int?)null : own.Id });
        }
        catch (InvalidOperationException ex)
        {
            TempData["Err"] = ex.Message;
            return RedirectToPage(new { newcomer = Newcomer });
        }
    }

    /// <summary>Drop this newcomer's copy of a template step: they go back to the shared version.</summary>
    public async Task<IActionResult> OnPostResetAsync(int id)
    {
        if (RequireManager() is { } r) return r;
        if (await ResolveAsync() is { } denied) return denied;
        if (Target is null) return RedirectToPage();
        await _roadmap.ResetToTemplateAsync(id, Target);
        await _activity.LogAsync("Reset", "Roadmap", id, $"step for {Target}");
        TempData["Msg"] = $"{TargetName} is back on the shared version of that step.";
        return RedirectToPage(new { newcomer = Newcomer });
    }

    /// <summary>Fills <see cref="Target"/> and the picker, or returns the redirect to answer with.</summary>
    private async Task<IActionResult?> ResolveAsync()
    {
        var target = await _mentors.ResolveTailorTargetAsync(Newcomer);
        if (target.Denied) return RedirectToPage("/AccessDenied");
        Target = target.Username;
        if (_mentors.CanMentor) Choices = await _mentors.MenteesAsync();
        if (Target is not null) TargetName = await _mentors.DisplayNameAsync(Target);
        return null;
    }

    /// <summary>Is this a step the current view may rewrite? Tailoring touches only that newcomer's
    /// own rows; the template view touches only template rows.</summary>
    private bool Owns(RoadmapItem step) =>
        string.Equals(step.NewcomerUsername, Target, StringComparison.OrdinalIgnoreCase);

    /// <summary>A fresh step carrying only what the Manage form edits. Which roadmap a step belongs to
    /// (<see cref="RoadmapItem.NewcomerUsername"/>, <see cref="RoadmapItem.TemplateItemId"/>) is set by
    /// the handler, never by the post.</summary>
    private static RoadmapItem EditableFields(RoadmapItem posted) => new()
    {
        Id = posted.Id,
        Title = posted.Title,
        Description = posted.Description,
        ContentHtml = posted.ContentHtml,
        VideoUrl = posted.VideoUrl,
        VideoCaptionsUrl = posted.VideoCaptionsUrl,
        VideoDurationSeconds = posted.VideoDurationSeconds,
        Stage = posted.Stage,
        SortOrder = posted.SortOrder,
        DueOffsetDays = posted.DueOffsetDays,
        IsActive = posted.IsActive,
    };

    private string Label(string title) => Tailoring ? $"{title} (for {Target})" : title;

    private int NextOrder() => (Items.Count == 0 ? 0 : Items.Max(i => i.SortOrder)) + 10;
}
