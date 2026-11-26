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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Tests;

/// <summary>[R19] Account &amp; settings → Users: Add user must apply the same temporary-password
/// rule as Change password — at least 8 characters, not blank.</summary>
public class R19Tests
{
    [Fact]
    public async Task AddUser_refuses_a_seven_character_temporary_password()
    {
        using var t = new TestDb(FakeUser.Admin("boss"));
        var page = SettingsPage(t);
        page.NewUsername = "alice";
        page.NewTempPassword = "short12";

        await page.OnPostAddUserAsync();

        Assert.Equal(PasswordPolicy.TooShortMessage, page.TempData["Err"]);
        Assert.Null(await t.Db.Users.FindAsync("alice"));
    }

    [Fact]
    public async Task AddUser_accepts_an_eight_character_temporary_password()
    {
        using var t = new TestDb(FakeUser.Admin("boss"));
        var page = SettingsPage(t);
        page.NewUsername = "alice";
        page.NewTempPassword = "abc12345";

        await page.OnPostAddUserAsync();

        Assert.False(t.Db.Users.FirstOrDefault(u => u.Username == "alice") is null);
    }

    [Fact]
    public async Task AddUser_falls_back_to_the_seed_password_when_left_blank()
    {
        using var t = new TestDb(FakeUser.Admin("boss"));
        var page = SettingsPage(t);
        page.NewUsername = "alice";
        page.NewTempPassword = null;

        await page.OnPostAddUserAsync();

        var added = await t.Db.Users.FindAsync("alice");
        Assert.NotNull(added);
    }

    private static SettingsModel SettingsPage(TestDb t)
    {
        var http = new DefaultHttpContext();
        var config = new ConfigurationBuilder().Build();
        return new SettingsModel(t.Db, FakeUser.Admin("boss"), null!, config, null!, null!, null!)
        {
            PageContext = new PageContext(new ActionContext(http, new RouteData(), new PageActionDescriptor())),
            TempData = new TempDataDictionary(http, new NoTempDataStore()),
            Url = new FakeUrl()
        };
    }
}
