using System.Runtime.CompilerServices;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Keeps the AI semantic index current automatically. Whenever a content item
/// (Project/Solution/Script/TaskReport/Request) or an Attachment is added, changed or removed and saved,
/// this re-embeds the affected content in the background — so search stays fresh with no
/// manual "rebuild". It runs the reindex in a fresh DI scope (never re-entering the save that
/// triggered it), serialized by a semaphore, and skips unchanged items via their text hash.
/// </summary>
public sealed class SearchIndexInterceptor : SaveChangesInterceptor
{
    // Per-context "did content change?" flag, captured before save (ids are final only after).
    private static readonly ConditionalWeakTable<DbContext, StrongBox<bool>> Dirty = new();
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<SearchIndexInterceptor> _log;

    public SearchIndexInterceptor(IServiceScopeFactory scopes, ILogger<SearchIndexInterceptor> log)
    {
        _scopes = scopes; _log = log;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Mark(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        Mark(eventData.Context);
        return base.SavingChangesAsync(eventData, result, ct);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Trigger(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken ct = default)
    {
        Trigger(eventData.Context);
        return base.SavedChangesAsync(eventData, result, ct);
    }

    private static void Mark(DbContext? ctx)
    {
        if (ctx is null) return;
        var contentChanged = ctx.ChangeTracker.Entries().Any(e =>
            e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted &&
            e.Entity is Project or Solution or Script or TaskReport or Request or Attachment);
        if (contentChanged) Dirty.AddOrUpdate(ctx, new StrongBox<bool>(true));
    }

    private void Trigger(DbContext? ctx)
    {
        if (ctx is null || !Dirty.TryGetValue(ctx, out var box) || !box.Value) return;
        Dirty.Remove(ctx);
        _ = Task.Run(RebuildAsync); // fire-and-forget; the reindex is idempotent and self-skipping
    }

    private async Task RebuildAsync()
    {
        await Gate.WaitAsync();
        try
        {
            using var scope = _scopes.CreateScope();
            var index = scope.ServiceProvider.GetRequiredService<SearchIndexService>();
            if (index.Available) await index.RebuildAsync();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Background semantic reindex failed.");
        }
        finally
        {
            Gate.Release();
        }
    }
}
