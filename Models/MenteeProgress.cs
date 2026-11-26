namespace ITKnowledgeBase.Models;

/// <summary>One assigned newcomer's place on the roadmap, as their mentor (or an admin) sees it.
/// Counts cover the active steps only, the same ones the newcomer's own checklist shows; <paramref name="Overdue"/>
/// is how many of them are past their deadline and not ticked.</summary>
public sealed record MenteeProgress(MentorAssignment Assignment, string NewcomerName, string MentorName, int Done, int Total, int Overdue = 0)
{
    public int Percent => Total == 0 ? 0 : (int)Math.Round(100.0 * Done / Total);
    public bool AllDone => Total > 0 && Done == Total;
}
