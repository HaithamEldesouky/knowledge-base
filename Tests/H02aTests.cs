using System.Security.Claims;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>H02a: a deleted user's sign-in cookie must stop working at once, not live on until
/// it expires. <see cref="SessionValidator"/> is what the cookie handler asks on each request.</summary>
public class H02aTests
{
    private static ClaimsPrincipal Cookie(string? username)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "Someone") };
        if (username is not null) claims.Add(new Claim("username", username));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies"));
    }

    [Fact]
    public async Task IsValid_accepts_an_existing_user()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        t.Db.Users.Add(new AppUser { Username = "alice", DisplayName = "Alice", PasswordHash = "x", Role = "Editor" });
        await t.Db.SaveChangesAsync();

        var valid = await new SessionValidator(t.Db).IsValidAsync(Cookie("alice"));

        Assert.True(valid);
    }

    [Fact]
    public async Task IsValid_rejects_the_cookie_of_a_deleted_user()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        t.Db.Users.Add(new AppUser { Username = "alice", DisplayName = "Alice", PasswordHash = "x", Role = "Editor" });
        t.Db.Users.Add(new AppUser { Username = "root", DisplayName = "Root", PasswordHash = "x", Role = "Admin" });
        await t.Db.SaveChangesAsync();
        await new UserDeletionService(t.Db, admin, new TestRoadmap(t.Db, admin).Roadmap).DeleteAsync("alice");

        var valid = await new SessionValidator(t.Db).IsValidAsync(Cookie("alice"));

        Assert.False(valid);
    }

    [Fact]
    public async Task IsValid_rejects_a_cookie_without_a_username()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));

        var valid = await new SessionValidator(t.Db).IsValidAsync(Cookie(null));

        Assert.False(valid);
    }
}
