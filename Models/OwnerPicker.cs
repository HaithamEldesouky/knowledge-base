namespace ITKnowledgeBase.Models;

/// <summary>View model for the _OwnerSelect partial: a mandatory owner dropdown (every user, plus an
/// explicit "N/A — no owner"). <paramref name="InputName"/> is the full posted name, e.g. "Project.OwnerUsername".</summary>
public record OwnerPicker(string InputName, string Label, string? Value, IEnumerable<AppUser> Users, string? Help = null);
