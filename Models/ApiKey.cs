using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;

namespace ITKnowledgeBase.Models;

/// <summary>A named API key. Several can exist so a single tool can be revoked without
/// breaking the others. Auth matches the X-Api-Key header against any non-revoked key.
/// Only the key's SHA-256 hash is stored: the secret is shown once, when it is created.</summary>
public class ApiKey
{
    public int Id { get; set; }

    [Required, StringLength(80)]
    [Display(Name = "Key name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The secret value sent in the X-Api-Key header.
    /// Legacy plain-text column: no longer written, and emptied by the startup backfill
    /// once <see cref="KeyHash"/> holds its hash.</summary>
    [Required, StringLength(100)]
    public string Key { get; set; } = string.Empty;

    /// <summary><see cref="Hash"/> of the secret; auth compares the hashed header against it.</summary>
    [StringLength(64)]
    public string? KeyHash { get; set; }

    public bool Revoked { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }

    /// <summary>Lower-case hex SHA-256 of a key. Unsalted is enough: generated keys carry 192 random bits.</summary>
    public static string Hash(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
}
