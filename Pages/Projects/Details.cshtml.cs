using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Projects;

public class DetailsModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly ContentService _content;
    private readonly RevisionService _revisions;
    private readonly FeaturedVideoService _video;
    public DetailsModel(AppDbContext db, IUserContext user, ContentService content, RevisionService revisions, FeaturedVideoService video)
    {
        _db = db; _user = user; _content = content; _revisions = revisions; _video = video;
    }

    public Project Project { get; set; } = default!;
    public List<Solution> RelatedSolutions { get; set; } = new();
    public List<Script> RelatedScripts { get; set; } = new();
    public List<Attachment> Attachments { get; set; } = new();
    public bool CanEdit { get; set; }
    public string? OwnerName { get; set; }
    public List<string> EditorNames { get; set; } = new();
    public bool IsFavorite { get; set; }
    public List<Comment> Comments { get; set; } = new();

    /// <summary>An edit to this item is waiting for an admin — shows the "Pending approval" badge.</summary>
    public bool HasPendingChange { get; set; }

    /// <summary>Every version, newest first, and the one on screen (a past one is read-only).</summary>
    public List<ItemVersion> Versions { get; set; } = new();
    public ItemVersion ShownVersion { get; set; } = default!;

    public async Task<IActionResult> OnGetAsync(int id, int? version)
    {
        await _content.BumpViewCountAsync<Project>(id);

        var project = await _db.Projects.AsNoTracking().Include(p => p.Editors).FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return NotFound();
        Project = project;

        if (await _revisions.ShowVersionAsync("Project", project, version) is not { } versions) return NotFound();
        (Versions, ShownVersion) = versions;
        // A past version brings its own captions (the transcript isn't versioned, so read it from them).
        if (!ShownVersion.IsCurrent) project.VideoTranscript = _video.TranscriptFor(project.VideoCaptionsUrl);
        CanEdit = ProjectAccess.CanEdit(project, _user) && ShownVersion.IsCurrent;
        OwnerName = await OwnerRef.DisplayAsync(_db, project.OwnerUsername);
        if (project.Editors.Count > 0)
        {
            var unames = project.Editors.Select(e => e.Username).ToList();
            EditorNames = await _db.Users.Where(u => unames.Contains(u.Username))
                .OrderBy(u => u.DisplayName).Select(u => u.DisplayName).ToListAsync();
        }

        RelatedSolutions = await _db.Solutions.Where(s => s.ProjectId == id).OrderBy(s => s.Title).ToListAsync();
        RelatedScripts = await _db.Scripts.Where(s => s.ProjectId == id).OrderBy(s => s.Title).ToListAsync();
        (Attachments, IsFavorite, Comments, HasPendingChange) = await _content.LoadPanelsAsync("Project", id);
        return Page();
    }
}
