using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// A ready-to-run script for a common task/issue. Lives in its own tab,
/// but can optionally be linked to a Solution.
/// </summary>
public class Script : IContentItem
{
    public int Id { get; set; }

    [Required(ErrorMessage = "{0} is required.")]
    [StringLength(200)]
    [Display(Name = "Title")]
    public string Title { get; set; } = string.Empty;

    [StringLength(500)]
    [Mandatory]
    [Display(Name = "Description")]
    public string? Description { get; set; }

    /// <summary>Relative URL of the card thumbnail image, e.g. /media/xxxx.png.</summary>
    [Display(Name = "Thumbnail image")]
    public string? ThumbnailUrl { get; set; }

    /// <summary>Language for syntax highlighting (powershell, bash, python, cmd, sql...).</summary>
    [Required(ErrorMessage = "{0} is required.")]
    [StringLength(40)]
    [Display(Name = "Language")]
    public string Language { get; set; } = "powershell";

    [Required(ErrorMessage = "{0} is required.")]
    [Display(Name = "Code")]
    public string Code { get; set; } = string.Empty;

    /// <summary>Free-form comma-separated tags.</summary>
    [StringLength(300)]
    [Display(Name = "Tags")]
    public string? Tags { get; set; }

    public int ViewCount { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    /// <summary>Optional link to a related solution.</summary>
    [Display(Name = "Related solution")]
    public int? SolutionId { get; set; }
    public Solution? Solution { get; set; }

    /// <summary>Optional link to a related project.</summary>
    [Display(Name = "Related project")]
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastReviewedAt { get; set; }

    /// <summary>Draft (false) or published (true). Drafts are visible only to editors.</summary>
    public bool IsPublished { get; set; } = true;

    /// <summary>When set, the "Run" launcher self-elevates via a UAC prompt before running.</summary>
    [Display(Name = "Runs as administrator")]
    public bool RunAsAdmin { get; set; }
}
