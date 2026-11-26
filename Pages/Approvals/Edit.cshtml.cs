using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Approvals;

/// <summary>
/// Edit then approve: one pending content change shown in its type's normal form, pre-filled
/// with what was submitted. Saving sanitises and validates like the type's Edit page, then
/// approves the corrected version through <see cref="ApprovalService.ApproveEditedAsync"/>.
/// Only the change's card Approver gets here. Ownership and a project's editor list are shown
/// read-only, as they are to a project's allowed editor; the thumbnail, a project's featured
/// video and the Published flag are kept as submitted (an approved draft stays a draft; anything else goes live).
/// </summary>
public class EditModel : PageModel
{
    private readonly ApprovalService _approvals;
    private readonly AppDbContext _db;
    private readonly HtmlSanitizerService _san;
    public EditModel(ApprovalService approvals, AppDbContext db, HtmlSanitizerService san)
    {
        _approvals = approvals; _db = db; _san = san;
    }

    public PendingChange Change { get; set; } = default!;
    public IContentItem Item { get; set; } = default!;

    /// <summary>The form's field prefix — the name the type's own Edit page binds under.</summary>
    public string Prefix => Change.ChangeType == "Request" ? "QueueItem" : Change.ChangeType;

    /// <summary>The type's shared Create/Edit form partial.</summary>
    public string FormPartial => $"/Pages/{Change.ChangeType}s/_{Change.ChangeType}Form.cshtml";

    /// <summary>Shown when the change's item was deleted after it was submitted.</summary>
    public const string ItemGoneMessage = "The item this change belongs to no longer exists.";

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (await _approvals.EditableAsync(id) is not { } editable) return RedirectToPage("/AccessDenied");
        if (editable.item is null) { TempData["Err"] = ItemGoneMessage; return RedirectToPage("Index"); }
        (Change, Item) = (editable.change, editable.item);
        await LoadListsAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        if (await _approvals.EditableAsync(id) is not { } editable) return RedirectToPage("/AccessDenied");
        if (editable.item is null) { TempData["Err"] = ItemGoneMessage; return RedirectToPage("Index"); }
        (Change, Item) = (editable.change, editable.item);

        // Bind only the fields an approver may correct; anything else posted (owner, editors,
        // thumbnail URL) is ignored and the submitted value stands.
        var editableFields = ApprovalService.EditableFields[Change.ChangeType];
        var values = await CompositeValueProvider.CreateAsync(PageContext, PageContext.ValueProviderFactories);
        await TryUpdateModelAsync(Item, Item.GetType(), Prefix, values,
            m => m.PropertyName is { } name && editableFields.Contains(name));
        // The owner is read-only here, so it isn't posted; the submitted one stands.
        if (Item is Project or TaskReport) ModelState.Remove($"{Prefix}.OwnerUsername");
        if (!ModelState.IsValid) { await LoadListsAsync(); return Page(); }

        Sanitize(Item);
        // The featured video isn't editable here (see EditableFields), so the submitted one stands.
        var (ok, error) = await _approvals.ApproveEditedAsync(id, Item);
        if (ok) TempData["Msg"] = "Change edited and approved.";
        else TempData["Err"] = error;
        return RedirectToPage("Index");
    }

    /// <summary>Every rich-text field is named <c>…Html</c>; each is sanitised as the type's
    /// Edit page does.</summary>
    private void Sanitize(IContentItem item)
    {
        foreach (var p in item.GetType().GetProperties())
            if (p.PropertyType == typeof(string) && p.Name.EndsWith("Html", StringComparison.Ordinal) && p.CanWrite)
                p.SetValue(item, _san.Sanitize((string?)p.GetValue(item)));
    }

    /// <summary>The dropdown data each type's form reads, as its Edit page loads it.</summary>
    private async Task LoadListsAsync()
    {
        // Tells the form partials to hide the thumbnail upload, the featured-video editor and the
        // Published toggle, and show the owner read-only.
        ViewData["ApprovalEdit"] = true;
        switch (Item)
        {
            case Project:
                ViewData["Users"] = await _db.Users.Where(u => u.CanWrite).OrderBy(u => u.DisplayName).ToListAsync();
                ViewData["CanManage"] = false;
                break;
            case Solution:
                ViewData["Categories"] = await _db.Solutions.Select(s => s.Category).Distinct().OrderBy(c => c).ToListAsync();
                ViewData["Projects"] = await _db.Projects.OrderBy(p => p.Name).ToListAsync();
                break;
            case Script:
                ViewData["Solutions"] = await _db.Solutions.OrderBy(s => s.Category).ThenBy(s => s.Title).ToListAsync();
                ViewData["Projects"] = await _db.Projects.OrderBy(p => p.Name).ToListAsync();
                break;
            case TaskReport:
                ViewData["Categories"] = await _db.TaskReports.Select(r => r.Category).Distinct().OrderBy(c => c).ToListAsync();
                ViewData["Projects"] = await _db.Projects.OrderBy(p => p.Name).ToListAsync();
                ViewData["Users"] = await _db.Users.OrderBy(u => u.DisplayName).ToListAsync();
                break;
            case ITKnowledgeBase.Models.Request:   // qualified: Request alone is PageModel.Request
                ViewData["Categories"] = await _db.Requests.Select(r => r.Category).Distinct().OrderBy(c => c).ToListAsync();
                break;
        }
    }
}
