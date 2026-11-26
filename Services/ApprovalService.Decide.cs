using System.Text.Json;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

// Approving and rejecting. Approving replays the submitted change as-is against the live
// content — content items go back through ContentService, so the change publishes, produces a
// revision and is logged exactly like a direct save, but credited to its author.
public partial class ApprovalService
{
    /// <summary>Apply a pending change and tell its author. Returns the error to show when the
    /// change can't be replayed (its item is gone, say); the change then stays pending.</summary>
    public Task<(bool ok, string? error)> ApproveAsync(int id, CancellationToken ct = default)
        => ApproveAsync(id, edits: null, ct);

    /// <summary>The approve sequence. <paramref name="edits"/> names the fields the approver
    /// changed before approving (Edit then approve); null for a change approved as submitted.</summary>
    private async Task<(bool ok, string? error)> ApproveAsync(int id, IReadOnlyList<string>? edits, CancellationToken ct)
    {
        var change = await _db.PendingChanges.FindAsync(new object[] { id }, ct);
        if (change is null) return (false, "That change no longer exists.");
        if (!await CanDecideAsync(change, ct)) return (false, "Only this card's approver may approve a change.");
        // A user named Approver after submitting can't wave their own change through.
        if (IsOwnChange(change))
            return (false, "You can't approve your own change.");
        if (change.Status != PendingStatus.Pending) return (false, $"That change was already {change.Status.ToLowerInvariant()}.");
        if (await ClaimAsync(change, PendingStatus.Approved, ct) is { } taken) return (false, taken);

        string? error;
        try { error = await ApplyAsync(change, ct); }
        catch { await ReleaseAsync(change.Id, ct); throw; }
        if (error is not null)
        {
            await ReleaseAsync(change.Id, ct);   // the change stays pending, as before
            return (false, error);
        }

        change.Status = PendingStatus.Approved;
        change.ReviewedBy = _user.Name;
        change.ReviewedAt = DateTime.UtcNow;
        // Recorded on the change itself, so Recent decisions can say "Approved with edits by X"
        // long after the bell and the mail that said so have gone.
        change.EditedBeforeApproval = edits is { Count: > 0 };
        await _db.SaveChangesAsync(ct);

        var details = $"{change.Action} by {change.SubmittedBy}";
        if (edits is not null)
            details += $"; edited by {_user.Name} before approval: {(edits.Count == 0 ? "no field changed" : string.Join(", ", edits))}";
        await _activity.LogAsync("Approved", change.ChangeType, change.TargetId, change.Title, _user.Name, details);
        await NotifyAuthorAsync(change, approved: true, ct, edited: edits is { Count: > 0 });
        return (true, null);
    }

    /// <summary>Is this the current user's own change, which they may not approve? Admins are
    /// exempt: they reach a change of their own only when it is stuck on its submitter.</summary>
    public bool IsOwnChange(PendingChange change)
        => !_user.IsAdmin && SameUser(change.SubmittedByUsername, _user.Username);

    /// <summary>Throw a pending change away. A reason is required and is sent to the author.</summary>
    public async Task<(bool ok, string? error)> RejectAsync(int id, string? reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) return (false, "A reason is required to reject a change.");
        var change = await _db.PendingChanges.FindAsync(new object[] { id }, ct);
        if (change is null) return (false, "That change no longer exists.");
        if (!await CanDecideAsync(change, ct)) return (false, "Only this card's approver may reject a change.");
        if (change.Status != PendingStatus.Pending) return (false, $"That change was already {change.Status.ToLowerInvariant()}.");
        if (await ClaimAsync(change, PendingStatus.Rejected, ct) is { } taken) return (false, taken);

