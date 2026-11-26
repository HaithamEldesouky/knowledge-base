using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Scripts;

public class DetailsModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly ContentService _content;
    private readonly RevisionService _revisions;
    public DetailsModel(AppDbContext db, IUserContext user, ContentService content, RevisionService revisions)
    {
        _db = db; _user = user; _content = content; _revisions = revisions;
    }

    public Script Script { get; set; } = default!;
    public List<Attachment> Attachments { get; set; } = new();
    public bool CanEdit => _user.CanWrite && ShownVersion.IsCurrent;
    public bool IsFavorite { get; set; }
    public List<Comment> Comments { get; set; } = new();

    /// <summary>An edit to this item is waiting for an admin — shows the "Pending approval" badge.</summary>
    public bool HasPendingChange { get; set; }

    /// <summary>Every version, newest first, and the one on screen (a past one is read-only).</summary>
    public List<ItemVersion> Versions { get; set; } = new();
    public ItemVersion ShownVersion { get; set; } = default!;

    public async Task<IActionResult> OnGetAsync(int id, int? version)
    {
        await _content.BumpViewCountAsync<Script>(id);

        var script = await _db.Scripts
            .AsNoTracking()
            .Include(s => s.Solution)
            .Include(s => s.Project)
            .FirstOrDefaultAsync(s => s.Id == id);
        if (script is null) return NotFound();
        Script = script;

        if (await _revisions.ShowVersionAsync("Script", script, version) is not { } versions) return NotFound();
        (Versions, ShownVersion) = versions;

        (Attachments, IsFavorite, Comments, HasPendingChange) = await _content.LoadPanelsAsync("Script", id);
        return Page();
    }
}
