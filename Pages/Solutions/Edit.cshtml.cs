using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Solutions;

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

    [BindProperty] public Solution Solution { get; set; } = default!;
    [BindProperty] public IFormFile? Thumbnail { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        var solution = await _db.Solutions.FindAsync(id);
        if (solution is null) return NotFound();
        Solution = solution;
        await LoadListsAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        if (!ModelState.IsValid) { await LoadListsAsync(); return Page(); }

        var existing = await _db.Solutions.FindAsync(Solution.Id);
        if (existing is null) return NotFound();

        SaveOutcome outcome;
        try { outcome = await _content.UpdateAsync("Solution", existing, CopyFields, Thumbnail); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("Thumbnail", ex.Message); await LoadListsAsync(); return Page(); }
        if (outcome == SaveOutcome.PendingApproval) TempData["Msg"] = ApprovalService.SubmittedMessage;
        return RedirectToPage("Details", new { id = existing.Id });
    }

    private void CopyFields(Solution existing)
    {
        existing.Title = Solution.Title;
        existing.Category = Solution.Category;
        existing.Summary = Solution.Summary;
        existing.Tags = Solution.Tags;
        existing.TicketCount = Solution.TicketCount;
        existing.ContentHtml = _san.Sanitize(Solution.ContentHtml);
        existing.ProjectId = Solution.ProjectId;
        existing.IsPublished = Solution.IsPublished;
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!_user.CanDelete) return RedirectToPage("/AccessDenied");
        var solution = await _db.Solutions.FindAsync(id);
        if (solution is not null && await _content.DeleteAsync("Solution", solution) == SaveOutcome.PendingApproval)
            TempData["Msg"] = ApprovalService.SubmittedDeleteMessage;
        return RedirectToPage("Index");
    }

    private async Task LoadListsAsync()
    {
        ViewData["Categories"] = await _db.Solutions.Select(s => s.Category).Distinct().OrderBy(c => c).ToListAsync();
        ViewData["Projects"] = await _db.Projects.OrderBy(p => p.Name).ToListAsync();
    }
}
