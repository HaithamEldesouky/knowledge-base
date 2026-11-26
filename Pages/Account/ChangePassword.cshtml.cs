using System.Security.Claims;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages.Account;

/// <summary>The focused change-password page a temporary-password sign-in lands on. Owns the
/// forced-change rule: while the sign-in cookie carries <see cref="MustChangeClaimType"/>, the
/// pipeline sends every request elsewhere here (<see cref="ReachableWhileMustChange"/>), and a
/// successful change re-issues the cookie without that claim.</summary>
public class ChangePasswordModel : PageModel
{
    /// <summary>Set at sign-in when the user's <c>MustChangePassword</c> flag is on.</summary>
    public const string MustChangeClaimType = "kb:must-change-password";

    /// <summary>What a user who still has to change their password may reach: this page,
    /// sign-out, the error page and the static assets those pages need.</summary>
    public static bool ReachableWhileMustChange(PathString path) =>
        path.StartsWithSegments("/Account/ChangePassword") || path.StartsWithSegments("/Account/Logout")
        || path.StartsWithSegments("/Error") || path.StartsWithSegments("/css")
        || path.StartsWithSegments("/js") || path.StartsWithSegments("/lib")
        || path.StartsWithSegments("/img") || path.StartsWithSegments("/favicon.ico")
        || path.StartsWithSegments("/ITKnowledgeBase.styles.css");

    /// <summary>The same identity without the forced-change claim, for re-issuing the cookie.</summary>
    public static ClaimsPrincipal WithoutMustChange(ClaimsPrincipal principal)
    {
        var source = principal.Identities.First();
        var identity = new ClaimsIdentity(source.Claims.Where(c => c.Type != MustChangeClaimType),
            source.AuthenticationType, source.NameClaimType, source.RoleClaimType);
        return new ClaimsPrincipal(identity);
    }

    /// <summary>After the user's own password change: re-issue the current session's cookie with
    /// the account's new security stamp and without the forced-change claim, keeping its other
    /// claims and persistence. Other sessions keep the old stamp and end. Does nothing when the
    /// request is not signed in with a cookie.</summary>
    public static async Task ReissueCookieAsync(HttpContext http, string stamp)
    {
        if (http.User.Identity?.IsAuthenticated != true) return;
        var source = WithoutMustChange(http.User).Identities.First();
        var identity = new ClaimsIdentity(
            source.Claims.Where(c => c.Type != SessionValidator.StampClaimType)
                .Append(new Claim(SessionValidator.StampClaimType, stamp)),
            source.AuthenticationType, source.NameClaimType, source.RoleClaimType);
        var current = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity), current.Properties);
    }

    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly HomePage _home;
    public ChangePasswordModel(AppDbContext db, IUserContext user, HomePage home)
    { _db = db; _user = user; _home = home; }

    [BindProperty] public string? NewPassword { get; set; }
    [BindProperty] public string? ConfirmPassword { get; set; }
    public string? Error { get; set; }

    private string Me => User.FindFirst("username")?.Value ?? string.Empty;

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        var me = await _db.Users.FindAsync(Me);
        if (me is null) return RedirectToPage("/Account/Login");

        if (PasswordPolicy.Validate(NewPassword) is { } refused)
            Error = refused;
        else if (NewPassword != ConfirmPassword)
            Error = "Passwords do not match.";
        else
        {
            me.ChangePassword(PasswordHasher.Hash(NewPassword));
            await _db.SaveChangesAsync();
            // Drop the forced-change claim, keeping the session's other claims and persistence.
            // The stamp moved too, so the cookie is re-issued even without that claim.
            await ReissueCookieAsync(HttpContext, me.SecurityStamp);
            // Land where this session may actually go: a user without Read would be bounced
            // straight off the home page, so use the same home rule sign-in uses, and Access
            // denied (which explains it) when they have no home yet.
            // The capabilities come from this request's principal, which re-issuing the cookie
            // leaves alone — it only drops the forced-change claim and moves the stamp — so they
            // are the ones the Read gate will see on the next request.
            var home = await _home.HomeForAsync(_user, HttpContext.RequestAborted);
            return RedirectToPage(home ?? "/AccessDenied");
        }
        return Page();
    }
}
