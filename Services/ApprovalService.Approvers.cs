using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

// Who approves which card (ADR 0007). A card is a content type from ContentTypes.All; an
// attachment, note or link belongs to its parent's card, which is a change's TargetType. A card
// with no CardApprover row is decided by any admin. A card naming one user is decided by that
// user alone — admins included out.
public partial class ApprovalService
{
    /// <summary>The cards that name a single Approver: card → username. Cards missing here are
    /// "Any admin".</summary>
    public Task<Dictionary<string, string>> NamedApproversAsync(CancellationToken ct = default)
        => _db.CardApprovers.ToDictionaryAsync(a => a.Card, a => a.ApproverUsername, ct);

    /// <summary>The named Approver of one card, or null when any admin approves it.</summary>
    public async Task<string?> ApproverOfAsync(string card, CancellationToken ct = default)
        => (await _db.CardApprovers.FindAsync(new object[] { card }, ct))?.ApproverUsername;

    /// <summary>May the current user approve or reject changes on this card?</summary>
    public async Task<bool> CanDecideAsync(string card, CancellationToken ct = default)
    {
        var approver = await ApproverOfAsync(card, ct);
        return approver is null ? _user.IsAdmin : SameUser(approver, _user.Username);
    }

    /// <summary>May the current user approve or reject this change? As the card rule, except a
    /// change submitted by the card's own named Approver (named after submitting): they may not
    /// decide it, so an admin may, or it would wait forever.</summary>
    private async Task<bool> CanDecideAsync(PendingChange change, CancellationToken ct)
    {
        var approver = await ApproverOfAsync(change.TargetType, ct);
        if (approver is null) return _user.IsAdmin;
        if (SameUser(approver, _user.Username)) return true;
        return _user.IsAdmin && SameUser(approver, change.SubmittedByUsername);
    }

    /// <summary>Does the current user approve at least one card — may they open the queue? An
    /// admin also qualifies when a change is stuck on its submitter (its card's named Approver
    /// submitted it themselves), so the deadlock always has someone able to reach /Approvals.</summary>
    public async Task<bool> IsApproverAsync(CancellationToken ct = default)
    {
        if ((await CardsIDecideAsync(ct)).Count > 0) return true;
        return _user.IsAdmin && (await StuckOnSubmitterAsync(ct)).Count > 0;
    }

    /// <summary>Name one user as the card's only Approver, or pass null/empty to hand it back to
    /// any admin. Admins only; the user must exist and hold Write and Read. Pending changes follow the card's current
    /// Approver, so nothing is moved.</summary>
    public async Task SetApproverAsync(string card, string? username, CancellationToken ct = default)
    {
        if (!_user.IsAdmin) throw new InvalidOperationException("Only admins can choose a card's approver.");
        if (!ContentTypes.All.Contains(card)) throw new InvalidOperationException($"Unknown card: {card}.");

        var row = await _db.CardApprovers.FindAsync(new object[] { card }, ct);
        username = (username ?? "").Trim().ToLowerInvariant();
        if (username.Length == 0)
        {
            if (row is not null) _db.CardApprovers.Remove(row);
        }
        else
        {
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == username, ct);
            if (user is null)
                throw new InvalidOperationException($"User '{username}' was not found.");
            if (!user.CanWrite)
                throw new InvalidOperationException($"User '{username}' can't write, so can't approve a card.");
            // The queue and the content it shows sit behind Read (#341): an Approver without it
            // would be sent to Access denied and the card's changes would wait for nobody.
            if (!user.CanRead)
                throw new InvalidOperationException($"User '{username}' can't read, so can't approve a card.");
            if (row is null) _db.CardApprovers.Add(new CardApprover { Card = card, ApproverUsername = username });
            else row.ApproverUsername = username;
        }
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The cards whose changes the current user decides.</summary>
    private async Task<List<string>> CardsIDecideAsync(CancellationToken ct)
    {
        var named = await NamedApproversAsync(ct);
        return ContentTypes.All
            .Where(card => named.TryGetValue(card, out var who) ? SameUser(who, _user.Username) : _user.IsAdmin)
            .ToList();
    }

    /// <summary>For an admin: the pending changes stuck on their submitter — submitted on a card
    /// whose named Approver is that same submitter (named after submitting), so only an admin can
    /// decide them (see <see cref="CanDecideAsync(PendingChange, CancellationToken)"/>). Cards the
    /// admin already decides are left out. Empty for anyone else.</summary>
    private async Task<List<PendingChange>> StuckOnSubmitterAsync(CancellationToken ct)
    {
        if (!_user.IsAdmin) return new List<PendingChange>();
        var others = (await NamedApproversAsync(ct))
            .Where(kv => !SameUser(kv.Value, _user.Username))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        if (others.Count == 0) return new List<PendingChange>();
        var cards = others.Keys.ToList();
        var pending = await _db.PendingChanges
            .Where(c => c.Status == PendingStatus.Pending && cards.Contains(c.TargetType))
            .ToListAsync(ct);
        return pending.Where(c => SameUser(others[c.TargetType], c.SubmittedByUsername)).ToList();
    }

    private static bool SameUser(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
