using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Projects;

public class EditModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly HtmlSanitizerService _san;
    private readonly ContentService _content;
    private readonly FeaturedVideoService _video;
    public EditModel(AppDbContext db, IUserContext user, HtmlSanitizerService san, ContentService content, FeaturedVideoService video)
    {
        _db = db; _user = user; _san = san; _content = content; _video = video;
    }

    [BindProperty] public Project Project { get; set; } = default!;
    [BindProperty] public IFormFile? Thumbnail { get; set; }
    [BindProperty] public List<string> SelectedEditors { get; set; } = new();

    public List<AppUser> Users { get; set; } = new();
    public bool CanManage { get; set; }
    public string CurrentUsername => _user.Username;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var project = await _db.Projects.Include(p => p.Editors).FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return NotFound();
        if (!ProjectAccess.CanEdit(project, _user)) return RedirectToPage("/AccessDenied");
        Project = project;
        CanManage = ProjectAccess.CanManage(project, _user);
        SelectedEditors = project.Editors.Select(e => e.Username).ToList();
        await LoadUsersAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var existing = await _db.Projects.Include(p => p.Editors).FirstOrDefaultAsync(p => p.Id == Project.Id);
        if (existing is null) return NotFound();
        if (!ProjectAccess.CanEdit(existing, _user)) return RedirectToPage("/AccessDenied");
        CanManage = ProjectAccess.CanManage(existing, _user);
        // Only someone who manages the project can change its owner; for everyone else the field is read-only and not posted.
        if (!CanManage) ModelState.Remove("Project.OwnerUsername");
        else
        {
            Project.OwnerUsername = OwnerRef.Clean(Project.OwnerUsername);
            if (ModelState.IsValid && !await OwnerRef.IsValidAsync(_db, Project.OwnerUsername))
                ModelState.AddModelError("Project.OwnerUsername", "Pick an existing user, or N/A.");
        }
        if (!ModelState.IsValid) { await LoadUsersAsync(); return Page(); }
        // Check the video and derive its transcript on the submitted copy; CopyFields carries it over.
        try { _video.Prepare(Project); }
        catch (InvalidOperationException ex) { ModelState.AddModelError(nameof(Project), ex.Message); await LoadUsersAsync(); return Page(); }

        SaveOutcome outcome;
        try { outcome = await _content.UpdateAsync("Project", existing, CopyFields, Thumbnail); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("Thumbnail", ex.Message); await LoadUsersAsync(); return Page(); }
        if (outcome == SaveOutcome.PendingApproval) TempData["Msg"] = ApprovalService.SubmittedMessage;
        return RedirectToPage("Details", new { id = existing.Id });
    }

    private void CopyFields(Project existing)
    {
        existing.Name = Project.Name;
        existing.Summary = Project.Summary;
        existing.Tags = Project.Tags;
        existing.HowToUseHtml = _san.Sanitize(Project.HowToUseHtml);
        existing.BuildDocsHtml = _san.Sanitize(Project.BuildDocsHtml);
        existing.IsPublished = Project.IsPublished;
        existing.VideoUrl = Project.VideoUrl;
        existing.VideoCaptionsUrl = Project.VideoCaptionsUrl;
        existing.VideoTranscript = Project.VideoTranscript;
        existing.VideoDurationSeconds = Project.VideoDurationSeconds;

        // Only the owner / an admin may change ownership and the allowed-editor list.
        if (CanManage)
        {
            existing.OwnerUsername = OwnerRef.Clean(Project.OwnerUsername) ?? existing.OwnerUsername;
            var wanted = SelectedEditors.Where(u => !string.IsNullOrWhiteSpace(u) && u != existing.OwnerUsername).Distinct().ToHashSet();
            existing.Editors.RemoveAll(e => !wanted.Contains(e.Username));
            foreach (var u in wanted)
                if (!existing.Editors.Any(e => e.Username == u))
                    existing.Editors.Add(new ProjectEditor { Username = u });
        }
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var project = await _db.Projects.Include(p => p.Editors).FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return RedirectToPage("Index");
        // Only an owner/admin may delete a project, and only if they hold the Delete capability.
        if (!_user.CanDelete || !ProjectAccess.CanManage(project, _user)) return RedirectToPage("/AccessDenied");
        if (await _content.DeleteAsync("Project", project) == SaveOutcome.PendingApproval)
            TempData["Msg"] = ApprovalService.SubmittedDeleteMessage;
        return RedirectToPage("Index");
    }

    private async Task LoadUsersAsync()
        // Only people who may write are worth offering as an owner or a project editor.
        => Users = await _db.Users.Where(u => u.CanWrite)
            .OrderBy(u => u.DisplayName).ToListAsync();
}
