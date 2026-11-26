using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>
/// A row in the Contacts / ownership directory: which service or system is owned
/// by whom. Deliberately lightweight — a flat, searchable table, no rich content,
/// attachments, comments or history. Just "who do I contact for X".
/// </summary>
public class Contact
{
    public int Id { get; set; }

    [Required, StringLength(200)]
    [Display(Name = "Service / System")]
    public string ServiceName { get; set; } = string.Empty;

    [StringLength(200)]
    [Display(Name = "URL")]
    public string? Url { get; set; }

    [Required, StringLength(300)]
    [Display(Name = "Owner(s)")]
    public string Owners { get; set; } = string.Empty;

    [StringLength(80)]
    [Display(Name = "Category")]
    public string? Category { get; set; }

    [StringLength(500)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }

    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
