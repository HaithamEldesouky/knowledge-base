namespace ITKnowledgeBase.Models;

/// <summary>A single user's completion of one roadmap step. Presence of a row = completed.</summary>
public class RoadmapProgress
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public int RoadmapItemId { get; set; }
    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;
}
