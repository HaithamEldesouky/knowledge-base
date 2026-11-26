using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.TaskReports;

public class EditModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly HtmlSanitizerService _san;
    private readonly ContentService _content;
    public EditModel(AppDbContext db, IUserContext user, HtmlSanitizerService san, ContentService content)
    {
        _db = db; _user = user; _san = san; _content = content;
    }

    [BindProperty] public TaskReport TaskReport { get; set; } = default!;
    [BindProperty] public IFormFile? Thumbnail { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        var report = await _db.TaskReports.FindAsync(id);
        if (report is null) return NotFound();
        TaskReport = report;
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

        var existing = await _db.TaskReports.FindAsync(TaskReport.Id);
        if (existing is null) return NotFound();

        SaveOutcome outcome;
        try { outcome = await _content.UpdateAsync("TaskReport", existing, CopyFields, Thumbnail); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("Thumbnail", ex.Message); await LoadListsAsync(); return Page(); }
        if (outcome == SaveOutcome.PendingApproval) TempData["Msg"] = ApprovalService.SubmittedMessage;
        return RedirectToPage("Details", new { id = existing.Id });
    }

    private void CopyFields(TaskReport existing)
    {
        existing.Title = TaskReport.Title;
        existing.Category = TaskReport.Category;
        existing.OwnerUsername = TaskReport.OwnerUsername;
        existing.Summary = TaskReport.Summary;
        existing.Tags = TaskReport.Tags;
        existing.ContentHtml = _san.Sanitize(TaskReport.ContentHtml);
        existing.ProjectId = TaskReport.ProjectId;
        existing.IsPublished = TaskReport.IsPublished;
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!_user.CanDelete) return RedirectToPage("/AccessDenied");
        var report = await _db.TaskReports.FindAsync(id);
        if (report is not null && await _content.DeleteAsync("TaskReport", report) == SaveOutcome.PendingApproval)
            TempData["Msg"] = ApprovalService.SubmittedDeleteMessage;
        return RedirectToPage("Index");
    }

    private async Task LoadListsAsync()
    {
        ViewData["Categories"] = await _db.TaskReports.Select(r => r.Category).Distinct().OrderBy(c => c).ToListAsync();
        ViewData["Projects"] = await _db.Projects.OrderBy(p => p.Name).ToListAsync();
        ViewData["Users"] = await _db.Users.OrderBy(u => u.DisplayName).ToListAsync();
    }
}
