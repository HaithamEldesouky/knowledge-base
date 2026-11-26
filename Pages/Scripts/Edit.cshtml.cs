using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Scripts;

public class EditModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly ContentService _content;
    public EditModel(AppDbContext db, IUserContext user, ContentService content) { _db = db; _user = user; _content = content; }

    [BindProperty] public Script Script { get; set; } = default!;
    [BindProperty] public IFormFile? Thumbnail { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        var script = await _db.Scripts.FindAsync(id);
        if (script is null) return NotFound();
        Script = script;
        await LoadListsAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        if (!ModelState.IsValid) { await LoadListsAsync(); return Page(); }

        var existing = await _db.Scripts.FindAsync(Script.Id);
        if (existing is null) return NotFound();

        SaveOutcome outcome;
        try { outcome = await _content.UpdateAsync("Script", existing, CopyFields, Thumbnail); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("Thumbnail", ex.Message); await LoadListsAsync(); return Page(); }
        if (outcome == SaveOutcome.PendingApproval) TempData["Msg"] = ApprovalService.SubmittedMessage;
        return RedirectToPage("Details", new { id = existing.Id });
    }

    private void CopyFields(Script existing)
    {
        existing.Title = Script.Title;
        existing.Description = Script.Description;
        existing.Language = Script.Language;
        existing.Code = Script.Code;
        existing.Tags = Script.Tags;
        existing.SolutionId = Script.SolutionId;
        existing.ProjectId = Script.ProjectId;
        existing.RunAsAdmin = Script.RunAsAdmin;
        existing.IsPublished = Script.IsPublished;
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!_user.CanDelete) return RedirectToPage("/AccessDenied");
        var script = await _db.Scripts.FindAsync(id);
        if (script is not null && await _content.DeleteAsync("Script", script) == SaveOutcome.PendingApproval)
            TempData["Msg"] = ApprovalService.SubmittedDeleteMessage;
        return RedirectToPage("Index");
    }

    private async Task LoadListsAsync()
    {
        ViewData["Solutions"] = await _db.Solutions.OrderBy(s => s.Category).ThenBy(s => s.Title).ToListAsync();
        ViewData["Projects"] = await _db.Projects.OrderBy(p => p.Name).ToListAsync();
    }
}
