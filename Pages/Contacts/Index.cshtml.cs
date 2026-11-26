using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Contacts;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly ActivityService _activity;
    public IndexModel(AppDbContext db, IUserContext user, ActivityService activity)
    {
        _db = db; _user = user; _activity = activity;
    }

    public IList<Contact> Contacts { get; set; } = new List<Contact>();
    public IList<string> Categories { get; set; } = new List<string>();
    public string? Q { get; set; }
    public string? Category { get; set; }
    public bool CanEdit => _user.CanWrite;

    [BindProperty] public Contact Input { get; set; } = new();

    public async Task OnGetAsync(string? q, string? category)
    {
        await LoadAsync(q, category);
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");

        // Keep it forgiving: trim, require the two essential fields.
        Input.ServiceName = (Input.ServiceName ?? "").Trim();
        Input.Owners = (Input.Owners ?? "").Trim();
        Input.Url = string.IsNullOrWhiteSpace(Input.Url) ? null : Input.Url.Trim();
        Input.Category = string.IsNullOrWhiteSpace(Input.Category) ? null : Input.Category.Trim();
        Input.Notes = string.IsNullOrWhiteSpace(Input.Notes) ? null : Input.Notes.Trim();

        if (Input.ServiceName.Length == 0 || Input.Owners.Length == 0)
            return RedirectToPage(); // nothing to save

        if (Input.Id == 0)
        {
            Input.CreatedBy = Input.UpdatedBy = _user.Name;
            Input.CreatedAt = Input.UpdatedAt = DateTime.UtcNow;
            _db.Contacts.Add(Input);
            await _db.SaveChangesAsync();
            await _activity.LogAsync("Created", "Contact", Input.Id, Input.ServiceName);
        }
        else
        {
            var existing = await _db.Contacts.FindAsync(Input.Id);
            if (existing is null) return NotFound();
            existing.ServiceName = Input.ServiceName;
            existing.Url = Input.Url;
            existing.Owners = Input.Owners;
            existing.Category = Input.Category;
            existing.Notes = Input.Notes;
            existing.UpdatedBy = _user.Name;
            existing.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await _activity.LogAsync("Updated", "Contact", existing.Id, existing.ServiceName);
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!_user.CanDelete) return RedirectToPage("/AccessDenied");
        var c = await _db.Contacts.FindAsync(id);
        if (c is not null)
        {
            var name = c.ServiceName;
            _db.Contacts.Remove(c);
            await _db.SaveChangesAsync();
            await _activity.LogAsync("Deleted", "Contact", id, name);
        }
        return RedirectToPage();
    }

    private async Task LoadAsync(string? q, string? category)
    {
        Q = q;
        Category = category;
        Categories = await _db.Contacts.Where(c => c.Category != null && c.Category != "")
            .Select(c => c.Category!).Distinct().OrderBy(c => c).ToListAsync();

        var query = _db.Contacts.AsQueryable();
        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(c => c.Category == category);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToLower();
            query = query.Where(c => c.ServiceName.ToLower().Contains(t)
                || c.Owners.ToLower().Contains(t)
                || (c.Url != null && c.Url.ToLower().Contains(t))
                || (c.Notes != null && c.Notes.ToLower().Contains(t)));
        }
        Contacts = await query.OrderBy(c => c.ServiceName).ToListAsync();
    }
}
