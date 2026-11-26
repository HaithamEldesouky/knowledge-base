using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Gives a content item its category cover (<see cref="CategoryCovers"/>) the moment it is saved
/// without a picture, so a new card never shows a bare letter until the next restart. Sits on the
/// DbContext, so every way content is written — the forms, an approval being applied, the v1 API —
/// gets the same rule. It only fills an empty thumbnail; a picture someone chose is never replaced.
/// </summary>
public sealed class CategoryCoverInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, ct);
    }

    public static void Apply(DbContext? db)
    {
        if (db is null) return;
        foreach (var entry in db.ChangeTracker.Entries<IContentItem>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;
            if (string.IsNullOrWhiteSpace(entry.Entity.ThumbnailUrl))
                entry.Entity.ThumbnailUrl = CategoryCovers.For(entry.Entity);
        }
    }
}
