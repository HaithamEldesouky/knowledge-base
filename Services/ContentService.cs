using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>Attachments, favorite flag, comments and the approval badge shown on every Details page.</summary>
public record ContentPanels(List<Attachment> Attachments, bool IsFavorite, List<Comment> Comments, bool HasPendingChange);

/// <summary>What happened to a save: it went live, or it went to the approval queue.</summary>
public enum SaveOutcome
{
    Applied,
    PendingApproval
}

/// <summary>
/// The shared create / update / delete / view pipeline for content items (Project, Solution,
/// Script, TaskReport): thumbnail upload, audit stamps, revision snapshot, activity log and the
/// change-notification email. Page models keep their own access checks, validation,
/// sanitizing and field copy, and call this for everything else.
///
/// A non-admin's save never reaches the live row: it is recorded as a pending change for an
/// admin to approve (<see cref="ApprovalService"/>), and the caller is told so by the returned
/// <see cref="SaveOutcome"/>. Admins — the approvers — write directly. So does a card's named
/// Approver on that card (ADR 0007); <see cref="ApprovalService.RequiresApprovalAsync"/> decides.
/// </summary>
public class ContentService
{
    private readonly AppDbContext _db;
    private readonly FileStorageService _storage;
    private readonly RevisionService _revisions;
    private readonly IUserContext _user;
    private readonly ActivityService _activity;
    private readonly EmailService _email;
    private readonly ApprovalService _approvals;

    public ContentService(AppDbContext db, FileStorageService storage, RevisionService revisions,
        IUserContext user, ActivityService activity, EmailService email, ApprovalService approvals)
    {
        _db = db; _storage = storage; _revisions = revisions;
        _user = user; _activity = activity; _email = email; _approvals = approvals;
    }

    /// <summary>Save a new item, or submit it for approval when the caller isn't an admin.
    /// Throws <see cref="InvalidOperationException"/> (nothing saved) when the thumbnail is
    /// rejected.</summary>
    public Task<SaveOutcome> CreateAsync<T>(string type, T item, IFormFile? thumbnail, string? actor = null)
        where T : class, IContentItem
        => CreateAsync(type, (IContentItem)item, thumbnail, actor);

    /// <inheritdoc cref="CreateAsync{T}(string, T, IFormFile?, string?)"/>
    public async Task<SaveOutcome> CreateAsync(string type, IContentItem item, IFormFile? thumbnail, string? actor = null)
    {
        if (thumbnail is { Length: > 0 }) (item.ThumbnailUrl, _) = await _storage.SaveAsync(thumbnail);
        else if (item.ThumbnailUrl is { } carried && !FileStorageService.IsOwnThumbnail(carried)) item.ThumbnailUrl = null; // only an upload of ours or a built-in picture (an import's) may be carried in

        if (await _approvals.RequiresApprovalAsync(type))
        {
            await _approvals.SubmitAsync(type, "Create", type, 0, item.Title, ApprovalService.Snapshot(item));
            return SaveOutcome.PendingApproval;
        }

        var by = actor ?? _user.Name;
        item.CreatedAt = item.UpdatedAt = DateTime.UtcNow;
        item.CreatedBy = item.UpdatedBy = by;
        _db.Add(item);
        await _db.SaveChangesAsync();
        await _activity.LogAsync("Created", type, item.Id, item.Title, by);
        await _email.NotifyContentChangeAsync(type, item.Title, "created", by, ContentTypes.DetailsUrl(type, item.Id));
        return SaveOutcome.Applied;
    }

    /// <summary>Snapshot <paramref name="existing"/> as a revision, run <paramref name="apply"/>
    /// (the field copy), stamp and save — or, when the caller isn't an admin, run the field copy
    /// against a detached copy and submit the result for approval, leaving the live row alone.
    /// Throws <see cref="InvalidOperationException"/> (nothing saved) when the thumbnail is
    /// rejected.</summary>
    public Task<SaveOutcome> UpdateAsync<T>(string type, T existing, Action<T> apply, IFormFile? thumbnail, string? actor = null)
        where T : class, IContentItem
        => UpdateAsync(type, (IContentItem)existing, item => apply((T)item), thumbnail, actor);

