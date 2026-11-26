namespace ITKnowledgeBase.Models;

/// <summary>The one named user who approves changes on a dashboard card (a content type from
/// <c>ContentTypes.All</c>). A card without a row is approved by any admin — the default. Owned by
/// <c>ApprovalService</c>; set on Account &amp; settings → Permissions.</summary>
public class CardApprover
{
    /// <summary>The card's content type, e.g. "Solution" or "Request". The key.</summary>
    public string Card { get; set; } = "";

    /// <summary>The approver's username (lower-case). Admin or not.</summary>
    public string ApproverUsername { get; set; } = "";
}
