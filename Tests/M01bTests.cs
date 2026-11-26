using System.Security.Claims;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Account;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;

namespace Tests;

/// <summary>A new password must be at least 8 characters, on Change password and on Account &amp; settings
/// alike; it may equal the current one.</summary>
public class M01bTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("        ", false)]
    [InlineData("abc123", false)]
    [InlineData("abc1234", false)]
    [InlineData("abc12345", true)]
    public void Validate_requires_at_least_eight_characters(string? password, bool accepted)
    {
        var refused = PasswordPolicy.Validate(password);

        Assert.Equal(accepted, refused is null);
    }

    [Fact]
    public async Task ChangePassword_refuses_a_seven_character_password()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        await AddUserAsync(t, "alice", "oldpass1");
        var page = new ChangePasswordModel(t.Db, FakeUser.Viewer("alice"), new HomePage(t.Db))
        {
            PageContext = new PageContext { HttpContext = new DefaultHttpContext { User = Principal("alice") } },
            NewPassword = "short12", ConfirmPassword = "short12"
        };

        await page.OnPostAsync();

        Assert.Equal(PasswordPolicy.TooShortMessage, page.Error);
        Assert.True(PasswordHasher.Verify("oldpass1", (await t.Db.Users.FindAsync("alice"))!.PasswordHash));
    }

    [Fact]
    public async Task Settings_refuses_a_seven_character_password()
    {
        using var t = new TestDb(FakeUser.Admin("boss"));
        await AddUserAsync(t, "boss", "oldpass1");
        var page = SettingsPage(t, FakeUser.Admin("boss"));
        page.CurrentPassword = "oldpass1";
        page.NewPassword = "short12";
        page.ConfirmPassword = "short12";

        await page.OnPostChangePasswordAsync();

        Assert.Equal(PasswordPolicy.TooShortMessage, page.TempData["Err"]);
        Assert.True(PasswordHasher.Verify("oldpass1", (await t.Db.Users.FindAsync("boss"))!.PasswordHash));
    }

    [Fact]
    public async Task Settings_accepts_the_current_password_as_the_new_one()
    {
        using var t = new TestDb(FakeUser.Admin("boss"));
        await AddUserAsync(t, "boss", "samepass");
        var page = SettingsPage(t, FakeUser.Admin("boss"));
        page.CurrentPassword = "samepass";
        page.NewPassword = "samepass";
        page.ConfirmPassword = "samepass";

        await page.OnPostChangePasswordAsync();

        Assert.Equal("Your password has been changed.", page.TempData["Msg"]);
    }

    private static async Task AddUserAsync(TestDb t, string username, string password)
    {
        var u = new AppUser { Username = username, DisplayName = username, PasswordHash = PasswordHasher.Hash(password) };
        u.SetCapabilities(admin: false, read: true, write: true, delete: false, mentor: false);
        t.Db.Users.Add(u);
        await t.Db.SaveChangesAsync();
    }

    private static ClaimsPrincipal Principal(string username) =>
        new(new ClaimsIdentity(new[] { new Claim("username", username) }, "Cookies"));

    private static SettingsModel SettingsPage(TestDb t, FakeUser user)
    {
        var http = new DefaultHttpContext();
        return new SettingsModel(t.Db, user, null!, null!, null!, null!, null!)
        {
            PageContext = new PageContext(new ActionContext(http, new RouteData(), new PageActionDescriptor())),
            TempData = new TempDataDictionary(http, new NoTempDataStore()),
            Url = new FakeUrl()
        };
    }
}
