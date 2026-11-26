using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>A per-user pinned item (Project/Solution/Script/TaskReport).</summary>
public class Favorite
{
    public int Id { get; set; }

    [Required, StringLength(80)]
    public string Username { get; set; } = string.Empty;

    [Required, StringLength(20)]
    public string ItemType { get; set; } = string.Empty; // Project | Solution | Script | TaskReport

    public int ItemId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
