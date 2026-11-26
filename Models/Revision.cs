using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// A point-in-time snapshot of an entity's editable fields, captured on each
/// save so edits can be reviewed and restored.
/// </summary>
public class Revision
{
    public int Id { get; set; }

    /// <summary>"Project", "Solution", "Script" or "TaskReport".</summary>
    [Required, StringLength(20)]
    public string EntityType { get; set; } = string.Empty;

    public int EntityId { get; set; }

    /// <summary>Human label for the list (the entity's title/name at save time).</summary>
    [StringLength(260)]
    public string Title { get; set; } = string.Empty;

    /// <summary>JSON snapshot of the editable fields.</summary>
    [Required]
    public string SnapshotJson { get; set; } = string.Empty;

    /// <summary>Who replaced this state with the next one, and when (the edit that captured it).</summary>
    public string? EditedBy { get; set; }
    public DateTime EditedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Who wrote the snapshotted state, and when: the item's UpdatedBy/UpdatedAt at
    /// capture time. This is the version's author, shown as "Last edited by" for it.</summary>
    public string? SavedBy { get; set; }
    public DateTime SavedAt { get; set; }
}
