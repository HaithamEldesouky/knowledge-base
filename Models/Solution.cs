using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// A documented fix / knowledge article for a recurring issue
/// (e.g. Network Issue, Teams Issue). Grouped by Category.
/// </summary>
public class Solution : IContentItem
{
    public int Id { get; set; }

    [Required(ErrorMessage = "{0} is required.")]
    [StringLength(200)]
    [Display(Name = "Title")]
    public string Title { get; set; } = string.Empty;

    /// <summary>Grouping/tag such as "Network", "Teams", "Printing".</summary>
    [Required(ErrorMessage = "{0} is required.")]
    [StringLength(80)]
    [Display(Name = "Category")]
    public string Category { get; set; } = string.Empty;

    [StringLength(400)]
    [Mandatory]
    [Display(Name = "Short summary")]
    public string? Summary { get; set; }

    /// <summary>Relative URL of the card thumbnail image, e.g. /media/xxxx.png.</summary>
    [Display(Name = "Thumbnail image")]
    public string? ThumbnailUrl { get; set; }

    /// <summary>Rich HTML body: symptoms, cause, step-by-step resolution.</summary>
    [Mandatory]
    [Display(Name = "Details")]
    public string? ContentHtml { get; set; }

    /// <summary>Free-form comma-separated tags.</summary>
    [StringLength(300)]
    [Display(Name = "Tags")]
    public string? Tags { get; set; }

    /// <summary>How many Service Desk tickets this fix resolved. Orders the Solutions list
    /// ("Most common", the default sort); null = not counted, listed after the counted ones.</summary>
    [Range(0, 1_000_000, ErrorMessage = "{0} must be between {1} and {2}.")]
    [Display(Name = "Tickets resolved")]
    public int? TicketCount { get; set; }

    public int ViewCount { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastReviewedAt { get; set; }

    /// <summary>Draft (false) or published (true). Drafts are visible only to editors.</summary>
    public bool IsPublished { get; set; } = true;

    /// <summary>Optional link to a related project.</summary>
    [Display(Name = "Related project")]
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }

    /// <summary>Scripts linked to this solution.</summary>
    public List<Script> Scripts { get; set; } = new();
}
