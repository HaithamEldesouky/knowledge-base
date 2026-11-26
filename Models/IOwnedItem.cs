namespace ITKnowledgeBase.Models;

/// <summary>A content item with an owner: the person responsible for it, a login id or <c>N/A</c>
/// (see <c>OwnerRef</c>). Projects and tasks and reports carry one; their lists filter on it.</summary>
public interface IOwnedItem
{
    string? OwnerUsername { get; set; }
}
