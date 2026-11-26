using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>A user the project owner has allowed to edit a specific project.</summary>
public class ProjectEditor
{
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    /// <summary>Allowed editor's login id (AppUser.Username).</summary>
    [Required, StringLength(80)]
    public string Username { get; set; } = string.Empty;
}
