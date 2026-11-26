using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Account;

public partial class SettingsModel
{
    public async Task<IActionResult> OnPostAddUserAsync()
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var username = (NewUsername ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(username))
            TempData["Err"] = "Username is required.";
        else if (await _db.Users.FindAsync(username) is not null)
            TempData["Err"] = $"User '{username}' already exists.";
        else if (!string.IsNullOrWhiteSpace(NewTempPassword) && PasswordPolicy.Validate(NewTempPassword) is { } refused)
            TempData["Err"] = refused;
        else
        {
            var temp = string.IsNullOrWhiteSpace(NewTempPassword) ? TempPassword : NewTempPassword!;
            var user = new AppUser
            {
                Username = username,
                DisplayName = string.IsNullOrWhiteSpace(NewDisplayName) ? username : NewDisplayName!.Trim(),
                Email = string.IsNullOrWhiteSpace(NewEmail) ? null : NewEmail!.Trim(),
                PasswordHash = PasswordHasher.Hash(temp),
                MustChangePassword = true,
                CreatedAt = DateTime.UtcNow
            };
            user.SetCapabilities(NewIsAdmin, NewCanRead, NewCanWrite, NewCanDelete, NewIsMentor);
            _db.Users.Add(user);
            await _db.SaveChangesAsync();
            TempData["Msg"] = $"User '{username}' added with a temporary password ({Describe(user)}).";
        }
        return RedirectToPage(new { tab = "Users" });
    }

    /// <summary>Delete an account. What they authored stays as it is, with their name on it —
    /// <see cref="UserDeletionService"/> holds the rule and says which projects still name them.</summary>
    public async Task<IActionResult> OnPostDeleteUserAsync(string username)
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var result = await _deletions.DeleteAsync(username);
        if (!result.Deleted)
            TempData["Err"] = result.Error;
        else
        {
            var note = result.NowUnowned.Count == 0 ? "" :
                $" Their projects, tasks and reports are now set to N/A — assign a new owner on each Edit page: {string.Join(", ", result.NowUnowned)}.";
            TempData["Msg"] = $"User '{username}' deleted. Their name stays on everything they wrote.{note}";
        }
        return RedirectToPage(new { tab = "Users" });
    }

    public async Task<IActionResult> OnPostResetPasswordAsync(string username)
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var u = await _db.Users.FindAsync((username ?? "").Trim().ToLowerInvariant());
        if (u is not null)
        {
            u.PasswordHash = PasswordHasher.Hash(TempPassword);
            u.MustChangePassword = true;
            await _db.SaveChangesAsync();
            TempData["Msg"] = $"Password for '{u.Username}' reset to the temporary password. They must change it at next sign-in.";
        }
        return RedirectToPage(new { tab = "Users" });
    }

    /// <summary>Set one user's capabilities. Ticking Admin grants all of them.</summary>
    public async Task<IActionResult> OnPostSetCapabilitiesAsync(string username, string? email, bool isAdmin,
        bool canRead, bool canWrite, bool canDelete, bool isMentor)
    {
        if (!RequireAdmin(out var redirect)) return redirect!;
        var u = await _db.Users.FindAsync((username ?? "").Trim().ToLowerInvariant());
        if (u is null) return RedirectToPage(new { tab = "Users" });

        if (u.Role == "Admin" && !isAdmin && await _db.Users.CountAsync(x => x.Role == "Admin") <= 1)
            TempData["Err"] = "Cannot demote the last admin.";
        else
        {
            var stampBefore = u.SecurityStamp;
            u.SetCapabilities(isAdmin, canRead, canWrite, canDelete, isMentor);
            u.Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
            // An Approver needs Write and Read (SetApproverAsync, #345): without them the card's
            // changes would wait for nobody, so the card goes back to "Any admin" (ADR 0007).
            var cleared = new List<CardApprover>();
            if (!u.CanRead || !u.CanWrite)
            {
                cleared = await _db.CardApprovers.Where(a => a.ApproverUsername == u.Username).ToListAsync();
                _db.CardApprovers.RemoveRange(cleared);
            }
            await _db.SaveChangesAsync();
            TempData["Msg"] = u.SecurityStamp != stampBefore
                ? $"'{u.Username}': {Describe(u)}. Their open sessions were ended."
                : $"'{u.Username}': saved.";
            if (cleared.Count > 0)
                TempData["Msg"] += $" They no longer approve {string.Join(", ", cleared.Select(a => CardLabel(a.Card)))}; any admin does now.";
        }
        return RedirectToPage(new { tab = "Users" });
    }

    /// <summary>The granted capabilities as a readable list, for the confirmation message.</summary>
    private static string Describe(AppUser u)
    {
        if (u.Role == "Admin") return "Admin (all capabilities)";
        var granted = new List<string>();
        if (u.CanRead) granted.Add("Read");
        if (u.CanWrite) granted.Add("Write");
        if (u.CanDelete) granted.Add("Delete");
        if (u.IsMentor) granted.Add("Mentor");
        return granted.Count == 0 ? "no capabilities" : string.Join(" + ", granted);
    }
}
