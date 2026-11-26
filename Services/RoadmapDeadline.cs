using ITKnowledgeBase.Models;

namespace ITKnowledgeBase.Services;

/// <summary>
/// The deadline rules for roadmap steps, in one place. A step carries a <see cref="RoadmapItem.DueOffsetDays"/>;
/// a newcomer's due date for it is the day they were paired with a mentor plus that offset, and the step is
/// <b>overdue</b> once that day has passed without it being ticked. A newcomer who has not been paired has no
/// start date, so their steps show the offset ("within 7 days of pairing") but no calendar date and are never overdue.
/// Dates are whole days (UTC), so a step due today is not yet late.
/// </summary>
public static class RoadmapDeadline
{
    /// <summary>The day the step is due for a newcomer paired on <paramref name="pairedAt"/>, or null when there is
    /// no deadline or no pairing.</summary>
    public static DateTime? DueOn(RoadmapItem step, DateTime? pairedAt) =>
        step.DueOffsetDays is int days && pairedAt is { } start ? start.Date.AddDays(days) : null;

    /// <summary>Past its due day and not done.</summary>
    public static bool IsOverdue(DateTime? due, bool done, DateTime nowUtc) =>
        !done && due is { } d && nowUtc.Date > d.Date;

    /// <summary>How many of <paramref name="steps"/> are overdue for this newcomer.</summary>
    public static int CountOverdue(IEnumerable<RoadmapItem> steps, ISet<int> doneIds, DateTime? pairedAt, DateTime nowUtc) =>
        steps.Count(s => IsOverdue(DueOn(s, pairedAt), doneIds.Contains(s.Id), nowUtc));

    /// <summary>"Due 24 Oct", "Due today", "Overdue by 3 days (was 24 Oct)", "Done (due 24 Oct)", or — before pairing — "Due within 7 days
    /// of pairing". Null when the step has no deadline.</summary>
    public static string? Describe(RoadmapItem step, DateTime? pairedAt, bool done, DateTime nowUtc)
    {
        if (step.DueOffsetDays is not int days) return null;
        if (DueOn(step, pairedAt) is not { } due) return $"Due within {days} day{(days == 1 ? "" : "s")} of pairing";
        if (done) return $"Done (due {due:dd MMM})";
        var late = (nowUtc.Date - due.Date).Days;
        if (late > 0) return $"Overdue by {late} day{(late == 1 ? "" : "s")} (was {due:dd MMM})";
        return late == 0 ? "Due today" : $"Due {due:dd MMM}";
    }
}
