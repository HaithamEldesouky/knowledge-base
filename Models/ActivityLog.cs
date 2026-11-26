using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>An audit entry: who did what, to which item, when.</summary>
public class ActivityLog
{
    public int Id { get; set; }
    public DateTime When { get; set; } = DateTime.UtcNow;

    [StringLength(120)]
    public string UserName { get; set; } = string.Empty;

    [StringLength(20)]
    public string Action { get; set; } = string.Empty;   // Created | Updated | Deleted | Restored | Submitted | Approved | Rejected

    [StringLength(20)]
    public string EntityType { get; set; } = string.Empty; // Project | Solution | Script | TaskReport | Attachment | Comment | Link

    public int EntityId { get; set; }

    [StringLength(260)]
    public string Title { get; set; } = string.Empty;

    /// <summary>Extra context for the entry — the rejection reason, or who submitted a change
    /// an admin decided on. Null when the action speaks for itself.</summary>
    [StringLength(500)]
    public string? Details { get; set; }
}
