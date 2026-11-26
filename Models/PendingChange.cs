using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// A change a non-admin submitted that is waiting for an admin's decision. The change is not
/// applied to the live content: the payload holds what the submitter wanted, so approving it
/// replays the change and rejecting it throws it away. One change may be pending per target
/// item; a newer submission supersedes the older one.
/// </summary>
public class PendingChange
{
    public int Id { get; set; }

    /// <summary>What kind of thing changes: a content type (Project/Solution/Script/TaskReport),
    /// or "Attachment", "Comment", "Link".</summary>
    [Required, StringLength(20)]
    public string ChangeType { get; set; } = string.Empty;

    /// <summary>"Create", "Update" or "Delete".</summary>
    [Required, StringLength(10)]
    public string Action { get; set; } = string.Empty;

    /// <summary>The content item the change is about — what carries the "Pending approval"
    /// badge. Empty with <see cref="TargetId"/> 0 when a brand-new item is being created.</summary>
    [StringLength(20)]
    public string TargetType { get; set; } = string.Empty;

    public int TargetId { get; set; }

    /// <summary>Human label for the queue (the item's title at submission time).</summary>
    [StringLength(260)]
    public string Title { get; set; } = string.Empty;

    /// <summary>JSON of the submitted state (the fields to write, or the row to add/remove).</summary>
    [Required]
    public string PayloadJson { get; set; } = "{}";

    /// <summary>JSON of the live state at submission time, for the diff view. Null on a create.</summary>
    public string? BeforeJson { get; set; }

    [StringLength(120)]
    public string SubmittedBy { get; set; } = string.Empty;

    [StringLength(80)]
    public string SubmittedByUsername { get; set; } = string.Empty;

    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;

    /// <summary>One of <see cref="PendingStatus"/>.</summary>
    [Required, StringLength(12)]
    public string Status { get; set; } = PendingStatus.Pending;

    [StringLength(120)]
    public string? ReviewedBy { get; set; }

    public DateTime? ReviewedAt { get; set; }

    /// <summary>Why it was rejected. Required on a rejection.</summary>
    [StringLength(500)]
    public string? Reason { get; set; }

    /// <summary>Did the approver correct the submission before approving it (Edit then approve)?
    /// Recorded so the queue's Recent decisions says "Approved with edits by X", as the author's
    /// bell and mail already do.</summary>
    public bool EditedBeforeApproval { get; set; }
}

/// <summary>The states a <see cref="PendingChange"/> moves through.</summary>
public static class PendingStatus
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";

    /// <summary>Replaced by a newer submission for the same item, so never decided.</summary>
    public const string Superseded = "Superseded";
}
