using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Solutions;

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

    [BindProperty] public Solution Solution { get; set; } = new();
    [BindProperty] public IFormFile? Thumbnail { get; set; }

    public async Task<IActionResult> OnGetAsync(int? projectId)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        if (projectId is not null) Solution.ProjectId = projectId;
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
        try { ImportNotes = await _transfer.ImportIntoAsync("Solution", Solution, importFile); }
        catch (InvalidOperationException ex) { ModelState.AddModelError(string.Empty, ex.Message); }
        await LoadListsAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        if (!ModelState.IsValid) { await LoadListsAsync(); return Page(); }

        Solution.ContentHtml = _san.Sanitize(Solution.ContentHtml);
        SaveOutcome outcome;
        try { outcome = await _content.CreateAsync("Solution", Solution, Thumbnail); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("Thumbnail", ex.Message); await LoadListsAsync(); return Page(); }
        if (outcome == SaveOutcome.PendingApproval)
        {
            TempData["Msg"] = ApprovalService.SubmittedMessage;
            return RedirectToPage("Index");
        }
        return RedirectToPage("Details", new { id = Solution.Id });
    }

    private async Task LoadListsAsync()
    {
        ViewData["Categories"] = await _db.Solutions.Select(s => s.Category).Distinct().OrderBy(c => c).ToListAsync();
        ViewData["Projects"] = await _db.Projects.OrderBy(p => p.Name).ToListAsync();
    }
}
