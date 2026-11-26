using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.TaskReports;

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

    public TaskReport TaskReport { get; set; } = default!;
    public List<Attachment> Attachments { get; set; } = new();
    public bool CanEdit => _user.CanWrite && ShownVersion.IsCurrent;
    public string OwnerName { get; set; } = OwnerRef.NA;
    public bool IsFavorite { get; set; }
    public List<Comment> Comments { get; set; } = new();

    /// <summary>An edit to this item is waiting for an admin — shows the "Pending approval" badge.</summary>
    public bool HasPendingChange { get; set; }

    /// <summary>Every version, newest first, and the one on screen (a past one is read-only).</summary>
    public List<ItemVersion> Versions { get; set; } = new();
    public ItemVersion ShownVersion { get; set; } = default!;

    public async Task<IActionResult> OnGetAsync(int id, int? version)
    {
        await _content.BumpViewCountAsync<TaskReport>(id);

        var report = await _db.TaskReports.AsNoTracking().Include(r => r.Project).FirstOrDefaultAsync(r => r.Id == id);
        if (report is null) return NotFound();
        TaskReport = report;
        OwnerName = await OwnerRef.DisplayAsync(_db, report.OwnerUsername);

        if (await _revisions.ShowVersionAsync("TaskReport", report, version) is not { } versions) return NotFound();
        (Versions, ShownVersion) = versions;

        (Attachments, IsFavorite, Comments, HasPendingChange) = await _content.LoadPanelsAsync("TaskReport", id);
        return Page();
    }
}
