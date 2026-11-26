using System.Security.Claims;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>#178: deleting a user and adding the same username again must not revive the old
/// account's sign-in cookie with its old role and capability claims. A new account starts on a
/// fresh security stamp, so <see cref="SessionValidator"/> rejects any cookie issued before.</summary>
public class RecreatedUserSessionTests
{
    private static ClaimsPrincipal Cookie(string username, string? stamp)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "Someone"), new("username", username) };
        if (stamp is not null) claims.Add(new Claim(SessionValidator.StampClaimType, stamp));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies"));
    }

    /// <summary>The account as Account and settings' Add user builds it.</summary>
    private static AppUser NewAccount(bool admin)
    {
        var user = new AppUser { Username = "alice", DisplayName = "Alice", PasswordHash = "x", MustChangePassword = true };
        user.SetCapabilities(admin, read: true, write: admin, delete: admin, mentor: false);
        return user;
    }

    private static async Task DeleteAliceAsync(TestDb t, FakeUser admin)
    {
        await new UserDeletionService(t.Db, admin, new TestRoadmap(t.Db, admin).Roadmap).DeleteAsync("alice");
        t.Db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task IsValid_rejects_the_old_cookie_after_the_username_is_recreated()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        t.Db.Users.Add(new AppUser { Username = "root", DisplayName = "Root", PasswordHash = "x", Role = "Admin" });
        var old = NewAccount(admin: true);
        t.Db.Users.Add(old);
        await t.Db.SaveChangesAsync();
        var cookie = Cookie("alice", old.SecurityStamp);
        await DeleteAliceAsync(t, admin);

        t.Db.Users.Add(NewAccount(admin: false));
        await t.Db.SaveChangesAsync();
        var valid = await new SessionValidator(t.Db).IsValidAsync(cookie);

        Assert.False(valid);
    }

    [Fact]
    public async Task IsValid_rejects_a_pre_stamp_cookie_after_the_username_is_recreated()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        t.Db.Users.Add(new AppUser { Username = "root", DisplayName = "Root", PasswordHash = "x", Role = "Admin" });
        t.Db.Users.Add(new AppUser { Username = "alice", DisplayName = "Alice", PasswordHash = "x", Role = "Admin" });
        await t.Db.SaveChangesAsync();
        var cookie = Cookie("alice", null);
        await DeleteAliceAsync(t, admin);

        t.Db.Users.Add(NewAccount(admin: false));
        await t.Db.SaveChangesAsync();
        var valid = await new SessionValidator(t.Db).IsValidAsync(cookie);

        Assert.False(valid);
    }
}
