using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>The newcomer "Get started" roadmap: admin/mentor-defined steps (saved directly, no
/// approval) + each user's completion. The step list comes from <see cref="RoadmapPlan"/>, which
/// resolves the shared template against one newcomer's tailored copy; this service owns the
/// writes — editing the template, tailoring it for a newcomer, and ticking steps off.</summary>
public sealed class RoadmapService
{
    private readonly AppDbContext _db;
    private readonly FileStorageService _storage;
    private readonly MentorService _mentors;
    private readonly RoadmapPlan _plan;
    public RoadmapService(AppDbContext db, FileStorageService storage, MentorService mentors, RoadmapPlan plan)
    {
        _db = db; _storage = storage; _mentors = mentors; _plan = plan;
    }

    /// <summary>The <c>Attachment.OwnerType</c> of a step's files. Not in ContentTypes.All.</summary>
    public const string OwnerType = "RoadmapItem";

    /// <summary>Who may add, edit and delete steps and their attachments: admins and mentors.</summary>
    public static bool CanManage(IUserContext user) => user.IsAdmin || user.IsMentor;

    /// <summary>The shared template — the steps every newcomer starts from.</summary>
    public Task<List<RoadmapItem>> GetItemsAsync(bool includeInactive = false, CancellationToken ct = default) =>
        _plan.TemplateAsync(includeInactive, ct);

    /// <summary>One newcomer's checklist: the template with their own tailoring applied.</summary>
    public Task<List<RoadmapItem>> GetItemsForAsync(string? username, bool includeInactive = false, CancellationToken ct = default) =>
        _plan.StepsAsync(username, includeInactive, ct);

    public Task<RoadmapItem?> GetAsync(int id, CancellationToken ct = default) =>
        _db.RoadmapItems.FirstOrDefaultAsync(i => i.Id == id, ct);

    /// <summary>May a step be opened while looking at <paramref name="target"/>'s roadmap? A template
    /// step is everyone's; a tailored one belongs to the newcomer it was written for.</summary>
    public static bool BelongsTo(RoadmapItem item, string? target) =>
        item.IsTemplate || string.Equals(item.NewcomerUsername, target, StringComparison.OrdinalIgnoreCase);

    /// <summary>The files attached to one step, by name (as on Details pages).</summary>
    public Task<List<Attachment>> AttachmentsAsync(int itemId, CancellationToken ct = default) =>
        _db.Attachments.Where(a => a.OwnerType == OwnerType && a.OwnerId == itemId)
            .OrderBy(a => a.FileName).ToListAsync(ct);

    /// <summary>The day this newcomer was paired with a mentor, which their deadlines count from; null when unpaired.</summary>
    public Task<DateTime?> PairedAtAsync(string username, CancellationToken ct = default) =>
        _plan.PairedAtAsync(username, ct);

    /// <summary>The steps this newcomer has ticked, limited to the ones on their roadmap.</summary>
    public Task<HashSet<int>> CompletedItemIdsAsync(string username, CancellationToken ct = default) =>
        _plan.DoneAsync(username, ct);

    /// <summary>Tick / untick one step for a newcomer (presence of a row = completed). Ticking tells
    /// the newcomer's mentor, if they have one; unticking tells nobody. <paramref name="actor"/> is
    /// who pressed the tick — their own mentor stays silent when it was the mentor.</summary>
    public async Task ToggleAsync(string username, int itemId, string? actor = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username)) return;
        var existing = await _db.RoadmapProgress.FirstOrDefaultAsync(p => p.Username == username && p.RoadmapItemId == itemId, ct);
        if (existing is not null)
        {
            _db.RoadmapProgress.Remove(existing);
            await _db.SaveChangesAsync(ct);
        }
        else if ((await _plan.StepsAsync(username, ct: ct)).Any(i => i.Id == itemId))
        {
            _db.RoadmapProgress.Add(new RoadmapProgress { Username = username, RoadmapItemId = itemId });
            await _db.SaveChangesAsync(ct);
            await _mentors.StepCompletedAsync(username, itemId, actor, ct);
        }
    }

    // --- admin / mentor management ---

    /// <summary>Add or update a step. A new step with <see cref="RoadmapItem.NewcomerUsername"/> set
    /// belongs to that newcomer alone; without it, it joins the template everyone gets. The caller
    /// sanitises the body and runs <see cref="FeaturedVideoService.Prepare"/> first.</summary>
    public async Task SaveAsync(RoadmapItem input, CancellationToken ct = default)
    {
        if (input.Id == 0)
        {
            input.CreatedAt = DateTime.UtcNow;
            _db.RoadmapItems.Add(input);
        }
        else
        {
            var e = await _db.RoadmapItems.FindAsync(new object?[] { input.Id }, ct);
            if (e is null) return;
            e.Title = input.Title.Trim();
            e.Description = input.Description;
            e.ContentHtml = input.ContentHtml;
            e.VideoUrl = input.VideoUrl;
            e.VideoCaptionsUrl = input.VideoCaptionsUrl;
            e.VideoTranscript = input.VideoTranscript;
            e.VideoDurationSeconds = input.VideoDurationSeconds;
            e.Stage = input.Stage;
            e.SortOrder = input.SortOrder;
            e.DueOffsetDays = input.DueOffsetDays;
            e.IsActive = input.IsActive;
        }
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Give one newcomer their own copy of a template step, so it can be edited or hidden
    /// for them alone. Returns the copy — the existing one if their mentor already made it. Their
    /// tick moves across with it, so tailoring a step never costs a newcomer progress.</summary>
    public async Task<RoadmapItem> TailorAsync(int templateItemId, string username, bool hide = false, CancellationToken ct = default)
    {
        if (await _plan.OverrideAsync(templateItemId, username, ct) is { } existing)
        {
            if (existing.IsActive == hide) { existing.IsActive = !hide; await _db.SaveChangesAsync(ct); }
            return existing;
        }
        var template = await _db.RoadmapItems.FirstOrDefaultAsync(i => i.Id == templateItemId && i.NewcomerUsername == null, ct)
            ?? throw new InvalidOperationException("That step is not part of the shared template.");

        var copy = new RoadmapItem
        {
            Title = template.Title,
            Description = template.Description,
            ContentHtml = template.ContentHtml,
            VideoUrl = template.VideoUrl,
            VideoCaptionsUrl = template.VideoCaptionsUrl,
            VideoTranscript = template.VideoTranscript,
            VideoDurationSeconds = template.VideoDurationSeconds,
            Stage = template.Stage,
            SortOrder = template.SortOrder,
            DueOffsetDays = template.DueOffsetDays,
            IsActive = !hide,
            NewcomerUsername = username,
            TemplateItemId = template.Id,
            CreatedAt = DateTime.UtcNow
        };
        _db.RoadmapItems.Add(copy);
        await _db.SaveChangesAsync(ct);
        await MoveTickAsync(username, template.Id, copy.Id, ct);
        return copy;
    }

    /// <summary>Drop one newcomer's copy of a template step: they go back to the shared version,
    /// keeping their tick. Their own extra steps are deleted instead, by <see cref="DeleteAsync"/>.</summary>
    public async Task ResetToTemplateAsync(int templateItemId, string username, CancellationToken ct = default)
    {
        var own = await _plan.OverrideAsync(templateItemId, username, ct);
        if (own is null) return;
        await MoveTickAsync(username, own.Id, templateItemId, ct);
        await DeleteAsync(own.Id, ct);
    }

    /// <summary>Delete a step. Deleting a template step takes every newcomer's copy of it with it;
    /// a step's files and everyone's ticks go too — nothing else can reach them.</summary>
    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        var e = await _db.RoadmapItems.FindAsync(new object?[] { id }, ct);
        if (e is null) return;
        var ids = new List<int> { id };
        if (e.IsTemplate)
            ids.AddRange(await _db.RoadmapItems.Where(i => i.TemplateItemId == id).Select(i => i.Id).ToListAsync(ct));

        _db.RoadmapProgress.RemoveRange(_db.RoadmapProgress.Where(p => ids.Contains(p.RoadmapItemId)));
        var files = await _db.Attachments.Where(a => a.OwnerType == OwnerType && ids.Contains(a.OwnerId)).ToListAsync(ct);
        _db.Attachments.RemoveRange(files);
        _db.RoadmapItems.RemoveRange(await _db.RoadmapItems.Where(i => ids.Contains(i.Id)).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
        foreach (var f in files)
        {
            var local = _storage.LocalPath(f.Url);
            try { if (File.Exists(local)) File.Delete(local); } catch { /* ignore */ }
        }
    }

    /// <summary>Forget one person's roadmap entirely: their ticks and the steps written for them
    /// alone. Called when their account is deleted; the shared template is untouched.</summary>
    public async Task ForgetUserAsync(string username, CancellationToken ct = default)
    {
        _db.RoadmapProgress.RemoveRange(_db.RoadmapProgress.Where(p => p.Username == username));
        await _db.SaveChangesAsync(ct);
        foreach (var id in await _db.RoadmapItems.Where(i => i.NewcomerUsername == username).Select(i => i.Id).ToListAsync(ct))
            await DeleteAsync(id, ct);
    }

    /// <summary>Carry a newcomer's tick from one step row to another as their copy is made or dropped.</summary>
    private async Task MoveTickAsync(string username, int fromId, int toId, CancellationToken ct)
    {
        var tick = await _db.RoadmapProgress.FirstOrDefaultAsync(p => p.Username == username && p.RoadmapItemId == fromId, ct);
        if (tick is null || await _db.RoadmapProgress.AnyAsync(p => p.Username == username && p.RoadmapItemId == toId, ct)) return;
        tick.RoadmapItemId = toId;
        await _db.SaveChangesAsync(ct);
    }
}