        change.Status = PendingStatus.Rejected;
        change.Reason = Trim(reason.Trim(), 500);
        change.ReviewedBy = _user.Name;
        change.ReviewedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _activity.LogAsync("Rejected", change.ChangeType, change.TargetId, change.Title, _user.Name, change.Reason);
        await NotifyAuthorAsync(change, approved: false, ct);
        return (true, null);
    }

    /// <summary>Take the decision on a change in one conditional update, so two approvers acting
    /// at the same moment decide it once: only the update that still finds it Pending wins.
    /// Returns null when this caller won, else the "already decided" message.</summary>
    private async Task<string?> ClaimAsync(PendingChange change, string status, CancellationToken ct)
    {
        var name = _user.Name;
        var now = DateTime.UtcNow;
        var won = await _db.PendingChanges
            .Where(c => c.Id == change.Id && c.Status == PendingStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, status)
                .SetProperty(c => c.ReviewedBy, name)
                .SetProperty(c => c.ReviewedAt, now), ct);
        if (won == 1) return null;

        await _db.Entry(change).ReloadAsync(ct);
        return $"That change was already {change.Status.ToLowerInvariant()}.";
    }

    /// <summary>Hand a claimed change back to the queue when it could not be applied.</summary>
    private Task ReleaseAsync(int id, CancellationToken ct)
        => _db.PendingChanges.Where(c => c.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, PendingStatus.Pending)
                .SetProperty(c => c.ReviewedBy, (string?)null)
                .SetProperty(c => c.ReviewedAt, (DateTime?)null), ct);

    /// <summary>Replay one change against the live content. Returns null on success.</summary>
    private async Task<string?> ApplyAsync(PendingChange c, CancellationToken ct)
        => c.ChangeType switch
        {
            "Attachment" => await ApplyAttachmentAsync(c, ct),
            "Comment" => await ApplyCommentAsync(c, ct),
            "Link" => await ApplyLinkAsync(c, ct),
            _ when ContentTypes.ClrType(c.ChangeType) is not null => await ApplyContentAsync(c, ct),
            _ => $"Unknown change type: {c.ChangeType}."
        };

    private async Task<string?> ApplyContentAsync(PendingChange c, CancellationToken ct)
    {
        // Resolved here rather than injected: ContentService submits to this service, so taking
        // it in the constructor would close a dependency loop.
        var content = _services.GetRequiredService<ContentService>();

        if (c.Action == "Create")
        {
            var item = (IContentItem)Activator.CreateInstance(ContentTypes.ClrType(c.ChangeType)!)!;
            ApplyPayload(item, c.PayloadJson);   // keeps the submitted IsPublished: a draft stays a draft
            await content.CreateAsync(c.ChangeType, item, null, c.SubmittedBy);
            c.TargetId = item.Id;   // the badge and the author's link now point at the real item
            return null;
        }

        var existing = await _db.FindEditableAsync(c.ChangeType, c.TargetId, ignoreFilters: true, ct);
        if (existing is null) return "The item this change belongs to no longer exists.";

        if (c.Action == "Delete")
        {
            await content.DeleteAsync(c.ChangeType, existing, c.SubmittedBy);
            return null;
        }

        await content.UpdateAsync(c.ChangeType, existing, (IContentItem item) =>
        {
            ApplyPayload(item, c.PayloadJson);   // keeps the submitted IsPublished: a draft stays a draft
        }, null, c.SubmittedBy);
        return null;
    }

    private async Task<string?> ApplyAttachmentAsync(PendingChange c, CancellationToken ct)
    {
        var p = Read(c.PayloadJson);
        if (c.Action == "Delete")
        {
            var att = await _db.Attachments.FindAsync(new object[] { Int(p, "AttachmentId") }, ct);
            if (att is null) return "That attachment has already been removed.";
            DeleteFile(att.Url);
            _db.Attachments.Remove(att);
            await _db.SaveChangesAsync(ct);
            await _activity.LogAsync("Deleted", "Attachment", c.TargetId, att.FileName, c.SubmittedBy);
            return null;
        }

        // A file for an item deleted since would be an orphan row nothing shows or removes.
        if (!await _links.ExistsAsync(c.TargetType, c.TargetId, ct))
            return "The item this change belongs to no longer exists.";

        // One upload of several files is one change carrying all of them ("Files"). A change
        // queued before multi-upload existed carries the one file's fields flat, so read both.
        var rows = new List<Attachment>();
        if (p.TryGetValue("Files", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in list.EnumerateArray())
            {
                var one = f.Deserialize<Dictionary<string, JsonElement>>();
                if (one is not null) rows.Add(AttachmentFrom(one, c));
            }
        }
        else
        {
            rows.Add(AttachmentFrom(p, c));
        }
        if (rows.Count == 0) return "That upload carried no files.";

        _db.Attachments.AddRange(rows);
        await _db.SaveChangesAsync(ct);
        foreach (var a in rows)
            await _activity.LogAsync("Created", "Attachment", c.TargetId, a.FileName, c.SubmittedBy);
        return null;
    }

    private static Attachment AttachmentFrom(Dictionary<string, JsonElement> p, PendingChange c) => new()
    {
        OwnerType = c.TargetType,
        OwnerId = c.TargetId,
        FileName = Str(p, "FileName") ?? "file",
        Url = Str(p, "Url") ?? "",
        SizeBytes = p.TryGetValue("SizeBytes", out var size) && size.ValueKind == JsonValueKind.Number ? size.GetInt64() : 0,
        ContentType = Str(p, "ContentType"),
        TextContent = Str(p, "TextContent"),
        UploadedBy = c.SubmittedBy
    };

    private async Task<string?> ApplyCommentAsync(PendingChange c, CancellationToken ct)
    {
        var p = Read(c.PayloadJson);
        if (c.Action == "Delete")
        {
            var existing = await _db.Comments.FindAsync(new object[] { Int(p, "CommentId") }, ct);
            if (existing is null) return "That note has already been removed.";
            _db.Comments.Remove(existing);
            await _db.SaveChangesAsync(ct);
            await _activity.LogAsync("Deleted", "Comment", c.TargetId, c.Title, c.SubmittedBy);
            return null;
        }

        if (!await _links.ExistsAsync(c.TargetType, c.TargetId, ct))
            return "The item this change belongs to no longer exists.";
        var body = Str(p, "Body") ?? "";
        _db.Comments.Add(new Comment { ItemType = c.TargetType, ItemId = c.TargetId, Author = c.SubmittedBy, Body = body });
        await _db.SaveChangesAsync(ct);
        await _notifications.CreateMentionsAsync(body, c.SubmittedBy, c.SubmittedByUsername, c.TargetType, c.TargetId, ct);
        await _activity.LogAsync("Created", "Comment", c.TargetId, c.Title, c.SubmittedBy);
        return null;
    }

    private async Task<string?> ApplyLinkAsync(PendingChange c, CancellationToken ct)
    {
        var p = Read(c.PayloadJson);
        if (c.Action == "Delete")
        {
            // Gone already (an end was deleted since): report it rather than "approve" a removal
            // that removes nothing.
            if (await _db.Links.FindAsync(new object[] { Int(p, "LinkId") }, ct) is null)
                return "That link has already been removed.";
            await _links.RemoveAsync(Int(p, "LinkId"), ct);
            await _activity.LogAsync("Deleted", "Link", c.TargetId, c.Title, c.SubmittedBy);
            return null;
        }

        var (fromType, fromId, toType, toId) = (Str(p, "FromType") ?? "", Int(p, "FromId"), Str(p, "ToType") ?? "", Int(p, "ToId"));
        var fromIsOwn = fromType == c.TargetType && fromId == c.TargetId;
        var fromExists = await _links.ExistsAsync(fromType, fromId, ct);
        var toExists = await _links.ExistsAsync(toType, toId, ct);
        // The missing end could be the card's own item or the link's other end; name whichever it is.
        var ownExists = fromIsOwn ? fromExists : toExists;
        var otherExists = fromIsOwn ? toExists : fromExists;
        if (!ownExists)
            return "The item this change belongs to no longer exists.";
        if (!otherExists)
            return "The linked item no longer exists.";
        // A link that already exists stores nothing, so there is nothing to log.
        if (await _links.AddAsync(fromType, fromId, toType, toId, c.SubmittedBy, ct))
            await _activity.LogAsync("Created", "Link", c.TargetId, c.Title, c.SubmittedBy);
        return null;
    }

    /// <summary>Remove the stored bytes behind an attachment; a missing file is not an error.</summary>
    private void DeleteFile(string url)
    {
        try
        {
            var local = _storage.LocalPath(url);
            if (File.Exists(local)) File.Delete(local);
        }
        catch { /* the row goes either way */ }
    }

    private static string? Str(Dictionary<string, JsonElement> p, string key)
        => p.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static int Int(Dictionary<string, JsonElement> p, string key)
        => p.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetInt32() : 0;
}
