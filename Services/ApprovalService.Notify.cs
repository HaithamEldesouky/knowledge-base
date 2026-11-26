using System.Net;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

// Who hears about a submission and a decision: admins get the bell and the mail when something
// lands in the queue, the author gets both back when it is decided. Mail is best-effort — the
// bell is the reliable channel, so a missing address never blocks the workflow.
// Since ADR 0007 "admins" means the card's Approver: a named user hears alone.
// An author whose pending change someone else's newer one supersedes hears about that too.
public partial class ApprovalService
{
    /// <summary>The queue page, linked from both notifications.</summary>
    public const string QueueUrl = "/Approvals";

    /// <summary>Tell the change's card Approver: the named user, or every admin when the card is
    /// "Any admin". Only the admin case falls back to the general recipients list.</summary>
    private async Task NotifyApproversAsync(PendingChange c, CancellationToken ct)
    {
        var named = await ApproverOfAsync(c.TargetType, ct);
        var approvers = await _db.Users.Where(u => named == null ? u.Role == "Admin" : u.Username.ToLower() == named)
            .Select(u => new { u.Username, u.Email }).ToListAsync(ct);

        await _notifications.NotifyAsync(approvers.Select(a => a.Username),
            $"{c.SubmittedBy} submitted a change for approval: {await SummaryAsync(c, ct)}", QueueUrl, ct);

        var to = Addresses(approvers.Select(a => a.Email));
        if (string.IsNullOrEmpty(to) && named is null) to = (await _email.GetSettingsAsync()).Recipients ?? "";
        await _email.NotifyApprovalSubmittedAsync(to, c.SubmittedBy, await DetailedAsync(c, ct), SubjectOf(c), QueueUrl);
    }

    /// <summary><paramref name="edited"/>: the approver changed the submission before approving,
    /// so the bell and the mail say it was approved with edits.
    /// <paramref name="itemGone"/>: the item itself no longer exists — the caller already deleted it
    /// (see <see cref="CloseForDeletedItemAsync"/>), so the link must not point at its details page.
    /// <paramref name="actor"/>: who decided, when it was not the signed-in user — a v1 API delete
    /// names its key, which would otherwise read "Unknown".</summary>
    private async Task NotifyAuthorAsync(PendingChange c, bool approved, CancellationToken ct, bool edited = false,
        bool itemGone = false, string? actor = null)
    {
        // Only an approved content-item deletion removes the item: a note, attachment or link
        // deletion leaves it standing, so the bell and the mail still open it.
        var gone = itemGone || (c.Action == "Delete" && approved && ContentTypes.All.Contains(c.ChangeType));
        var url = DetailsUrlOrNull(c, gone);
        var by = actor ?? _user.Name;

        var summary = await SummaryAsync(c, ct);
        var text = approved
            ? $"{by} approved your {summary}" + (edited ? " with edits" : "")
            : $"{by} rejected your {summary} — {c.Reason}";
        await _notifications.NotifyAsync(new[] { c.SubmittedByUsername }, text, AuthorLinkFor(c, gone), ct);

        var author = await _db.Users.FirstOrDefaultAsync(u => u.Username == c.SubmittedByUsername, ct);
        await _email.NotifyApprovalDecisionAsync(Addresses(new[] { author?.Email }), approved,
            by, await DetailedAsync(c, ct), SubjectOf(c), c.Reason, url, edited);
    }

    /// <summary>Where the author's bell goes when there is no item to open (an approved deletion, a
    /// rejected new item): the type's list page, never the queue, which an author cannot open.</summary>
    /// <summary>Where an author's bell for <paramref name="c"/> goes: the item's details page, else
    /// the type's list page, else /Notifications. Never the queue, which an author cannot open.
    /// <paramref name="itemGone"/>: the item was deleted by this change.</summary>
    public static string AuthorLinkFor(PendingChange c, bool itemGone = false)
        => DetailsUrlOrNull(c, itemGone)
            ?? (ContentTypes.All.Contains(c.TargetType) ? $"/{c.TargetType}s" : "/Notifications");

