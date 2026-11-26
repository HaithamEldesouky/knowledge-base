namespace ITKnowledgeBase.Models;

/// <summary>View model for the _VersionSwitcher partial: the item's versions (newest first),
/// the one on screen, and whether the viewer may restore it.</summary>
public record VersionSwitcher(string ItemType, int ItemId, IReadOnlyList<ItemVersion> Versions, ItemVersion Shown, bool CanRestore);
