using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>
/// How an item's owner is stored. An owner is a user's login id, or the explicit <see cref="NA"/> when
/// the item has none — which is also what an item gets when its owner's account is deleted. The field is
/// mandatory, so "no owner" is something a person chooses, never a silent blank.
/// </summary>
public static class OwnerRef
{
    /// <summary>The stored value that means "no owner".</summary>
    public const string NA = "N/A";

    /// <summary>True when the value names a person (not blank, not N/A).</summary>
    public static bool HasOwner(string? owner)
        => !string.IsNullOrWhiteSpace(owner) && !string.Equals(owner.Trim(), NA, StringComparison.OrdinalIgnoreCase);

    /// <summary>Trim a submitted owner, lower-case it to the stored login id (accounts are saved lower-case) and spell N/A one way; blank stays blank so the mandatory check can refuse it.</summary>
    public static string? Clean(string? owner)
    {
        if (string.IsNullOrWhiteSpace(owner)) return null;
        return HasOwner(owner) ? owner.Trim().ToLowerInvariant() : NA;
    }

    /// <summary>Is this a value an item may carry: N/A, or a user that exists?</summary>
    public static async Task<bool> IsValidAsync(AppDbContext db, string? owner, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(owner)) return false;
        if (!HasOwner(owner)) return true;
        var name = owner.Trim().ToLower();
        return await db.Users.AnyAsync(u => u.Username.ToLower() == name, ct);
    }

    /// <summary>A name to show: the user's display name, or "N/A" when there is no owner.</summary>
    public static async Task<string> DisplayAsync(AppDbContext db, string? owner, CancellationToken ct = default)
    {
        if (!HasOwner(owner)) return NA;
        var name = owner!.Trim().ToLower();
        var user = await db.Users.Where(u => u.Username.ToLower() == name).Select(u => u.DisplayName).FirstOrDefaultAsync(ct);
        return user ?? owner;
    }

    /// <summary>Narrow a list to one owner: a login id, or N/A for items with none. Blank leaves it whole.</summary>
    public static IQueryable<T> WhereOwner<T>(IQueryable<T> query, string? owner) where T : class, IOwnedItem
    {
        if (string.IsNullOrWhiteSpace(owner)) return query;
        var o = owner.Trim().ToLower();
        return HasOwner(owner)
            ? query.Where(i => i.OwnerUsername != null && i.OwnerUsername.ToLower() == o)
            : query.Where(i => i.OwnerUsername == null || i.OwnerUsername == "" || i.OwnerUsername == NA);
    }

    /// <summary>A list's owner-filter choices: each owner with at least one item (value = login id, label =
    /// display name), by name, then N/A when some item has no owner.</summary>
    public static async Task<List<(string Value, string Label)>> OptionsAsync<T>(AppDbContext db, IQueryable<T> items, CancellationToken ct = default)
        where T : class, IOwnedItem
    {
        var owners = await items.Select(i => i.OwnerUsername).Distinct().ToListAsync(ct);
        var names = await db.Users.ToDictionaryAsync(u => u.Username.ToLower(), u => u.DisplayName, ct);
        var options = owners.Where(HasOwner).Select(o => (Value: o!.Trim(), Label: names.GetValueOrDefault(o!.Trim().ToLower(), o!.Trim())))
            .DistinctBy(o => o.Value.ToLower()).OrderBy(o => o.Label).ToList();
        if (owners.Any(o => !HasOwner(o))) options.Add((NA, NA));
        return options;
    }
}
