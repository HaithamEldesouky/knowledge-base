namespace ITKnowledgeBase.Models;

/// <summary>The members every content entity (Project, Solution, Script, TaskReport) shares, so
/// <see cref="ITKnowledgeBase.Services.ContentService"/> can create/update/delete any of them.
/// Getter-only and explicitly implemented members are not mapped by EF.</summary>
public interface IContentItem
{
    int Id { get; }
    string Title { get; }

    /// <summary>Draft (false) or published (true). An approved change always publishes.</summary>
    bool IsPublished { get; set; }
    string? ThumbnailUrl { get; set; }
    int ViewCount { get; }
    string? CreatedBy { get; set; }
    string? UpdatedBy { get; set; }
    DateTime CreatedAt { get; set; }
    DateTime UpdatedAt { get; set; }

    /// <summary>When someone last confirmed the item is still right without editing it (Audit →
    /// Mark as reviewed). Null = never. See <see cref="ITKnowledgeBase.Services.ReviewService"/>.</summary>
    DateTime? LastReviewedAt { get; set; }
}
