using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Account;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>R18: a capability/role change on Account & settings → Users already ends the user's
/// open sessions (<see cref="AppUser.SetCapabilities"/> bumps the security stamp; see
/// <see cref="Services.SessionValidator"/>), so the confirmation message should say that, not ask
/// the user to sign out/in; an email-only save, which leaves capabilities untouched, should just
/// say "saved".</summary>
public class R18Tests
{
    private sealed class NoTempDataStore : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static SettingsModel Page(TestDb t)
    {
        var http = new DefaultHttpContext();
        var context = new PageContext { HttpContext = http };
        return new SettingsModel(t.Db, FakeUser.Admin("Root"), null!, null!, null!, null!, null!)
        {
            PageContext = context,
            TempData = new TempDataDictionary(context.HttpContext, new NoTempDataStore())
        };
    }

    private static async Task<AppUser> AddAliceAsync(TestDb t)
    {
        var alice = new AppUser { Username = "alice", DisplayName = "Alice", PasswordHash = "x" };
        alice.SetCapabilities(admin: false, read: true, write: false, delete: false, mentor: false);
        t.Db.Users.Add(alice);
        await t.Db.SaveChangesAsync();
        return alice;
    }

    [Fact]
    public async Task SetCapabilities_changing_rights_says_sessions_were_ended()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        var page = Page(t);

        await page.OnPostSetCapabilitiesAsync("alice", alice.Email, isAdmin: false,
            canRead: true, canWrite: true, canDelete: false, isMentor: false);

        var msg = (string)page.TempData["Msg"]!;
        Assert.Contains("open sessions were ended", msg);
        Assert.DoesNotContain("sign out/in", msg);
    }

    [Fact]
    public async Task SetCapabilities_with_only_the_email_changed_says_saved()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        var page = Page(t);

        await page.OnPostSetCapabilitiesAsync("alice", "alice@example.com", isAdmin: false,
            canRead: alice.CanRead, canWrite: alice.CanWrite, canDelete: alice.CanDelete, isMentor: alice.IsMentor);

        var msg = (string)page.TempData["Msg"]!;
        Assert.Equal("'alice': saved.", msg);
        Assert.Equal("alice@example.com", (await t.Db.Users.FindAsync("alice"))!.Email);
    }

    [Fact]
    public async Task SetCapabilities_with_no_change_says_saved()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        var page = Page(t);

        await page.OnPostSetCapabilitiesAsync("alice", alice.Email, isAdmin: false,
            canRead: alice.CanRead, canWrite: alice.CanWrite, canDelete: alice.CanDelete, isMentor: alice.IsMentor);

        Assert.Equal("'alice': saved.", (string)page.TempData["Msg"]!);
    }
}
