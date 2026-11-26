using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>
/// The content audit: which items have gone unedited and unreviewed for longer than the global
/// review period (<see cref="AppSetting.ReviewPeriodMonths"/>), and stamping an item as reviewed.
/// An item is stale when the later of <c>UpdatedAt</c> and <c>LastReviewedAt</c> is older than the
/// period — <see cref="IsStale"/> is that rule, in one place. Marking reviewed writes only the stamp:
/// no revision, no approval, and <c>UpdatedAt</c> stays as it was. Lists respect draft visibility.
/// </summary>
public class ReviewService
{
    /// <summary>The bounds an admin may set the review period to, in months.</summary>
    public const int MinMonths = 1, MaxMonths = 60;

    private readonly AppDbContext _db;
    public ReviewService(AppDbContext db) { _db = db; }

    /// <summary>One stale item as the Audit page lists it. <c>Owner</c> is a display name or N/A.</summary>
    public record StaleItem(string Type, int Id, string Title, DateTime UpdatedAt, string? UpdatedBy,
        DateTime? LastReviewedAt, string? OwnerUsername, string Owner)
    {
        /// <summary>When the item was last edited or reviewed, whichever is later.</summary>
        public DateTime LastTouched => LastTouchedOf(UpdatedAt, LastReviewedAt);
    }

    private record Row(string Type, int Id, string Title, DateTime UpdatedAt, string? UpdatedBy,
        DateTime? LastReviewedAt, string? OwnerUsername);

    /// <summary>The later of the last edit and the last review.</summary>
    public static DateTime LastTouchedOf(DateTime updatedAt, DateTime? lastReviewedAt)
        => lastReviewedAt is { } r && r > updatedAt ? r : updatedAt;

    /// <summary>The staleness rule: last edited or reviewed more than <paramref name="periodMonths"/> before <paramref name="now"/>.</summary>
    public static bool IsStale(DateTime updatedAt, DateTime? lastReviewedAt, int periodMonths, DateTime now)
        => LastTouchedOf(updatedAt, lastReviewedAt) < now.AddMonths(-periodMonths);

    public async Task<int> PeriodMonthsAsync(CancellationToken ct = default)
        => (await _db.Settings.FindAsync(new object[] { 1 }, ct))?.ReviewPeriodMonths ?? new AppSetting().ReviewPeriodMonths;

    /// <summary>Set the global review period. Throws <see cref="InvalidOperationException"/> outside
    /// <see cref="MinMonths"/>–<see cref="MaxMonths"/>, with nothing saved.</summary>
    public async Task SetPeriodAsync(int months, CancellationToken ct = default)
    {
        if (months < MinMonths || months > MaxMonths)
            throw new InvalidOperationException($"The review period must be between {MinMonths} and {MaxMonths} months.");
        var s = await _db.Settings.FindAsync(new object[] { 1 }, ct) ?? new AppSetting();
        s.ReviewPeriodMonths = months;
        if (_db.Entry(s).State == EntityState.Detached) _db.Settings.Add(s);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Every stale item the current user can see, across all content types, least recently touched first.</summary>
    public async Task<List<StaleItem>> StaleAsync(CancellationToken ct = default)
    {
        var months = await PeriodMonthsAsync(ct);
        var now = DateTime.UtcNow;
        var rows = new List<Row>();
        foreach (var type in ContentTypes.All)
            rows.AddRange(await RowsAsync(type, ct));

        var names = await _db.Users.ToDictionaryAsync(u => u.Username.ToLower(), u => u.DisplayName, ct);
        string Display(string? owner) => !OwnerRef.HasOwner(owner) ? OwnerRef.NA
            : names.TryGetValue(owner!.Trim().ToLower(), out var n) ? n : owner!;

        return rows
            .Where(r => IsStale(r.UpdatedAt, r.LastReviewedAt, months, now))
            .Select(r => new StaleItem(r.Type, r.Id, r.Title, r.UpdatedAt, r.UpdatedBy, r.LastReviewedAt,
                OwnerRef.HasOwner(r.OwnerUsername) ? r.OwnerUsername!.Trim() : OwnerRef.NA, Display(r.OwnerUsername)))
            .OrderBy(i => i.LastTouched)
            .ToList();
    }

    /// <summary>How many items <see cref="StaleAsync"/> would list — the dashboard badge.</summary>
    public async Task<int> StaleCountAsync(CancellationToken ct = default) => (await StaleAsync(ct)).Count;

    /// <summary>Stamp an item as reviewed now. False when the type is unknown or the item isn't visible.
    /// A Project is access-gated like any edit: throws <see cref="InvalidOperationException"/>, with
    /// nothing saved, unless <see cref="ProjectAccess.CanEdit"/> passes for <paramref name="user"/>.</summary>
    public async Task<bool> MarkReviewedAsync(string type, int id, IUserContext user, CancellationToken ct = default)
    {
        var item = await _db.FindEditableAsync(type, id, ct: ct);
        if (item is null) return false;
        if (item is Project project && !ProjectAccess.CanEdit(project, user))
            throw new InvalidOperationException("Only the project's owner, its listed editors or an admin can mark it reviewed.");
        item.LastReviewedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // Only Projects and Task reports carry an owner; the rest list as N/A.
    private Task<List<Row>> RowsAsync(string type, CancellationToken ct) => type switch
    {
        "Project" => _db.Projects.Select(p => new Row(type, p.Id, p.Name, p.UpdatedAt, p.UpdatedBy, p.LastReviewedAt, p.OwnerUsername)).ToListAsync(ct),
        "Solution" => _db.Solutions.Select(s => new Row(type, s.Id, s.Title, s.UpdatedAt, s.UpdatedBy, s.LastReviewedAt, null)).ToListAsync(ct),
        "Script" => _db.Scripts.Select(s => new Row(type, s.Id, s.Title, s.UpdatedAt, s.UpdatedBy, s.LastReviewedAt, null)).ToListAsync(ct),
        "TaskReport" => _db.TaskReports.Select(r => new Row(type, r.Id, r.Title, r.UpdatedAt, r.UpdatedBy, r.LastReviewedAt, r.OwnerUsername)).ToListAsync(ct),
        "Request" => _db.Requests.Select(r => new Row(type, r.Id, r.Title, r.UpdatedAt, r.UpdatedBy, r.LastReviewedAt, null)).ToListAsync(ct),
        _ => Task.FromResult(new List<Row>())
    };
}
