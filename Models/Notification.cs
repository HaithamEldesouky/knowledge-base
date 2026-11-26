using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>An in-app notification for a user (currently: being @mentioned in a note).</summary>
public class Notification
{
    public int Id { get; set; }

    /// <summary>Recipient login id (AppUser.Username).</summary>
    [Required, StringLength(80)]
    public string Username { get; set; } = string.Empty;

    [Required, StringLength(400)]
    public string Text { get; set; } = string.Empty;

    [StringLength(300)]
    public string? Url { get; set; }

    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
