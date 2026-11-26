namespace ITKnowledgeBase.Models;

/// <summary>View model for the reusable _Attachments partial.</summary>
public record AttachmentPanel(string OwnerType, int OwnerId, List<Attachment> Items, bool CanEdit);
