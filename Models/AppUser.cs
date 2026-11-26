using System.ComponentModel.DataAnnotations;

namespace ITKnowledgeBase.Models;

/// <summary>A local login account and the capabilities it holds. Capabilities are per-user and
/// global (they are not scoped to a section or an item); <see cref="Role"/> is kept as the
/// account's label and as the store of admin-ness, since an admin holds every capability.</summary>
public class AppUser
{
    [Key]
    [StringLength(80)]
    public string Username { get; set; } = string.Empty;

    [StringLength(120)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>"Admin" (full rights, and the only approver), "Editor" or "Viewer". The finer
    /// grants live in the capability flags below; only "Admin" carries rights of its own.</summary>
    [StringLength(20)]
    public string Role { get; set; } = "Editor";

    /// <summary>Where approval mail reaches this person. Blank means they get the in-app bell only.</summary>
    [StringLength(200), EmailAddress]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    /// <summary>May see content. Withdrawing it suspends access without deleting the account.</summary>
    [Display(Name = "Read")]
    public bool CanRead { get; set; } = true;

    /// <summary>May create and edit content.</summary>
    [Display(Name = "Write")]
    public bool CanWrite { get; set; }

    /// <summary>May delete content. A non-admin delete still goes through approval.</summary>
    [Display(Name = "Delete")]
    public bool CanDelete { get; set; }

    /// <summary>May carry out newcomer duties. Grants nothing on the main KB.</summary>
    [Display(Name = "Mentor")]
    public bool IsMentor { get; set; }

    /// <summary>PBKDF2 hash: {iterations}.{saltB64}.{hashB64}.</summary>
    [Required]
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Copied into the sign-in cookie; <c>SessionValidator</c> rejects a cookie whose
    /// stamp no longer matches. Empty until the first bump, which is also what a cookie issued
    /// before stamps existed carries.</summary>
    [StringLength(40)]
    public string SecurityStamp { get; set; } = string.Empty;

    /// <summary>True while the account is still on the temporary password. Setting it (an admin's
    /// password reset) bumps <see cref="SecurityStamp"/>, so every session signed in with the old
    /// password ends. The user's own password change clears it through <see cref="ChangePassword"/>,
    /// which bumps the stamp as well. EF reads and writes the backing field, so loading a row bumps
    /// nothing.</summary>
    public bool MustChangePassword
    {
        get => _mustChangePassword;
        set
        {
            if (value) BumpSecurityStamp();
            _mustChangePassword = value;
        }
    }
    private bool _mustChangePassword;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Apply a capability set, keeping <see cref="Role"/> in step. An admin holds every
    /// capability, so the flags are stored as granted for them too and nothing has to special-case
    /// admins when reading the account back. A real change bumps <see cref="SecurityStamp"/>, so
    /// the user's open sessions end and the next sign-in carries the new rights.</summary>
    public void SetCapabilities(bool admin, bool read, bool write, bool delete, bool mentor)
    {
        var before = (Role, CanRead, CanWrite, CanDelete, IsMentor);
        Role = admin ? "Admin" : write ? "Editor" : "Viewer";
        CanRead = admin || read;
        CanWrite = admin || write;
        CanDelete = admin || delete;
        IsMentor = admin || mentor;
        if (before != (Role, CanRead, CanWrite, CanDelete, IsMentor)) BumpSecurityStamp();
    }

    /// <summary>The user's own password change: stores the new hash, clears
    /// <see cref="MustChangePassword"/> and bumps <see cref="SecurityStamp"/>, so a session signed
    /// in with the old password (a stolen cookie, or someone who knew the temporary one) ends. The
    /// caller re-issues the current session's cookie with the new stamp.</summary>
    public void ChangePassword(string passwordHash)
    {
        PasswordHash = passwordHash;
        _mustChangePassword = false;
        BumpSecurityStamp();
    }

    /// <summary>End every session signed in before now: their cookies carry the old stamp.</summary>
    private void BumpSecurityStamp() => SecurityStamp = Guid.NewGuid().ToString("N");
}