    /// <inheritdoc cref="UpdateAsync{T}(string, T, Action{T}, IFormFile?, string?)"/>
    public async Task<SaveOutcome> UpdateAsync(string type, IContentItem existing, Action<IContentItem> apply,
        IFormFile? thumbnail, string? actor = null)
    {
        string? uploaded = null;
        if (thumbnail is { Length: > 0 }) (uploaded, _) = await _storage.SaveAsync(thumbnail);

        if (await _approvals.RequiresApprovalAsync(type))
        {
            var before = ApprovalService.Snapshot(existing);
            var proposed = ApprovalService.Clone(existing);
            apply(proposed);
            if (uploaded is not null) proposed.ThumbnailUrl = uploaded;
            await _approvals.SubmitAsync(type, "Update", type, existing.Id, proposed.Title,
                ApprovalService.Snapshot(proposed), before);
            return SaveOutcome.PendingApproval;
        }

        var by = actor ?? _user.Name;
        _revisions.Capture(type, existing.Id, existing, by);
        apply(existing);
        existing.UpdatedAt = DateTime.UtcNow;
        existing.UpdatedBy = by;
        if (uploaded is not null) existing.ThumbnailUrl = uploaded;
        await _db.SaveChangesAsync();
        await _activity.LogAsync("Updated", type, existing.Id, existing.Title, by);
        await _email.NotifyContentChangeAsync(type, existing.Title, "updated", by, ContentTypes.DetailsUrl(type, existing.Id));
        return SaveOutcome.Applied;
    }

    /// <summary>Remove an item, or submit the removal for approval when the caller isn't an admin.</summary>
    public Task<SaveOutcome> DeleteAsync<T>(string type, T entity, string? actor = null) where T : class, IContentItem
        => DeleteAsync(type, (IContentItem)entity, actor);

    /// <inheritdoc cref="DeleteAsync{T}(string, T, string?)"/>
    public async Task<SaveOutcome> DeleteAsync(string type, IContentItem entity, string? actor = null)
    {
        var (id, title) = (entity.Id, entity.Title);

        if (await _approvals.RequiresApprovalAsync(type))
        {
            await _approvals.SubmitAsync(type, "Delete", type, id, title, ApprovalService.Snapshot(entity));
            return SaveOutcome.PendingApproval;
        }

        await RemoveWithDependentsAsync(type, entity);
        // Nothing queued against the item can be applied once it is gone, so the queue is cleared
        // for it rather than left for someone to reject change by change.
        await _approvals.CloseForDeletedItemAsync(type, id, title: title);
        await _activity.LogAsync("Deleted", type, id, title, actor ?? _user.Name);
        return SaveOutcome.Applied;
    }

    /// <summary>Remove an item and everything that hangs off it, with no approval and no
    /// activity row: <see cref="DeleteAsync(string, IContentItem, string?)"/> adds those, and the
    /// v1 API, which is exempt from approval, audits its own writes.</summary>
    public async Task RemoveWithDependentsAsync(string type, IContentItem entity)
    {
        var id = entity.Id;

        // What hangs off the item goes with it: its links (either end), attachments, notes,
        // favourites and list entries. Attachment files are removed once the rows are gone, so
        // their /media URLs stop serving.
        var attachments = await _db.Attachments.Where(a => a.OwnerType == type && a.OwnerId == id).ToListAsync();
        _db.Attachments.RemoveRange(attachments);
        _db.Links.RemoveRange(await _db.Links
            .Where(l => (l.FromType == type && l.FromId == id) || (l.ToType == type && l.ToId == id)).ToListAsync());
        _db.Comments.RemoveRange(await _db.Comments.Where(c => c.ItemType == type && c.ItemId == id).ToListAsync());
        _db.Favorites.RemoveRange(await _db.Favorites.Where(f => f.ItemType == type && f.ItemId == id).ToListAsync());
        _db.UserListItems.RemoveRange(await _db.UserListItems.Where(li => li.ItemType == type && li.ItemId == id).ToListAsync());
        _db.Remove(entity);
        await _db.SaveChangesAsync();
        foreach (var a in attachments) _storage.Delete(a.Url);
    }

    /// <summary>Atomic view-count increment.</summary>
    public Task BumpViewCountAsync<T>(int id) where T : class, IContentItem
        => _db.Set<T>().Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ViewCount, x => x.ViewCount + 1));

    public async Task<ContentPanels> LoadPanelsAsync(string type, int id)
    {
        var attachments = await _db.Attachments
            .Where(a => a.OwnerType == type && a.OwnerId == id)
            .OrderBy(a => a.FileName).ToListAsync();
        var isFavorite = await _db.Favorites.AnyAsync(f => f.Username == _user.Username && f.ItemType == type && f.ItemId == id);
        var comments = await _db.Comments.Where(c => c.ItemType == type && c.ItemId == id).OrderBy(c => c.CreatedAt).ToListAsync();
        var hasPending = await _approvals.HasPendingAsync(type, id);
        return new ContentPanels(attachments, isFavorite, comments, hasPending);
    }
}
