using System.Security.Claims;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages;
using ITKnowledgeBase.Pages.Account;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Tests;

/// <summary>#330: one rule says where a user belongs — <see cref="HomePage"/> — and sign-in, the
/// forced first password change, the header logo and the Access denied buttons all read it, so no
/// user type is ever sent to a page they cannot open. Covers every case the ticket lists: admin,
/// Read user, Read-less mentor, Read-less paired newcomer, Read-less unpaired non-mentor, a mentor
/// who also has Read, and a user whose pairing is removed while they are signed in.</summary>
public class V04Tests
{
    /// <summary>Swallows the sign-in a login test triggers, without a real authentication stack.</summary>
    private sealed class SilentAuth : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private const string Password = "pass1234";

    private static async Task AddUserAsync(TestDb t, string username, bool admin = false,
        bool read = false, bool mentor = false)
    {
        var user = new AppUser
        {
            Username = username, DisplayName = username, PasswordHash = PasswordHasher.Hash(Password)
        };
        user.SetCapabilities(admin: admin, read: read, write: false, delete: false, mentor: mentor);
        t.Db.Users.Add(user);
        await t.Db.SaveChangesAsync();
    }

    private static async Task PairAsync(TestDb t, string newcomer)
    {
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = newcomer, MentorUsername = "mia" });
        await t.Db.SaveChangesAsync();
    }

    /// <summary>Where signing in as this account actually sends them.</summary>
    private static async Task<string?> SignInLandingAsync(TestDb t, string username)
    {
        var services = new ServiceCollection()
            .AddSingleton<IAuthenticationService>(new SilentAuth()).BuildServiceProvider();
        var page = new LoginModel(t.Db, new HomePage(t.Db))
        {
            PageContext = new PageContext { HttpContext = new DefaultHttpContext { RequestServices = services } },
            Username = username, Password = Password
        };

        var result = await page.OnPostAsync(null);

        return Assert.IsType<RedirectToPageResult>(result).PageName;
    }

    private static async Task<AccessDeniedModel> AccessDeniedFor(TestDb t, IUserContext user)
    {
        var model = new AccessDeniedModel(user, new HomePage(t.Db));
        await model.OnGetAsync(CancellationToken.None);
        return model;
    }

    private static FakeUser Without(string name, bool read = false, bool mentor = false)
    {
        var user = FakeUser.Viewer(name);
        user.CanRead = read;
        user.IsMentor = mentor;
        return user;
    }

    // --- The rule itself, one case per user type -------------------------------------------

    [Fact]
    public async Task HomeForAsync_sends_an_admin_and_a_reader_to_the_home_page()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        var home = new HomePage(t.Db);

        Assert.Equal("/Index", await home.HomeForAsync(FakeUser.Admin("root")));
        Assert.Equal("/Index", await home.HomeForAsync(FakeUser.Viewer("vic")));
    }

    [Fact]
    public async Task HomeForAsync_sends_a_read_less_mentor_to_my_newcomers()
    {
        using var t = new TestDb(FakeUser.Admin("root"));

        var page = await new HomePage(t.Db).HomeForAsync(Without("mia", mentor: true));

        Assert.Equal("/GetStarted/Mentees", page);
    }

    [Fact]
    public async Task HomeForAsync_sends_a_read_less_paired_newcomer_to_their_checklist()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await PairAsync(t, "nina");

        var page = await new HomePage(t.Db).HomeForAsync(Without("nina"));

        Assert.Equal("/GetStarted/Index", page);
    }

    [Fact]
    public async Task HomeForAsync_gives_a_read_less_unpaired_non_mentor_no_home()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await PairAsync(t, "nina");

        var page = await new HomePage(t.Db).HomeForAsync(Without("vic"));

        Assert.Null(page);
    }

    [Fact]
    public async Task HomeForAsync_sends_a_mentor_who_also_reads_to_the_home_page()
    {
        using var t = new TestDb(FakeUser.Admin("root"));

        var page = await new HomePage(t.Db).HomeForAsync(Without("mia", read: true, mentor: true));

        Assert.Equal("/Index", page);
    }

    [Fact]
    public async Task HomeForAsync_drops_a_newcomers_home_when_their_pairing_is_removed()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await PairAsync(t, "nina");
        var home = new HomePage(t.Db);
        var nina = Without("nina");
        Assert.Equal("/GetStarted/Index", await home.HomeForAsync(nina));

        t.Db.MentorAssignments.RemoveRange(t.Db.MentorAssignments);
        await t.Db.SaveChangesAsync();

        Assert.Null(await home.HomeForAsync(nina));
    }

    [Fact]
    public async Task HomeForAsync_sends_an_anonymous_visitor_to_the_home_page()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        var anon = Without("nobody");
        anon.IsAuthenticated = false;

        Assert.Equal("/Index", await new HomePage(t.Db).HomeForAsync(anon));
    }

    [Fact]
    public void LabelFor_names_each_home_page()
    {
        Assert.Equal("Back to home", HomePage.LabelFor("/Index"));
        Assert.Equal("My newcomers", HomePage.LabelFor("/GetStarted/Mentees"));
        Assert.Equal("Newcomer", HomePage.LabelFor("/GetStarted/Index"));
    }

    // --- Sign-in lands every user type on a page they can open ------------------------------

    [Fact]
    public async Task Login_sends_an_admin_to_the_home_page()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await AddUserAsync(t, "ada", admin: true);

        Assert.Equal("/Index", await SignInLandingAsync(t, "ada"));
    }

    [Fact]
    public async Task Login_sends_a_reader_to_the_home_page()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await AddUserAsync(t, "vic", read: true);

        Assert.Equal("/Index", await SignInLandingAsync(t, "vic"));
    }

    [Fact]
    public async Task Login_sends_a_read_less_mentor_to_my_newcomers()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await AddUserAsync(t, "mia", mentor: true);

        Assert.Equal("/GetStarted/Mentees", await SignInLandingAsync(t, "mia"));
    }

    [Fact]
    public async Task Login_sends_a_mentor_who_also_reads_to_the_home_page()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await AddUserAsync(t, "mia", read: true, mentor: true);

        Assert.Equal("/Index", await SignInLandingAsync(t, "mia"));
    }

    [Fact]
    public async Task Login_sends_a_read_less_paired_newcomer_to_their_checklist()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await AddUserAsync(t, "nina");
        await PairAsync(t, "nina");

        Assert.Equal("/GetStarted/Index", await SignInLandingAsync(t, "nina"));
    }

    [Fact]
    public async Task Login_sends_a_read_less_unpaired_non_mentor_to_access_denied()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await AddUserAsync(t, "vic");

        Assert.Equal("/AccessDenied", await SignInLandingAsync(t, "vic"));
    }

    // --- Access denied offers only buttons that work ----------------------------------------

    [Fact]
    public async Task AccessDenied_offers_a_reader_the_home_page()
    {
        using var t = new TestDb(FakeUser.Admin("root"));

        var model = await AccessDeniedFor(t, FakeUser.Viewer("vic"));

        Assert.Equal("/Index", model.Home);
        Assert.Equal("Back to home", model.HomeLabel);
        Assert.False(model.HasNoHome);
    }

    [Fact]
    public async Task AccessDenied_offers_a_read_less_mentor_my_newcomers()
    {
        using var t = new TestDb(FakeUser.Admin("root"));

        var model = await AccessDeniedFor(t, Without("mia", mentor: true));

        Assert.Equal("/GetStarted/Mentees", model.Home);
        Assert.Equal("My newcomers", model.HomeLabel);
        Assert.True(model.ShowNewcomerLink);
        Assert.False(model.HasNoHome);
    }

    [Fact]
    public async Task AccessDenied_offers_a_paired_newcomer_their_checklist()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await PairAsync(t, "nina");

        var model = await AccessDeniedFor(t, Without("nina"));

        Assert.Equal("/GetStarted/Index", model.Home);
        Assert.Equal("Newcomer", model.HomeLabel);
        Assert.True(model.ShowNewcomerLink);
    }

    [Fact]
    public async Task AccessDenied_explains_itself_and_offers_no_link_when_there_is_no_home()
    {
        using var t = new TestDb(FakeUser.Admin("root"));

        var model = await AccessDeniedFor(t, Without("vic"));

        Assert.Null(model.Home);
        Assert.True(model.HasNoHome);
        Assert.False(model.ShowNewcomerLink);
    }

    [Fact]
    public async Task AccessDenied_drops_the_newcomer_link_once_the_pairing_is_removed()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        await PairAsync(t, "nina");
        var nina = Without("nina");
        Assert.True((await AccessDeniedFor(t, nina)).ShowNewcomerLink);

        t.Db.MentorAssignments.RemoveRange(t.Db.MentorAssignments);
        await t.Db.SaveChangesAsync();

        var model = await AccessDeniedFor(t, nina);
        Assert.False(model.ShowNewcomerLink);
        Assert.True(model.HasNoHome);
    }

    [Fact]
    public void AccessDenied_page_carries_the_no_access_yet_message()
    {
        var src = RepoFile.Read("Pages", "AccessDenied.cshtml");

        Assert.Contains("HomePage.NoHomeMessage", src);
        Assert.Contains("Ask an IT admin to give you Read or pair you with a mentor",
            HomePage.NoHomeMessage);
    }

    // --- The logo and the Newcomer menu entry read the same rule -----------------------------

    [Fact]
    public void Layout_points_the_logo_at_the_users_home_and_never_at_access_denied()
    {
        var src = RepoFile.Read("Pages", "Shared", "_Layout.cshtml");

        // The brand links to the home rule's answer, and is plain text — not a link that would
        // loop into /AccessDenied — for a user who has no home yet.
        Assert.Contains("var HomeUrl = await Home.HomeForAsync(CurrentUser);", src);
        Assert.Contains("<a class=\"kb-brand\" asp-page=\"@HomeUrl\">", src);
        Assert.Contains("@if (HomeUrl is null)", src);
        Assert.DoesNotContain("asp-page=\"/Index\"", src);
    }

    [Fact]
    public void Layout_reads_the_newcomer_menu_entry_off_the_same_rule()
    {
        var src = RepoFile.Read("Pages", "Shared", "_Layout.cshtml");

        Assert.Contains("var IsPairedNewcomer = HomeUrl == ITKnowledgeBase.Services.HomePage.NewcomerChecklist;", src);
        Assert.Contains("@if (CurrentUser.CanRead || CurrentUser.IsMentor || IsPairedNewcomer)", src);
    }
}
