using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// One step in the newcomer "Get started" roadmap. Admin/mentor-defined and ordered, with
/// its own page (rich body + attachments owned as <c>OwnerType = "RoadmapItem"</c>); each
/// user tracks their own completion via <see cref="RoadmapProgress"/>. Not a content item:
/// step edits save through RoadmapService directly and never need approval.
/// <para>A row is one of three things, decided by <see cref="NewcomerUsername"/> and
/// <see cref="TemplateItemId"/>: a <b>template</b> step everyone starts from (both null), one
/// newcomer's <b>override</b> of a template step (both set — it replaces that step on their
/// roadmap, or hides it when <see cref="IsActive"/> is false), or an <b>extra</b> step added just
/// for them (only the username set). <c>RoadmapPlan</c> resolves the three into one checklist.</para>
/// </summary>
public class RoadmapItem : IFeaturedVideo
{
    public int Id { get; set; }

    [Required]
    [StringLength(200)]
    [Display(Name = "Step")]
    public string Title { get; set; } = string.Empty;

    [StringLength(1000)]
    [Display(Name = "Details")]
    public string? Description { get; set; }

    /// <summary>Rich body shown on the step's own page (sanitised HTML; inline images/video).</summary>
    public string? ContentHtml { get; set; }

    /// <summary>Featured video shown above the step body: a /media upload or an external https link.</summary>
    [StringLength(1000)]
    [Display(Name = "Featured video")]
    public string? VideoUrl { get; set; }

    /// <summary>WebVTT captions for <see cref="VideoUrl"/>, uploaded under /media.</summary>
    [StringLength(500)]
    public string? VideoCaptionsUrl { get; set; }

    /// <summary>Plain text derived from the captions on save (shown under the video).</summary>
    public string? VideoTranscript { get; set; }

    /// <summary>Length in seconds, read from the video's metadata in the browser (null for a link).</summary>
    public int? VideoDurationSeconds { get; set; }

    /// <summary>Legacy: steps used to carry a single outbound link. They now hold their material in
    /// <see cref="ContentHtml"/> and their attachments, so nothing reads or writes this. Kept only so
    /// the column — and the values already in it — survive.</summary>
    [StringLength(500)]
    public string? Url { get; set; }

    /// <summary>Optional grouping heading, e.g. "First day", "First week".</summary>
    [StringLength(100)]
    [Display(Name = "Stage / group")]
    public string? Stage { get; set; }

    [Display(Name = "Order")]
    public int SortOrder { get; set; }

    /// <summary>The deadline, in days after the newcomer was paired with a mentor: their due date for this step is
    /// that pairing date plus this many days (<see cref="ITKnowledgeBase.Services.RoadmapDeadline"/>). Every step
    /// should have one; a step saved before deadlines existed reads null until someone sets it.</summary>
    [Range(1, 365, ErrorMessage = "The deadline must be between 1 and 365 days.")]
    [Display(Name = "Due (days after pairing)")]
    public int? DueOffsetDays { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Null for a template step, which every newcomer starts from. Set to a username when
    /// the step belongs to that newcomer alone — either an override of a template step or an extra
    /// step their mentor added for them.</summary>
    [StringLength(80)]
    public string? NewcomerUsername { get; set; }

    /// <summary>The template step this row replaces on one newcomer's roadmap, or null when the row
    /// is itself a template step or an extra step. Always paired with <see cref="NewcomerUsername"/>.</summary>
    public int? TemplateItemId { get; set; }

    /// <summary>A step everyone gets, as opposed to one tailored to a single newcomer.</summary>
    public bool IsTemplate => NewcomerUsername is null;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
