using System.Security.Claims;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages.Account;

[AllowAnonymous]
public class LoginModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly HomePage _home;
    public LoginModel(AppDbContext db, HomePage home) { _db = db; _home = home; }

    [BindProperty] public string Username { get; set; } = string.Empty;
    [BindProperty] public string Password { get; set; } = string.Empty;
    [BindProperty] public bool RememberMe { get; set; }
    public string? Error { get; set; }
    public string? ReturnUrl { get; set; }

    /// <summary>Someone already signed in (a kept "Keep me logged in" cookie, or a bookmark of the
    /// login page) skips the form: they go where they were headed, or to the site root, where the
    /// Read gate sends a Read-less account on to its own home (<see cref="HomePage"/>).</summary>
    public IActionResult OnGet(string? returnUrl)
    {
        if (User.Identity?.IsAuthenticated == true)
            return LocalRedirect(!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
        ReturnUrl = returnUrl;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl)
    {
        ReturnUrl = returnUrl;
        var username = (Username ?? string.Empty).Trim().ToLowerInvariant();
        var user = await _db.Users.FindAsync(username);
        if (user is null || !PasswordHasher.Verify(Password ?? string.Empty, user.PasswordHash))
        {
            Error = "Invalid username or password.";
            return Page();
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, user.DisplayName),
            new("username", user.Username),
            new(ClaimTypes.Role, string.IsNullOrWhiteSpace(user.Role) ? "Editor" : user.Role),
            // SessionValidator ends this session once the user's stamp moves on.
            new(SessionValidator.StampClaimType, user.SecurityStamp),
        };
        // One claim per granted capability, plus a stamp that marks this cookie as carrying
        // them at all. UserContext reads these, so a capability change takes effect at the
        // user's next sign-in.
        claims.Add(new Claim(Capabilities.StampClaimType, Capabilities.Stamp));
        if (user.CanRead) claims.Add(new Claim(Capabilities.ClaimType, Capabilities.Read));
        if (user.CanWrite) claims.Add(new Claim(Capabilities.ClaimType, Capabilities.Write));
        if (user.CanDelete) claims.Add(new Claim(Capabilities.ClaimType, Capabilities.Delete));
        if (user.IsMentor) claims.Add(new Claim(Capabilities.ClaimType, Capabilities.Mentor));
        // Holds the session to Change password until it is done (gate in Program.cs).
        if (user.MustChangePassword) claims.Add(new Claim(ChangePasswordModel.MustChangeClaimType, "true"));
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        // "Keep me logged in": a persistent cookie that lasts 14 days regardless of the idle
        // timeout. Otherwise a session cookie that follows the sliding idle window (ExpireTimeSpan).
        var authProps = new AuthenticationProperties { IsPersistent = RememberMe };
        if (RememberMe) authProps.ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity), authProps);

        // First-time (temporary password): send to the focused change-password page.
        if (user.MustChangePassword)
            return RedirectToPage("/Account/ChangePassword");
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);
        // Land on this account's home (Services/HomePage.cs), the one rule the logo and Access
        // denied read too. No home yet — no Read, not a mentor, not paired with one — means every
        // page would bounce them, so send them to the page that explains that.
        var home = await _home.HomeForAsync(user.Username, user.CanRead, user.IsMentor,
            HttpContext.RequestAborted);
        return RedirectToPage(home ?? "/AccessDenied");
    }
}
