using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// A downloadable file attached to a Project, Solution or Script.
/// The bytes live under App_Data/uploads (served at /media); this row keeps
/// the original file name and metadata so downloads restore the real name.
/// </summary>
public class Attachment
{
    public int Id { get; set; }

    /// <summary>"Project", "Solution" or "Script".</summary>
    [Required, StringLength(20)]
    public string OwnerType { get; set; } = string.Empty;

    public int OwnerId { get; set; }

    [Required, StringLength(260)]
    public string FileName { get; set; } = string.Empty;

    /// <summary>Public URL of the stored bytes, e.g. /media/xxxx.zip.</summary>
    [Required]
    public string Url { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    [StringLength(150)]
    public string? ContentType { get; set; }

    public string? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Extracted plain text (PDF / Word / text files) for full-text search. Null if not extractable.</summary>
    public string? TextContent { get; set; }
}
