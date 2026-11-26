using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Requests;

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

    [BindProperty] public Request QueueItem { get; set; } = default!;
    [BindProperty] public IFormFile? Thumbnail { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        var request = await _db.Requests.FindAsync(id);
        if (request is null) return NotFound();
        QueueItem = request;
        await LoadListsAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        if (!ModelState.IsValid) { await LoadListsAsync(); return Page(); }

        var existing = await _db.Requests.FindAsync(QueueItem.Id);
        if (existing is null) return NotFound();

        SaveOutcome outcome;
        try { outcome = await _content.UpdateAsync("Request", existing, CopyFields, Thumbnail); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("Thumbnail", ex.Message); await LoadListsAsync(); return Page(); }
        if (outcome == SaveOutcome.PendingApproval) TempData["Msg"] = ApprovalService.SubmittedMessage;
        return RedirectToPage("Details", new { id = existing.Id });
    }

    private void CopyFields(Request existing)
    {
        existing.Title = QueueItem.Title;
        existing.Category = QueueItem.Category;
        existing.Handling = QueueItem.Handling;
        // TemplateName is no longer on the form (the template is written in the body); leave the stored value alone.
        existing.Summary = QueueItem.Summary;
        existing.Tags = QueueItem.Tags;
        existing.ContentHtml = _san.Sanitize(QueueItem.ContentHtml);
        existing.IsPublished = QueueItem.IsPublished;
        existing.IsPinned = QueueItem.IsPinned;
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!_user.CanDelete) return RedirectToPage("/AccessDenied");
        var request = await _db.Requests.FindAsync(id);
        if (request is not null && await _content.DeleteAsync("Request", request) == SaveOutcome.PendingApproval)
            TempData["Msg"] = ApprovalService.SubmittedDeleteMessage;
        return RedirectToPage("Index");
    }

    private async Task LoadListsAsync()
    {
        ViewData["Categories"] = await _db.Requests.Select(r => r.Category).Distinct().OrderBy(c => c).ToListAsync();
    }
}
