using System.Security.Claims;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>H02b: a capability change or a password reset must end the user's open sessions, so a
/// demoted admin or a user who lost Read does not keep the old rights. The cookie carries the
/// user's security stamp; <see cref="SessionValidator"/> rejects it once the stamp moves on.</summary>
public class H02bTests
{
    private static ClaimsPrincipal Cookie(string username, string? stamp)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "Someone"), new("username", username) };
        if (stamp is not null) claims.Add(new Claim(SessionValidator.StampClaimType, stamp));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies"));
    }

    private static async Task<AppUser> AddAliceAsync(TestDb t)
    {
        var alice = new AppUser { Username = "alice", DisplayName = "Alice", PasswordHash = "x" };
        alice.SetCapabilities(admin: true, read: true, write: true, delete: true, mentor: true);
        t.Db.Users.Add(alice);
        await t.Db.SaveChangesAsync();
        return alice;
    }

    [Fact]
    public async Task IsValid_accepts_a_cookie_with_the_current_stamp()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);

        var valid = await new SessionValidator(t.Db).IsValidAsync(Cookie("alice", alice.SecurityStamp));

        Assert.True(valid);
    }

    [Fact]
    public async Task IsValid_rejects_the_cookie_of_a_demoted_admin()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        var cookie = Cookie("alice", alice.SecurityStamp);

        alice.SetCapabilities(admin: false, read: true, write: false, delete: false, mentor: false);
        await t.Db.SaveChangesAsync();
        var valid = await new SessionValidator(t.Db).IsValidAsync(cookie);

        Assert.False(valid);
    }

    [Fact]
    public async Task IsValid_rejects_the_cookie_of_a_user_who_lost_read()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        alice.SetCapabilities(admin: false, read: true, write: false, delete: false, mentor: false);
        await t.Db.SaveChangesAsync();
        var cookie = Cookie("alice", alice.SecurityStamp);

        alice.SetCapabilities(admin: false, read: false, write: false, delete: false, mentor: false);
        await t.Db.SaveChangesAsync();
        var valid = await new SessionValidator(t.Db).IsValidAsync(cookie);

        Assert.False(valid);
    }

    [Fact]
    public async Task IsValid_rejects_the_cookie_after_a_password_reset()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        var cookie = Cookie("alice", alice.SecurityStamp);

        alice.PasswordHash = "reset";
        alice.MustChangePassword = true;
        await t.Db.SaveChangesAsync();
        var valid = await new SessionValidator(t.Db).IsValidAsync(cookie);

        Assert.False(valid);
    }

    [Fact]
    public async Task SetCapabilities_with_the_same_rights_keeps_the_session()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        var cookie = Cookie("alice", alice.SecurityStamp);

        alice.SetCapabilities(admin: true, read: true, write: true, delete: true, mentor: true);
        await t.Db.SaveChangesAsync();
        var valid = await new SessionValidator(t.Db).IsValidAsync(cookie);

        Assert.True(valid);
    }

    [Fact]
    public async Task Own_password_change_ends_the_old_sessions()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        var cookie = Cookie("alice", alice.SecurityStamp);

        alice.ChangePassword("new");
        await t.Db.SaveChangesAsync();
        var valid = await new SessionValidator(t.Db).IsValidAsync(cookie);

        Assert.False(valid);
        Assert.False(alice.MustChangePassword);
        Assert.Equal("new", alice.PasswordHash);
    }

    [Fact]
    public async Task Own_password_change_ends_the_temporary_password_session()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        alice.MustChangePassword = true;
        await t.Db.SaveChangesAsync();
        var tempSession = Cookie("alice", alice.SecurityStamp);

        alice.ChangePassword("new");
        await t.Db.SaveChangesAsync();
        var valid = await new SessionValidator(t.Db).IsValidAsync(tempSession);

        Assert.False(valid);
    }

    [Fact]
    public async Task Loading_a_user_on_a_temporary_password_does_not_bump_the_stamp()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var alice = await AddAliceAsync(t);
        alice.MustChangePassword = true;
        await t.Db.SaveChangesAsync();
        var stamp = alice.SecurityStamp;
        t.Db.ChangeTracker.Clear();

        var loaded = await t.Db.Users.SingleAsync(u => u.Username == "alice");

        Assert.Equal(stamp, loaded.SecurityStamp);
        Assert.True(loaded.MustChangePassword);
    }

    [Fact]
    public async Task IsValid_accepts_a_cookie_from_before_stamps_while_the_user_has_none()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        t.Db.Users.Add(new AppUser { Username = "alice", DisplayName = "Alice", PasswordHash = "x", Role = "Editor" });
        await t.Db.SaveChangesAsync();

        var valid = await new SessionValidator(t.Db).IsValidAsync(Cookie("alice", null));

        Assert.True(valid);
    }
}
