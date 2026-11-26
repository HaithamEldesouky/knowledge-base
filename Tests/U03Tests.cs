using System.Security.Claims;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Account;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

/// <summary>The forced first password change must land on the page the session may actually
/// reach: the home page needs Read, so a newcomer or mentor without it goes to the Newcomer
/// pages instead of bouncing off Access denied.</summary>
public class U03Tests
{
    /// <summary>Accepts the re-issued cookie without a real authentication stack.</summary>
    private sealed class SilentAuth : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    /// <summary>The cookie a temporary-password sign-in issues: the username, the role, the
    /// capability stamp with one claim per grant, and the forced-change claim.</summary>
    private static PageContext Context(string role, params string[] capabilities)
    {
        var claims = new List<Claim>
        {
            new("username", "newbie"),
            new(ClaimTypes.Role, role),
            new(Capabilities.StampClaimType, Capabilities.Stamp),
            new(ChangePasswordModel.MustChangeClaimType, "true"),
        };
        claims.AddRange(capabilities.Select(c => new Claim(Capabilities.ClaimType, c)));
        var services = new ServiceCollection().AddSingleton<IAuthenticationService>(new SilentAuth()).BuildServiceProvider();
        var http = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies", ClaimTypes.Name, ClaimTypes.Role)),
        };
        return new PageContext { HttpContext = http };
    }

    private static async Task AddNewbieAsync(TestDb t)
    {
        var user = new AppUser { Username = "newbie", DisplayName = "Newbie", PasswordHash = PasswordHasher.Hash("temp1234") };
        user.MustChangePassword = true;
        t.Db.Users.Add(user);
        await t.Db.SaveChangesAsync();
    }

    /// <summary>The real <see cref="UserContext"/> over the request under test, so the landing
    /// page is decided from the same claims the Read gate reads on the next request.</summary>
    private static IUserContext UserOf(PageContext context)
    {
        var accessor = new HttpContextAccessor { HttpContext = context.HttpContext };
        return new UserContext(new ConfigurationBuilder().Build(), accessor);
    }

    private static async Task<string?> LandingAfterChangeAsync(TestDb t, PageContext context)
    {
        var page = new ChangePasswordModel(t.Db, UserOf(context), new HomePage(t.Db))
        {
            PageContext = context, NewPassword = "newpass1", ConfirmPassword = "newpass1"
        };

        var result = await page.OnPostAsync();

        return Assert.IsType<RedirectToPageResult>(result).PageName;
    }

    [Fact]
    public async Task ChangePassword_sends_a_reader_to_the_home_page()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        await AddNewbieAsync(t);

        var landing = await LandingAfterChangeAsync(t, Context("Viewer", Capabilities.Read));

        Assert.Equal("/Index", landing);
    }

    [Fact]
    public async Task ChangePassword_sends_a_newcomer_without_read_to_their_checklist()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        await AddNewbieAsync(t);
        // Their own checklist is only reachable once a mentor is paired with them (#330); the
        // unpaired case is V04Tests.
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "newbie", MentorUsername = "mia" });
        await t.Db.SaveChangesAsync();

        var landing = await LandingAfterChangeAsync(t, Context("Viewer"));

        Assert.Equal("/GetStarted/Index", landing);
    }

    [Fact]
    public async Task ChangePassword_sends_a_mentor_without_read_to_my_newcomers()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        await AddNewbieAsync(t);

        var landing = await LandingAfterChangeAsync(t, Context("Viewer", Capabilities.Mentor));

        Assert.Equal("/GetStarted/Mentees", landing);
    }

    [Fact]
    public async Task ChangePassword_sends_an_admin_to_the_home_page()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        await AddNewbieAsync(t);

        var landing = await LandingAfterChangeAsync(t, Context("Admin"));

        Assert.Equal("/Index", landing);
    }
}
