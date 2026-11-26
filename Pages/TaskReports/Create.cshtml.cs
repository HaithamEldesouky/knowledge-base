using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.TaskReports;

public class CreateModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly HtmlSanitizerService _san;
    private readonly ContentService _content;
    private readonly ArticleTransferService _transfer;
    public CreateModel(AppDbContext db, IUserContext user, HtmlSanitizerService san, ContentService content, ArticleTransferService transfer)
    {
        _db = db; _user = user; _san = san; _content = content; _transfer = transfer;
    }

    [BindProperty] public TaskReport TaskReport { get; set; } = new();
    [BindProperty] public IFormFile? Thumbnail { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        TaskReport.OwnerUsername = _user.Username; // default owner = creator
        await LoadListsAsync();
        return Page();
    }

    /// <summary>The import box's notes: what the file carried that could not be used.</summary>
    public IReadOnlyList<string> ImportNotes { get; private set; } = Array.Empty<string>();

    /// <summary>Fill the form from a Word file or an export zip. Saves nothing.</summary>
    public async Task<IActionResult> OnPostImportAsync(IFormFile? importFile)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        ModelState.Clear();
        TaskReport.OwnerUsername = _user.Username; // default owner = creator, unless the file names one
        try { ImportNotes = await _transfer.ImportIntoAsync("TaskReport", TaskReport, importFile); }
        catch (InvalidOperationException ex) { ModelState.AddModelError(string.Empty, ex.Message); }
        await LoadListsAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        TaskReport.OwnerUsername = OwnerRef.Clean(TaskReport.OwnerUsername);
        if (ModelState.IsValid && !await OwnerRef.IsValidAsync(_db, TaskReport.OwnerUsername))
            ModelState.AddModelError("TaskReport.OwnerUsername", "Pick an existing user, or N/A.");
        if (!ModelState.IsValid) { await LoadListsAsync(); return Page(); }

        TaskReport.ContentHtml = _san.Sanitize(TaskReport.ContentHtml);
        SaveOutcome outcome;
        try { outcome = await _content.CreateAsync("TaskReport", TaskReport, Thumbnail); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("Thumbnail", ex.Message); await LoadListsAsync(); return Page(); }
        if (outcome == SaveOutcome.PendingApproval)
        {
            TempData["Msg"] = ApprovalService.SubmittedMessage;
            return RedirectToPage("Index");
        }
        return RedirectToPage("Details", new { id = TaskReport.Id });
    }

    private async Task LoadListsAsync()
    {
        ViewData["Categories"] = await _db.TaskReports.Select(r => r.Category).Distinct().OrderBy(c => c).ToListAsync();
        ViewData["Projects"] = await _db.Projects.OrderBy(p => p.Name).ToListAsync();
        ViewData["Users"] = await _db.Users.OrderBy(u => u.DisplayName).ToListAsync();
    }
}
