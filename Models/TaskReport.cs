using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// A recurring report / record kept by the team (e.g. Azure Consumption,
/// Weekly Backup, Hardware Inventory). Grouped by Category, with attachments.
/// </summary>
public class TaskReport : IContentItem, IOwnedItem
{
    public int Id { get; set; }

    [Required(ErrorMessage = "{0} is required."), StringLength(200)]
    [Display(Name = "Title")]
    public string Title { get; set; } = string.Empty;

    /// <summary>Grouping/tag such as "Azure", "Backup", "Inventory", "Licensing".</summary>
    [Required(ErrorMessage = "{0} is required."), StringLength(80)]
    [Display(Name = "Category")]
    public string Category { get; set; } = string.Empty;

    [StringLength(400)]
    [Mandatory]
    [Display(Name = "Short summary")]
    public string? Summary { get; set; }

    [Display(Name = "Thumbnail image")]
    public string? ThumbnailUrl { get; set; }

    /// <summary>Rich HTML body: what the report covers, where it lives, how it's produced.</summary>
    [Mandatory]
    [Display(Name = "Details")]
    public string? ContentHtml { get; set; }

    [StringLength(300)]
    [Display(Name = "Tags")]
    public string? Tags { get; set; }

    public int ViewCount { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastReviewedAt { get; set; }

    /// <summary>Draft (false) or published (true). Drafts are visible only to editors.</summary>
    public bool IsPublished { get; set; } = true;

    /// <summary>Login id (AppUser.Username) of the person responsible for this task or report, or <c>N/A</c> (see <c>OwnerRef</c>).
    /// Defaults to its creator.</summary>
    [Mandatory]
    [StringLength(80)]
    [Display(Name = "Owner")]
    public string? OwnerUsername { get; set; }

    [Display(Name = "Related project")]
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }
}
