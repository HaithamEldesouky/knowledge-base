using System.Security.Claims;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Account;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

/// <summary>A temporary-password sign-in must be held to Change password: the cookie carries the
/// forced-change claim, the pipeline redirects everything else, and a change drops the claim.</summary>
public class M01aTests
{
    /// <summary>Records the principal each sign-in issues.</summary>
    private sealed class RecordingAuth : IAuthenticationService
    {
        public ClaimsPrincipal? SignedIn;
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            SignedIn = principal;
            return Task.CompletedTask;
        }
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private static PageContext Context(RecordingAuth auth, ClaimsPrincipal? user = null)
    {
        var services = new ServiceCollection().AddSingleton<IAuthenticationService>(auth).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        if (user != null) http.User = user;
        return new PageContext { HttpContext = http };
    }

    private static async Task AddAliceAsync(TestDb t, bool mustChange)
    {
        var alice = new AppUser { Username = "alice", DisplayName = "Alice", PasswordHash = PasswordHasher.Hash("temp123") };
        alice.SetCapabilities(admin: false, read: true, write: true, delete: false, mentor: false);
        alice.MustChangePassword = mustChange;
        t.Db.Users.Add(alice);
        await t.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Login_with_a_temporary_password_stamps_the_forced_change_claim()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        await AddAliceAsync(t, mustChange: true);
        var auth = new RecordingAuth();
        var page = new LoginModel(t.Db, new HomePage(t.Db)) { PageContext = Context(auth), Username = "alice", Password = "temp123" };

        var result = await page.OnPostAsync(null);

        Assert.True(auth.SignedIn!.HasClaim(c => c.Type == ChangePasswordModel.MustChangeClaimType));
        Assert.Equal("/Account/ChangePassword", Assert.IsType<RedirectToPageResult>(result).PageName);
    }

    [Fact]
    public async Task Login_with_a_normal_password_carries_no_forced_change_claim()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        await AddAliceAsync(t, mustChange: false);
        var auth = new RecordingAuth();
        var page = new LoginModel(t.Db, new HomePage(t.Db)) { PageContext = Context(auth), Username = "alice", Password = "temp123" };

        await page.OnPostAsync(null);

        Assert.False(auth.SignedIn!.HasClaim(c => c.Type == ChangePasswordModel.MustChangeClaimType));
    }

    [Theory]
    [InlineData("/Account/ChangePassword", true)]
    [InlineData("/Account/Logout", true)]
    [InlineData("/css/site.css", true)]
    [InlineData("/lib/bootstrap/dist/css/bootstrap.min.css", true)]
    [InlineData("/", false)]
    [InlineData("/Solutions", false)]
    [InlineData("/Account/Settings", false)]
    [InlineData("/api/upload", false)]
    [InlineData("/media/x.png", false)]
    public void ReachableWhileMustChange_allows_only_change_password_sign_out_and_static_files(string path, bool reachable)
    {
        Assert.Equal(reachable, ChangePasswordModel.ReachableWhileMustChange(new PathString(path)));
    }

    [Fact]
    public async Task ChangePassword_clears_the_flag_and_reissues_the_cookie_without_the_claim()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        await AddAliceAsync(t, mustChange: true);
        var auth = new RecordingAuth();
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("username", "alice"),
            new Claim(ChangePasswordModel.MustChangeClaimType, "true"),
        }, "Cookies"));
        var page = new ChangePasswordModel(t.Db, FakeUser.Viewer("alice"), new HomePage(t.Db))
        {
            PageContext = Context(auth, user), NewPassword = "newpass1", ConfirmPassword = "newpass1"
        };

        await page.OnPostAsync();

        Assert.False((await t.Db.Users.FindAsync("alice"))!.MustChangePassword);
        Assert.False(auth.SignedIn!.HasClaim(c => c.Type == ChangePasswordModel.MustChangeClaimType));
        Assert.Equal("alice", auth.SignedIn.FindFirst("username")!.Value);
    }

    [Fact]
    public async Task ChangePassword_reissues_the_cookie_with_the_new_stamp()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        await AddAliceAsync(t, mustChange: false);
        var oldStamp = (await t.Db.Users.FindAsync("alice"))!.SecurityStamp;
        var auth = new RecordingAuth();
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("username", "alice"),
            new Claim(SessionValidator.StampClaimType, oldStamp),
        }, "Cookies"));
        var page = new ChangePasswordModel(t.Db, FakeUser.Viewer("alice"), new HomePage(t.Db))
        {
            PageContext = Context(auth, user), NewPassword = "newpass1", ConfirmPassword = "newpass1"
        };

        await page.OnPostAsync();

        var stamp = (await t.Db.Users.FindAsync("alice"))!.SecurityStamp;
        Assert.NotEqual(oldStamp, stamp);
        Assert.Equal(stamp, auth.SignedIn!.FindAll(SessionValidator.StampClaimType).Single().Value);
        Assert.True(await new SessionValidator(t.Db).IsValidAsync(auth.SignedIn));
    }

    [Fact]
    public async Task Settings_password_change_reissues_the_cookie_with_the_new_stamp()
    {
        using var t = new TestDb(FakeUser.Editor("alice"));
        await AddAliceAsync(t, mustChange: false);
        var oldStamp = (await t.Db.Users.FindAsync("alice"))!.SecurityStamp;
        var auth = new RecordingAuth();
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("username", "alice"),
            new Claim(SessionValidator.StampClaimType, oldStamp),
        }, "Cookies"));
        var context = Context(auth, user);
        var page = new SettingsModel(t.Db, FakeUser.Editor("alice"), null!, null!, null!, null!, null!)
        {
            PageContext = context,
            TempData = new TempDataDictionary(context.HttpContext, new NoTempDataStore()),
            CurrentPassword = "temp123", NewPassword = "newpass1", ConfirmPassword = "newpass1"
        };

        await page.OnPostChangePasswordAsync();

        var stamp = (await t.Db.Users.FindAsync("alice"))!.SecurityStamp;
        Assert.NotEqual(oldStamp, stamp);
        Assert.Equal(stamp, auth.SignedIn!.FindFirst(SessionValidator.StampClaimType)!.Value);
        Assert.Equal("alice", auth.SignedIn.FindFirst("username")!.Value);
    }

    private sealed class NoTempDataStore : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public void Program_redirects_a_forced_change_session_to_change_password()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Program.cs")))
            dir = Path.GetDirectoryName(dir);
        var src = File.ReadAllText(Path.Combine(dir!, "Program.cs"));

        Assert.Contains("ChangePasswordModel.ReachableWhileMustChange(ctx.Request.Path)", src);
        Assert.Contains("ctx.Response.Redirect(\"/Account/ChangePassword\")", src);
    }
}
