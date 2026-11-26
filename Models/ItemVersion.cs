namespace ITKnowledgeBase.Models;

/// <summary>One version of a content item: a captured revision, or the live state when
/// <see cref="RevisionId"/> is null. <see cref="Changed"/> names the fields that differ from
/// the version before it; it is empty for the oldest recorded version.</summary>
public record ItemVersion(int Number, int? RevisionId, string? SavedBy, DateTime SavedAt, IReadOnlyList<string> Changed)
{
    public bool IsCurrent => RevisionId is null;
}
