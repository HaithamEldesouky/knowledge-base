using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Projects;

public class CreateModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly HtmlSanitizerService _san;
    private readonly ContentService _content;
    private readonly FeaturedVideoService _video;
    private readonly ArticleTransferService _transfer;
    public CreateModel(AppDbContext db, IUserContext user, HtmlSanitizerService san, ContentService content, FeaturedVideoService video, ArticleTransferService transfer)
    {
        _db = db; _user = user; _san = san; _content = content; _video = video; _transfer = transfer;
    }

    [BindProperty] public Project Project { get; set; } = new();
    [BindProperty] public IFormFile? Thumbnail { get; set; }
    [BindProperty] public List<string> SelectedEditors { get; set; } = new();

    public List<AppUser> Users { get; set; } = new();
    public bool CanManage => true; // creator manages the new project
    public string CurrentUsername => _user.Username;

    public async Task<IActionResult> OnGetAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        Project.OwnerUsername = _user.Username; // default owner = creator
        await LoadUsersAsync();
        return Page();
    }

    /// <summary>The import box's notes: what the file carried that could not be used.</summary>
    public IReadOnlyList<string> ImportNotes { get; private set; } = Array.Empty<string>();

    /// <summary>Fill the form from a Word file or an export zip. Saves nothing.</summary>
    public async Task<IActionResult> OnPostImportAsync(IFormFile? importFile)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        ModelState.Clear();
        Project.OwnerUsername = _user.Username; // default owner = creator, unless the file names one
        try { ImportNotes = await _transfer.ImportIntoAsync("Project", Project, importFile); }
        catch (InvalidOperationException ex) { ModelState.AddModelError(string.Empty, ex.Message); }
        await LoadUsersAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        Project.OwnerUsername = OwnerRef.Clean(Project.OwnerUsername);
        if (ModelState.IsValid && !await OwnerRef.IsValidAsync(_db, Project.OwnerUsername))
            ModelState.AddModelError("Project.OwnerUsername", "Pick an existing user, or N/A.");
        if (!ModelState.IsValid) { await LoadUsersAsync(); return Page(); }

        Project.HowToUseHtml = _san.Sanitize(Project.HowToUseHtml);
        Project.BuildDocsHtml = _san.Sanitize(Project.BuildDocsHtml);
        try { _video.Prepare(Project); }
        catch (InvalidOperationException ex) { ModelState.AddModelError(nameof(Project), ex.Message); await LoadUsersAsync(); return Page(); }
        Project.Editors = SelectedEditors.Where(u => !string.IsNullOrWhiteSpace(u) && u != Project.OwnerUsername)
            .Distinct().Select(u => new ProjectEditor { Username = u }).ToList();
        SaveOutcome outcome;
        try { outcome = await _content.CreateAsync("Project", Project, Thumbnail); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("Thumbnail", ex.Message); await LoadUsersAsync(); return Page(); }
        if (outcome == SaveOutcome.PendingApproval)
        {
            TempData["Msg"] = ApprovalService.SubmittedMessage;
            return RedirectToPage("Index");
        }
        return RedirectToPage("Details", new { id = Project.Id });
    }

    private async Task LoadUsersAsync()
        // Only people who may write are worth offering as an owner or a project editor.
        => Users = await _db.Users.Where(u => u.CanWrite)
            .OrderBy(u => u.DisplayName).ToListAsync();
}
