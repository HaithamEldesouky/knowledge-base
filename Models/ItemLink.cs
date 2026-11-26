using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// An optional, directionless cross-link between any two content items
/// (Project / Solution / Script / TaskReport / FAQ). Shown as "Related items" on
/// both ends. Links are never required — an item may have none.
/// </summary>
public class ItemLink
{
    public int Id { get; set; }

    [Required, StringLength(20)] public string FromType { get; set; } = string.Empty;
    public int FromId { get; set; }

    [Required, StringLength(20)] public string ToType { get; set; } = string.Empty;
    public int ToId { get; set; }

    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Resolved related item for display (the far end of a link).</summary>
public record RelatedItem(int LinkId, string Type, int Id, string Title, string Url);

/// <summary>A link-search hit (used by the editor's "add link" picker).</summary>
public record LinkSearchItem(string Type, int Id, string Title);

/// <summary>View-model for the shared _RelatedItems panel.</summary>
public record RelatedPanel(string Type, int Id, bool CanEdit);