    private static string? DetailsUrlOrNull(PendingChange c, bool itemGone)
        => c.TargetId > 0 && ContentTypes.All.Contains(c.TargetType) && !itemGone
            ? ContentTypes.DetailsUrl(c.TargetType, c.TargetId)
            : null;

    /// <summary>Bells and mails for the changes an item's deletion closed. Each change rings its
    /// author's bell on its own, worded as a closure — the word the mail uses too; the mail, though, is one per
    /// author listing every change of theirs that was closed. Mail is sent synchronously, so one
    /// per change made the delete itself grow by a send per pending change.
    /// <paramref name="by"/> is who deleted the item, <paramref name="targetType"/> /
    /// <paramref name="targetId"/> / <paramref name="title"/> what they deleted — the row no
    /// longer holds its title. A link filed on a surviving card still links to that card.</summary>
    private async Task NotifyClosedByDeletionAsync(List<PendingChange> closed, string by, string targetType,
        int targetId, string? title, CancellationToken ct)
    {
        var gone = new GoneItem(targetType, targetId, title ?? "");
        var itemName = DeletedItemName(targetType, targetId, title);
        var lines = new Dictionary<int, string>();
        foreach (var c in closed)
        {
            var summary = await SummaryAsync(c, gone, ct);
            lines[c.Id] = $"{summary} — {c.Reason}";
            var onDeleted = c.TargetType == targetType && c.TargetId == targetId;
            await _notifications.NotifyAsync(new[] { c.SubmittedByUsername },
                $"{by} closed your {summary} — {c.Reason}", AuthorLinkFor(c, itemGone: onDeleted), ct);
        }

        foreach (var author in closed.Where(c => !string.IsNullOrWhiteSpace(c.SubmittedByUsername))
            .GroupBy(c => c.SubmittedByUsername, StringComparer.OrdinalIgnoreCase))
        {
            var username = author.Key.ToLower();
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == username, ct);
            var to = Addresses(new[] { user?.Email });
            if (string.IsNullOrEmpty(to)) continue;
            await _email.NotifyChangesClosedAsync(to, by, itemName, author.Select(c => lines[c.Id]).ToList());
        }
    }

    /// <summary>Tell the authors of <paramref name="superseded"/> that <paramref name="newer"/>
    /// replaced their change, so it will never be decided. Someone replacing their own change
    /// is not told. The mail goes through <see cref="EmailService.SendAsync"/>, which never throws.</summary>
    private async Task NotifySupersededAsync(List<PendingChange> superseded, PendingChange newer, CancellationToken ct)
    {
        var authors = superseded.Select(c => c.SubmittedByUsername)
            .Where(u => !string.IsNullOrWhiteSpace(u) && !string.Equals(u, newer.SubmittedByUsername, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (authors.Count == 0) return;

        var text = $"{newer.SubmittedBy} submitted a newer change to “{SubjectOf(newer)}”, which replaced yours — yours will not be reviewed";
        await _notifications.NotifyAsync(authors, text, AuthorLinkFor(newer), ct);

        var lowered = authors.Select(a => a.ToLower()).ToList();
        var emails = await _db.Users.Where(u => lowered.Contains(u.Username.ToLower())).Select(u => u.Email).ToListAsync(ct);
        var to = Addresses(emails);
        if (string.IsNullOrEmpty(to)) return;
        var body = $"<p>Hello,</p><p><strong>{WebUtility.HtmlEncode(newer.SubmittedBy)}</strong> submitted a newer change to "
            + $"“{WebUtility.HtmlEncode(SubjectOf(newer))}” ({WebUtility.HtmlEncode(await DetailedAsync(newer, ct))}), which replaced your pending change. "
            + "Your change will not be reviewed; the item's pending approval is now theirs.</p>";
        await _email.SendAsync($"Change superseded — {SubjectOf(newer)}", body, to);
    }

    private static string Addresses(IEnumerable<string?> emails)
        => string.Join(",", emails.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e!.Trim()).Distinct());
}
