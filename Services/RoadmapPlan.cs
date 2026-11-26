using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Which steps one newcomer's roadmap is actually made of. The template is global and editable;
/// on top of it a mentor may tailor a single newcomer's copy — swap a template step for their own
/// version, hide one, or add a step only they get. This is the one place that resolves those three
/// kinds of row (see <see cref="RoadmapItem"/>) into the ordered checklist, so the newcomer's page,
/// the step page, the manage page and the mentor's progress figures all agree.
/// </summary>
/// <remarks>Kept apart from <see cref="RoadmapService"/> so <see cref="MentorService"/> can count a
/// newcomer's steps without the two services depending on each other.</remarks>
public sealed class RoadmapPlan
{
    private readonly AppDbContext _db;
    public RoadmapPlan(AppDbContext db) => _db = db;

    /// <summary>The shared template: the steps every newcomer starts from.</summary>
    public Task<List<RoadmapItem>> TemplateAsync(bool includeInactive = false, CancellationToken ct = default) =>
        _db.RoadmapItems.Where(i => i.NewcomerUsername == null && (includeInactive || i.IsActive))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync(ct);

    /// <summary>One newcomer's checklist: the template with their overrides swapped in and their
    /// extra steps merged in, ordered. A hidden step (an inactive override) drops out, and an active
    /// override of a step the template has since deactivated stays in — the tailored row wins either way.</summary>
    public async Task<List<RoadmapItem>> StepsAsync(string? username, bool includeInactive = false, CancellationToken ct = default)
    {
        var template = await _db.RoadmapItems.Where(i => i.NewcomerUsername == null).ToListAsync(ct);
        var tailored = string.IsNullOrWhiteSpace(username)
            ? new List<RoadmapItem>()
            : await _db.RoadmapItems.Where(i => i.NewcomerUsername == username).ToListAsync(ct);

        var overrides = tailored.Where(i => i.TemplateItemId != null)
            .ToDictionary(i => i.TemplateItemId!.Value, i => i);

        var steps = template.Select(t => overrides.TryGetValue(t.Id, out var own) ? own : t).ToList();
        steps.AddRange(tailored.Where(i => i.TemplateItemId is null));
        return steps.Where(i => includeInactive || i.IsActive)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToList();
    }

    /// <summary>The newcomer's own version of one template step, if their mentor made one.</summary>
    public Task<RoadmapItem?> OverrideAsync(int templateItemId, string username, CancellationToken ct = default) =>
        _db.RoadmapItems.FirstOrDefaultAsync(i => i.TemplateItemId == templateItemId && i.NewcomerUsername == username, ct);

    /// <summary>The steps of theirs they have ticked. Progress rows for steps no longer on their
    /// roadmap are ignored, so a hidden or deleted step can never be counted as done.</summary>
    public async Task<HashSet<int>> DoneAsync(string username, CancellationToken ct = default)
    {
        var mine = (await StepsAsync(username, ct: ct)).Select(i => i.Id).ToHashSet();
        var ticked = await _db.RoadmapProgress.Where(p => p.Username == username)
            .Select(p => p.RoadmapItemId).ToListAsync(ct);
        mine.IntersectWith(ticked);
        return mine;
    }

    /// <summary>The day this newcomer was paired with a mentor — the day their deadlines count from — or null
    /// when they have no pairing.</summary>
    public async Task<DateTime?> PairedAtAsync(string username, CancellationToken ct = default) =>
        await _db.MentorAssignments.Where(a => a.NewcomerUsername == username)
            .Select(a => (DateTime?)a.AssignedAt).FirstOrDefaultAsync(ct);

    /// <summary>How many of one newcomer's steps are past their deadline and not ticked.</summary>
    public async Task<int> OverdueAsync(string username, DateTime nowUtc, CancellationToken ct = default)
    {
        if (await PairedAtAsync(username, ct) is not { } pairedAt) return 0;
        return RoadmapDeadline.CountOverdue(await StepsAsync(username, ct: ct), await DoneAsync(username, ct), pairedAt, nowUtc);
    }

    /// <summary>How far along one newcomer is, counted over their own steps.</summary>
    public async Task<(int Done, int Total)> CountsAsync(string username, CancellationToken ct = default)
    {
        var steps = await StepsAsync(username, ct: ct);
        var ticked = await _db.RoadmapProgress.Where(p => p.Username == username)
            .Select(p => p.RoadmapItemId).ToListAsync(ct);
        var done = ticked.ToHashSet();
        return (steps.Count(i => done.Contains(i.Id)), steps.Count);
    }
}
