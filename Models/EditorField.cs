namespace ITKnowledgeBase.Models;

/// <summary>View model for the reusable _RichEditor partial. <paramref name="Required"/> draws the red * on the label.</summary>
public record EditorField(string FieldId, string InputName, string? Html, string? Label = null, bool Required = false);
