using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>An admin's pairing of one newcomer with the mentor who follows their roadmap. A
/// newcomer has at most one mentor; reassigning replaces the row, so the email bookkeeping below
/// starts again for the new mentor.</summary>
public class MentorAssignment
{
    public int Id { get; set; }

    [Required, StringLength(80)]
    public string MentorUsername { get; set; } = string.Empty;

    [Required, StringLength(80)]
    public string NewcomerUsername { get; set; } = string.Empty;

    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Comma-separated roadmap step ids the mentor has already been told about, so a
    /// step unticked and ticked again does not mail them twice.</summary>
    [StringLength(2000)]
    public string NotifiedStepIds { get; set; } = string.Empty;

    /// <summary>When the 100% handover mail went out. Set once, so unticking and re-ticking the
    /// last step does not send it again.</summary>
    public DateTime? HandoverEmailedAt { get; set; }

    /// <summary>When the mentor confirmed the handover; null while it is still open.</summary>
    public DateTime? HandoverConfirmedAt { get; set; }
}
