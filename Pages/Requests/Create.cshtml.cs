using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Requests;

public class CreateModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly HtmlSanitizerService _san;
    private readonly ContentService _content;
    public CreateModel(AppDbContext db, IUserContext user, HtmlSanitizerService san, ContentService content)
    {
        _db = db; _user = user; _san = san; _content = content;
    }

    [BindProperty] public Request QueueItem { get; set; } = new();
    [BindProperty] public IFormFile? Thumbnail { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        await LoadListsAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        if (!ModelState.IsValid) { await LoadListsAsync(); return Page(); }

        QueueItem.ContentHtml = _san.Sanitize(QueueItem.ContentHtml);
        SaveOutcome outcome;
        try { outcome = await _content.CreateAsync("Request", QueueItem, Thumbnail); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("Thumbnail", ex.Message); await LoadListsAsync(); return Page(); }
        if (outcome == SaveOutcome.PendingApproval)
        {
            TempData["Msg"] = ApprovalService.SubmittedMessage;
            return RedirectToPage("Index");
        }
        return RedirectToPage("Details", new { id = QueueItem.Id });
    }

    private async Task LoadListsAsync()
    {
        ViewData["Categories"] = await _db.Requests.Select(r => r.Category).Distinct().OrderBy(c => c).ToListAsync();
    }
}
