using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// One entry in the <b>Queue</b>: a kind of ticket the team receives, and the standing
/// instruction for handling it — an approval chain, a transfer to another team, or
/// whatever that kind of request needs. A hundred Microsoft 365 tickets, one Request.
/// <para>
/// "Ticket" deliberately stays out of this vocabulary so it keeps meaning a specific
/// request in ServiceDesk Plus. The UI label for the area is <b>Queue</b>; the type is
/// Request, so <c>ContentTypes.DetailsUrl</c> resolves to /Requests/Details/{id}.
/// </para>
/// </summary>
public class Request : IContentItem
{
    public int Id { get; set; }

    /// <summary>The kind of request, as somebody raising it would describe it.</summary>
    [Required(ErrorMessage = "Title is required.")]
    [StringLength(200)]
    [Display(Name = "Request type")]
    public string Title { get; set; } = string.Empty;

    /// <summary>Grouping such as "Subscriptions", "Access", "Hardware".</summary>
    [Required, StringLength(80)]
    [Display(Name = "Category")]
    public string Category { get; set; } = string.Empty;

    /// <summary>
    /// The one line somebody scanning the Queue needs: who this goes to.
    /// Plain text rather than an approver list, because handling varies — an approval
    /// chain on one entry ("Approval: A → B → C"), a routing target on the next
    /// ("Transfer to: Internal Applications team"). A structured chain would sit empty
    /// on every entry that is a transfer.
    /// </summary>
    [StringLength(300)]
    [Display(Name = "Handling")]
    public string? Handling { get; set; }

    /// <summary>The ServiceDesk Plus template this is raised under, where one is prescribed.</summary>
    [StringLength(200)]
    [Display(Name = "ServiceDesk Plus template")]
    public string? TemplateName { get; set; }

    [StringLength(400)]
    [Display(Name = "Short summary")]
    public string? Summary { get; set; }

    [Display(Name = "Thumbnail image")]
    public string? ThumbnailUrl { get; set; }

    /// <summary>Rich HTML body: the steps, what to check, what to do on rejection.</summary>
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

    /// <summary>Pinned entries open the Queue (★, before every other card, whatever the sort) —
    /// for the few processes the team must never miss, such as the Allocation lists.</summary>
    [Display(Name = "Pin to the top of the Queue")]
    public bool IsPinned { get; set; }

    /// <summary>Draft (false) or published (true). Drafts are visible only to editors.</summary>
    public bool IsPublished { get; set; } = true;
}
