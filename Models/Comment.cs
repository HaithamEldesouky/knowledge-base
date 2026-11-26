using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>A note/comment on a Project/Solution/Script/TaskReport.</summary>
public class Comment
{
    public int Id { get; set; }

    [Required, StringLength(20)]
    public string ItemType { get; set; } = string.Empty;

    public int ItemId { get; set; }

    [StringLength(120)]
    public string Author { get; set; } = string.Empty;

    [Required, StringLength(4000)]
    public string Body { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
