using System.Text.Json;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>
/// The approval queue. Everything a non-admin writes is submitted here as a
/// <see cref="PendingChange"/> instead of hitting the live content; an admin then approves it
/// (the change is replayed as-is and published) or rejects it with a reason. Admins write
/// directly, and the public API is exempt because its keys are admin-issued.
/// Deciding lives in ApprovalService.Decide.cs.
/// Since ADR 0007 "an admin" means the card's Approver: any admin by default, or one named
/// user per card (ApprovalService.Approvers.cs), whose own writes on that card apply directly too.
/// </summary>
public partial class ApprovalService
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly ActivityService _activity;
    private readonly EmailService _email;
    private readonly NotificationService _notifications;
    private readonly LinkService _links;
    private readonly FileStorageService _storage;
    private readonly IServiceProvider _services;

    public ApprovalService(AppDbContext db, IUserContext user, ActivityService activity, EmailService email,
        NotificationService notifications, LinkService links, FileStorageService storage, IServiceProvider services)
    {
        _db = db; _user = user; _activity = activity; _email = email;
        _notifications = notifications; _links = links; _storage = storage; _services = services;
    }

    /// <summary>Does the current user's write on this card have to be reviewed? Admins' own
    /// changes apply immediately, and so do the card's named Approver's (ADR 0007). The card is
    /// the content type the change belongs to — for an attachment, note or link, its parent's.</summary>
    public async Task<bool> RequiresApprovalAsync(string card, CancellationToken ct = default)
    {
        if (_user.IsAdmin) return false;
        var approver = await ApproverOfAsync(card, ct);
        return approver is null || !SameUser(approver, _user.Username);
    }

    /// <summary>A link joins two cards, so it applies directly only when the current user decides
    /// both ends. Returns the card the change must be reviewed on — the first end they don't
    /// decide — or null when it applies directly.</summary>
    public async Task<string?> LinkApprovalCardAsync(string typeA, string typeB, CancellationToken ct = default)
    {
        if (await RequiresApprovalAsync(typeA, ct)) return typeA;
        if (await RequiresApprovalAsync(typeB, ct)) return typeB;
        return null;
    }

    /// <summary>What to tell someone whose save went to the queue instead of going live.</summary>
    public const string SubmittedMessage = "Thanks — your change was sent for approval. It goes live once approved.";

    /// <inheritdoc cref="SubmittedMessage"/>
    public const string SubmittedDeleteMessage = "Thanks — your deletion was sent for approval. Nothing has been removed yet.";

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    /// <summary>Record a change for review and tell the admins. Any change already pending for
    /// the same item is superseded — one submission per item is what an admin reviews.
    /// Only an item edit or delete supersedes, and only an older item edit or delete: notes,
    /// links and attachments neither replace nor are replaced, so two of them both stay queued.
    /// The author of a change superseded by someone else's hears about it (bell + mail).</summary>
    public async Task<PendingChange> SubmitAsync(string changeType, string action, string targetType, int targetId,
        string title, object payload, object? before = null, CancellationToken ct = default)
    {
        // An item edit/delete carries the content type as its change type; a note, link or
        // attachment carries its own ("Comment", "Link", "Attachment") on the item's card.
        var superseded = new List<PendingChange>();
        if (targetId > 0 && changeType == targetType)
        {
            // Tracked rather than an ExecuteUpdate, so anything already loaded in this request
            // (the queue, the badge) sees the supersede too. A link no longer replaces even an
            // earlier pending link (two links are two changes), and it must not throw away an
            // edit waiting on the same card.
            var replaced = await _db.PendingChanges
                .Where(c => c.Status == PendingStatus.Pending && c.TargetType == targetType && c.TargetId == targetId
                    && c.ChangeType == targetType)
                .ToListAsync(ct);
            foreach (var old in replaced) old.Status = PendingStatus.Superseded;
            superseded = replaced;
        }

        var change = new PendingChange
        {
            ChangeType = changeType,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Title = Trim(title, 260),
            PayloadJson = JsonSerializer.Serialize(payload, JsonOpts),
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before, JsonOpts),
            SubmittedBy = Trim(_user.Name, 120),
            SubmittedByUsername = Trim(_user.Username, 80),
            SubmittedAt = DateTime.UtcNow,
            Status = PendingStatus.Pending
        };
        _db.PendingChanges.Add(change);
        await _db.SaveChangesAsync(ct);

        await _activity.LogAsync("Submitted", changeType, targetId, change.Title, change.SubmittedBy,
            $"{action} awaiting approval");
        await NotifyApproversAsync(change, ct);
        await NotifySupersededAsync(superseded, change, ct);
        return change;
    }

    /// <summary>The reason recorded on a change closed because its item was deleted.</summary>
    public const string DeletedReason = "item deleted";

    /// <summary>Close everything still pending on an item that has just been deleted — its own
    /// edit, and the attachments, notes and links queued against it — as Rejected with the reason
    /// "item deleted", and tell each author. None of them could ever be applied, so without this
    /// they would sit in the queue until someone rejected each one by hand.
    /// <paramref name="actor"/> names who closed them when there is no signed-in user to read —
    /// the v1 API passes its key's label, as <see cref="ContentService.DeleteAsync(string, IContentItem, string?)"/> does.
    /// <paramref name="title"/> is the deleted item's title, which the caller still holds and the
    /// row no longer does: a link filed on another card says which end went.</summary>
    public async Task CloseForDeletedItemAsync(string targetType, int targetId, string? actor = null,
        string? title = null, CancellationToken ct = default)
    {
        if (targetId <= 0) return;
        var open = await _db.PendingChanges
            .Where(c => c.Status == PendingStatus.Pending && c.TargetType == targetType && c.TargetId == targetId)
            .ToListAsync(ct);

        // A pending link is filed on the card of whichever end the deciding user doesn't own, so
        // it can sit on another item's card and still point (From or To) at the one just deleted.
        var linkChanges = await _db.PendingChanges
            .Where(c => c.Status == PendingStatus.Pending && c.ChangeType == "Link")
            .ToListAsync(ct);
        var openIds = open.Select(c => c.Id).ToHashSet();
        open.AddRange(linkChanges.Where(c => !openIds.Contains(c.Id) && LinkTargetsItem(c, targetType, targetId)));

        if (open.Count == 0) return;

        var by = actor ?? _user.Name;
        var now = DateTime.UtcNow;
        foreach (var c in open)
        {
            c.Status = PendingStatus.Rejected;
            c.Reason = ReasonForDeleted(c, targetType, targetId, title);
            c.ReviewedBy = by;
            c.ReviewedAt = now;
        }
        await _db.SaveChangesAsync(ct);

        foreach (var c in open)
            await _activity.LogAsync("Rejected", c.ChangeType, c.TargetId, c.Title, by, c.Reason);

        await NotifyClosedByDeletionAsync(open, by, targetType, targetId, title, ct);
    }

    /// <summary>The deleted item as the closing notice names it — its title, or "Solution #12"
    /// when the caller didn't hand one over.</summary>
    private static string DeletedItemName(string targetType, int targetId, string? title)
        => string.IsNullOrWhiteSpace(title) ? $"{TypeName(targetType)} #{targetId}" : title;

    /// <summary>Why a change closed by a deletion was closed. A change filed on the deleted item
    /// itself simply says the item is gone; a link filed on another card names the end that went,
    /// or its author reads "item deleted" against the item that is still there.</summary>
    private static string ReasonForDeleted(PendingChange c, string targetType, int targetId, string? title)
        => c.TargetType == targetType && c.TargetId == targetId
            ? DeletedReason
            : $"the linked item “{DeletedItemName(targetType, targetId, title)}” was deleted";

    /// <summary>Everything still awaiting a decision, newest first.</summary>
    public Task<List<PendingChange>> PendingAsync(CancellationToken ct = default)
        => _db.PendingChanges.Where(c => c.Status == PendingStatus.Pending)
            .OrderByDescending(c => c.SubmittedAt).ToListAsync(ct);

    /// <summary>What the current user's queue shows: everything still awaiting a decision on the
    /// cards they approve, newest first. An admin also sees changes stuck on their submitter
    /// (named the card's Approver after submitting), which only an admin may decide.</summary>
    public async Task<List<PendingChange>> QueueAsync(CancellationToken ct = default)
    {
        var cards = await CardsIDecideAsync(ct);
        var mine = await _db.PendingChanges.Where(c => c.Status == PendingStatus.Pending && cards.Contains(c.TargetType))
            .ToListAsync(ct);
        return mine.Concat(await StuckOnSubmitterAsync(ct))
            .OrderByDescending(c => c.SubmittedAt).ToList();
    }

    /// <summary>How many changes are waiting on the current user's cards — the number on the
    /// queue badge.</summary>
    public async Task<int> PendingCountAsync(CancellationToken ct = default)
    {
        var cards = await CardsIDecideAsync(ct);
        var mine = cards.Count == 0
            ? 0
            : await _db.PendingChanges.CountAsync(c => c.Status == PendingStatus.Pending && cards.Contains(c.TargetType), ct);
        return mine + (await StuckOnSubmitterAsync(ct)).Count;
    }

    /// <summary>The decisions already made on the current user's cards, newest first (the
    /// queue's history tab).</summary>
    public async Task<List<PendingChange>> DecidedAsync(int take, CancellationToken ct = default)
    {
        var cards = await CardsIDecideAsync(ct);
        return await _db.PendingChanges.Where(c => c.Status != PendingStatus.Pending && cards.Contains(c.TargetType))
            .OrderByDescending(c => c.ReviewedAt ?? c.SubmittedAt).Take(take).ToListAsync(ct);
    }

    /// <summary>Does this item carry a pending change (i.e. show the badge)?</summary>
    public Task<bool> HasPendingAsync(string targetType, int id, CancellationToken ct = default)
        => id <= 0
            ? Task.FromResult(false)
            : _db.PendingChanges.AnyAsync(c => c.Status == PendingStatus.Pending
                && c.TargetType == targetType && c.TargetId == id, ct);

    /// <summary>Which of these ids carry a pending change — one query for a whole card grid.</summary>
    public async Task<HashSet<int>> PendingIdsAsync(string targetType, IEnumerable<int> ids, CancellationToken ct = default)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new HashSet<int>();
        var hits = await _db.PendingChanges
            .Where(c => c.Status == PendingStatus.Pending && c.TargetType == targetType && list.Contains(c.TargetId))
            .Select(c => c.TargetId).Distinct().ToListAsync(ct);
        return hits.ToHashSet();
    }

    /// <summary>Read a payload (or a before-snapshot) back as a field dictionary.</summary>
    public static Dictionary<string, JsonElement> Read(string? json)
        => string.IsNullOrWhiteSpace(json)
            ? new Dictionary<string, JsonElement>()
            : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? new Dictionary<string, JsonElement>();

    private static string Trim(string? s, int max)
        => string.IsNullOrEmpty(s) ? string.Empty : (s.Length > max ? s[..max] : s);

    /// <summary>Does this pending link change's payload point (as From or To) at the given item?</summary>
    private static bool LinkTargetsItem(PendingChange c, string type, int id)
    {
        var fields = Read(c.PayloadJson);
        bool Matches(string typeKey, string idKey)
            => Str(fields, typeKey) == type && Int(fields, idKey) == id;
        return Matches("FromType", "FromId") || Matches("ToType", "ToId");
    }
}
