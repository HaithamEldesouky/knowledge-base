using ITKnowledgeBase.Data;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>What happened to a delete request: whether the account went, why it didn't, and the projects
/// and tasks/reports the deleted person owned, which now read N/A until someone assigns a new owner.</summary>
public readonly record struct UserDeletionResult(bool Deleted, string? Error, IReadOnlyList<string> NowUnowned);

/// <summary>
/// Deleting a person's account without rewriting the past. Their name stays on everything they
/// authored — content items and their <c>CreatedBy</c>/<c>UpdatedBy</c> stamps, every revision,
/// comments, the activity log, changes still waiting for approval — because those record who did
/// what and when, and a colleague leaving does not change what happened. Nothing they wrote is
/// deleted, edited or reattributed, so version histories read the same after the account is gone.
/// <para>Only what is purely personal goes with the account: the sign-in itself, their lists and
/// favourites, their notifications, their roadmap (ticks and any steps written for them alone),
/// their mentor pairing, and per-project edit rights — those grant access, and an account that no
/// longer exists should not hold any. A card they were the named Approver of resets to Any admin. Ownership goes the same way: what the person owned is set to
/// N/A (<see cref="OwnerRef"/>), because an owner that cannot be reached is no owner. That is a change
/// of responsibility, not of anything they wrote, so the content and its stamps are untouched.</para>
/// </summary>
public sealed class UserDeletionService
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly RoadmapService _roadmap;
    public UserDeletionService(AppDbContext db, IUserContext user, RoadmapService roadmap)
    {
        _db = db; _user = user; _roadmap = roadmap;
    }

    public async Task<UserDeletionResult> DeleteAsync(string? username, CancellationToken ct = default)
    {
        if (!_user.IsAdmin) throw new InvalidOperationException("Only admins can delete users.");

        username = (username ?? string.Empty).Trim().ToLowerInvariant();
        if (string.Equals(username, _user.Username, StringComparison.OrdinalIgnoreCase))
            return new(false, "You cannot delete your own account.", []);

        var user = await _db.Users.FindAsync(new object?[] { username }, ct);
        if (user is null) return new(false, $"User '{username}' was not found.", []);
        if (user.Role == "Admin" && await _db.Users.CountAsync(u => u.Role == "Admin", ct) <= 1)
            return new(false, "Cannot delete the last admin.", []);

        // What they owned becomes N/A; the caller is told which items, so an admin can hand them on.
        var ownedProjects = await _db.Projects.IgnoreQueryFilters()
            .Where(p => p.OwnerUsername != null && p.OwnerUsername.ToLower() == username).ToListAsync(ct);
        var ownedReports = await _db.TaskReports.IgnoreQueryFilters()
            .Where(r => r.OwnerUsername != null && r.OwnerUsername.ToLower() == username).ToListAsync(ct);
        foreach (var p in ownedProjects) p.OwnerUsername = OwnerRef.NA;
        foreach (var r in ownedReports) r.OwnerUsername = OwnerRef.NA;
        var owned = ownedProjects.Select(p => p.Name).Concat(ownedReports.Select(r => r.Title)).Order().ToList();

        await _roadmap.ForgetUserAsync(username, ct);

        _db.Favorites.RemoveRange(_db.Favorites.Where(f => f.Username == username));
        _db.Notifications.RemoveRange(_db.Notifications.Where(n => n.Username == username));
        _db.UserLists.RemoveRange(_db.UserLists.Where(l => l.Username == username)); // items cascade
        _db.ProjectEditors.RemoveRange(await _db.ProjectEditors.IgnoreQueryFilters()
            .Where(e => e.Username == username).ToListAsync(ct));
        _db.MentorAssignments.RemoveRange(_db.MentorAssignments
            .Where(a => a.MentorUsername == username || a.NewcomerUsername == username));
        // A card they approved goes back to "Any admin"; its pending changes follow (ADR 0007).
        _db.CardApprovers.RemoveRange(_db.CardApprovers.Where(a => a.ApproverUsername == username));
        _db.Users.Remove(user);
        await _db.SaveChangesAsync(ct);

        return new(true, null, owned);
    }
}
