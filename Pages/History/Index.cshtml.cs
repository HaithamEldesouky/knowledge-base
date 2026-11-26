using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.History;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly RevisionService _revisions;
    private readonly IUserContext _user;
    private readonly ContentService _content;
    private readonly ActivityService _activity;
    private readonly FeaturedVideoService _video;
    public IndexModel(AppDbContext db, RevisionService revisions, IUserContext user, ContentService content,
        ActivityService activity, FeaturedVideoService video)
    {
        _db = db; _revisions = revisions; _user = user; _content = content; _activity = activity; _video = video;
    }

    public string EntityType { get; set; } = "";
    public int EntityId { get; set; }
    public string EntityTitle { get; set; } = "";
    public List<ItemVersion> Versions { get; set; } = new();
    public bool CanEdit => _user.CanWrite;
    public bool CanDeleteVersion => _user.IsAdmin;

    /// <summary>Solutions and Scripts show a past version read-only on their Details page.</summary>
    public bool CanView => EntityType is "Solution" or "Script";

    private static readonly string[] Valid = { "Project", "Solution", "Script", "TaskReport", "Request" };

    private async Task<object?> LoadEntityAsync(string type, int id) => type switch
    {
        "Project" => await _db.Projects.FindAsync(id),
        "Solution" => await _db.Solutions.FindAsync(id),
        "Script" => await _db.Scripts.FindAsync(id),
        "TaskReport" => await _db.TaskReports.FindAsync(id),
        "Request" => await _db.Requests.FindAsync(id),
        _ => null
    };

    /// <summary>The revision, only if it is a version of this item — a posted id alone could name another item's.</summary>
    private Task<Revision?> FindRevisionAsync(string type, int id, int revisionId)
        => _db.Revisions.FirstOrDefaultAsync(r => r.Id == revisionId && r.EntityType == type && r.EntityId == id);

    public async Task<IActionResult> OnGetAsync(string type, int id)
    {
        if (!Valid.Contains(type)) return NotFound();
        var entity = await LoadEntityAsync(type, id);
        if (entity is null) return NotFound();

        EntityType = type;
        EntityId = id;
        EntityTitle = RevisionService.TitleOf(entity);
        Versions = await _revisions.VersionsAsync(type, (IContentItem)entity);
        return Page();
    }

    public async Task<IActionResult> OnPostRestoreAsync(string type, int id, int revisionId)
    {
        if (!_user.CanWrite) return RedirectToPage("/AccessDenied");
        if (!Valid.Contains(type)) return NotFound();

        var entity = await LoadEntityAsync(type, id);
        var revision = await FindRevisionAsync(type, id, revisionId);
        if (entity is null || revision is null) return NotFound();

        var outcome = await _content.UpdateAsync(type, (IContentItem)entity,
            e =>
            {
                _revisions.Apply(type, e, revision.SnapshotJson);
                // A restored video brings its own captions; the transcript follows them.
                if (e is IFeaturedVideo v) _video.Prepare(v);
            }, null);
        if (outcome == SaveOutcome.PendingApproval) TempData["Msg"] = ApprovalService.SubmittedMessage;

        return RedirectToPage($"/{type}s/Details", new { id });
    }

    /// <summary>Remove one past version. Admin-only and direct — history is not content, so
    /// this skips approval.</summary>
    public async Task<IActionResult> OnPostDeleteAsync(string type, int id, int revisionId)
    {
        if (!_user.IsAdmin) return RedirectToPage("/AccessDenied");

        var revision = await FindRevisionAsync(type, id, revisionId);
        if (revision is null) return NotFound();

        _db.Revisions.Remove(revision);
        await _db.SaveChangesAsync();
        await _activity.LogAsync("Deleted", "Revision", revision.Id, $"{revision.Title} ({type} #{id})");

        TempData["Msg"] = "Version deleted.";
        return RedirectToPage(new { type, id });
    }
}
