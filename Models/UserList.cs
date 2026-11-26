using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>A personal, named collection of KB items owned by one user
/// (e.g. "New-hire setup", "Incident response"). Private to that user.</summary>
public class UserList
{
    public int Id { get; set; }

    /// <summary>Owner login id (AppUser.Username).</summary>
    [Required, StringLength(80)]
    public string Username { get; set; } = string.Empty;

    [Required, StringLength(100)]
    [Display(Name = "List name")]
    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<UserListItem> Items { get; set; } = new();
}

/// <summary>One KB item placed in a <see cref="UserList"/>.</summary>
public class UserListItem
{
    public int Id { get; set; }
    public int ListId { get; set; }
    public UserList? List { get; set; }

    [Required, StringLength(20)]
    public string ItemType { get; set; } = string.Empty;
    public int ItemId { get; set; }

    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A resolved list item for display.</summary>
public record ListItemView(int ListItemId, string Type, int Id, string Title, string Url);

/// <summary>A user's list with a resolved item count (for menus / overview).</summary>
public record UserListSummary(int Id, string Name, int Count, bool ContainsCurrentItem);

/// <summary>View-model for the shared "Save to list" button on a details page.</summary>
public record AddToListPanel(string Type, int Id);
