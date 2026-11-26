using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// A major internal tool / platform the IT team documents (e.g. SCVMM, MDT).
/// Shown as a card in the Projects grid; each has usage docs and build docs.
/// </summary>
public class Project : IContentItem, IFeaturedVideo, IOwnedItem
{
    public int Id { get; set; }

    [Required(ErrorMessage = "{0} is required.")]
    [StringLength(150)]
    [Display(Name = "Project name")]
    public string Name { get; set; } = string.Empty;

    string IContentItem.Title => Name;

    [StringLength(400)]
    [Mandatory]
    [Display(Name = "Short summary")]
    public string? Summary { get; set; }

    /// <summary>Legacy free-text owner (kept for old data; the UI now uses OwnerUsername).</summary>
    [StringLength(120)]
    public string? Owner { get; set; }

    /// <summary>Login id (AppUser.Username) of the project owner, or <c>N/A</c> (see <c>OwnerRef</c>) when it has none. The owner (plus the users in
    /// <see cref="Editors"/> and admins) may edit this project; the owner manages that list.</summary>
    [Mandatory]
    [StringLength(80)]
    [Display(Name = "Project owner")]
    public string? OwnerUsername { get; set; }

    /// <summary>Users the owner has allowed to edit this project.</summary>
    public List<ProjectEditor> Editors { get; set; } = new();

    /// <summary>Relative URL of the card thumbnail image, e.g. /media/xxxx.png.</summary>
    [Display(Name = "Thumbnail image")]
    public string? ThumbnailUrl { get; set; }

    /// <summary>Rich HTML: how to use the tool.</summary>
    [Mandatory]
    [Display(Name = "How to use")]
    public string? HowToUseHtml { get; set; }

    /// <summary>Rich HTML: how it was built / setup & configuration documentation.</summary>
    [Display(Name = "Build & setup documentation")]
    public string? BuildDocsHtml { get; set; }

    /// <summary>Featured video shown above the tabs: a /media upload or an external https link.</summary>
    [StringLength(1000)]
    [Display(Name = "Featured video")]
    public string? VideoUrl { get; set; }

    /// <summary>WebVTT captions for <see cref="VideoUrl"/>, uploaded under /media.</summary>
    [StringLength(500)]
    public string? VideoCaptionsUrl { get; set; }

    /// <summary>Plain text derived from the captions on save, so search matches what the video says.</summary>
    public string? VideoTranscript { get; set; }

    /// <summary>Length in seconds, read from the video's metadata in the browser (null for a link).</summary>
    public int? VideoDurationSeconds { get; set; }

    /// <summary>Free-form comma-separated tags.</summary>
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

    // Cross-links
    public List<Solution> Solutions { get; set; } = new();
    public List<Script> Scripts { get; set; } = new();
}
