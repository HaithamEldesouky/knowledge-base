namespace ITKnowledgeBase.Models;

/// <summary>View model for the _Comments partial.</summary>
public record CommentPanel(string ItemType, int ItemId, List<Comment> Comments, string CurrentUser, bool IsAdmin);
