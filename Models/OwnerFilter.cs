namespace ITKnowledgeBase.Models;

/// <summary>View model for the _OwnerFilter partial: the owners to offer (login id or N/A, and the name to show)
/// and the one picked, if any.</summary>
public record OwnerFilter(IEnumerable<(string Value, string Label)> Options, string? Selected);
