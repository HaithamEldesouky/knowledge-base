using System.Security.Claims;
using ITKnowledgeBase.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>Checks a sign-in cookie against the Users table on every request, so a deleted
/// account's open session stops working at once instead of living until the cookie expires.
/// A cookie whose <c>username</c> claim names no existing user is rejected and signed out.
/// So is one whose security stamp no longer matches the user's: a capability change or a new
/// password bumps <see cref="Models.AppUser.SecurityStamp"/>, which ends the old sessions.</summary>
public class SessionValidator
{
    /// <summary>The claim carrying <see cref="Models.AppUser.SecurityStamp"/>, set at sign-in.</summary>
    public const string StampClaimType = "kb:security-stamp";

    private readonly AppDbContext _db;

    public SessionValidator(AppDbContext db) { _db = db; }

    /// <summary>True when the principal names a user row that still exists and carries that
    /// user's current stamp. A cookie with no stamp claim counts as the empty stamp, which a
    /// user keeps until their first capability or password change.</summary>
    public async Task<bool> IsValidAsync(ClaimsPrincipal? principal, CancellationToken ct = default)
    {
        var username = principal?.FindFirst("username")?.Value;
        if (string.IsNullOrWhiteSpace(username)) return false;
        var stamp = principal!.FindFirst(StampClaimType)?.Value ?? string.Empty;
        return await _db.Users.AsNoTracking()
            .AnyAsync(u => u.Username == username && u.SecurityStamp == stamp, ct);
    }

    /// <summary>The cookie handler's <c>OnValidatePrincipal</c> hook: rejects the principal and
    /// clears the cookie when its user is gone.</summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var validator = context.HttpContext.RequestServices.GetRequiredService<SessionValidator>();
        if (await validator.IsValidAsync(context.Principal, context.HttpContext.RequestAborted)) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }
}
