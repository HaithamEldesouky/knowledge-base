using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Account;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Tests;

/// <summary>R20: the email settings form must keep what was typed when validation fails, instead of
/// re-showing the saved values.</summary>
public class R20Tests
{
    private sealed class NoTempDataStore : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static SettingsModel NewPage(TestDb t)
    {
        var http = new DefaultHttpContext();
        var context = new PageContext { HttpContext = http };
        var admin = FakeUser.Admin("Root");
        var roadmap = new TestRoadmap(t.Db, admin);
        return new SettingsModel(t.Db, admin, null!, null!, null!, roadmap.Mentors, null!)
        {
            PageContext = context,
            TempData = new TempDataDictionary(context.HttpContext, new NoTempDataStore()),
        };
    }

    [Fact]
    public async Task Invalid_port_keeps_the_posted_values_instead_of_the_saved_ones()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        t.Db.Settings.Add(new AppSetting
        {
            Id = 1, Recipients = "saved@example.com", FromAddress = "saved@example.com",
            SmtpHostInternal = "saved-host", SmtpPort = 25
        });
        await t.Db.SaveChangesAsync();
        var page = NewPage(t);
        page.SettingsInput = new AppSetting
        {
            Recipients = "typed@example.com", FromAddress = "typed@example.com",
            SmtpHostInternal = "typed-host", SmtpPort = 999999
        };

        await page.OnPostSaveSettingsAsync();

        Assert.False(page.ModelState.IsValid);
        Assert.Equal("typed@example.com", page.SettingsInput.Recipients);
        Assert.Equal("typed@example.com", page.SettingsInput.FromAddress);
        Assert.Equal("typed-host", page.SettingsInput.SmtpHostInternal);
        Assert.Equal(999999, page.SettingsInput.SmtpPort);
    }

    [Fact]
    public async Task Invalid_save_does_not_persist_the_posted_values()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        t.Db.Settings.Add(new AppSetting { Id = 1, SmtpHostInternal = "saved-host", SmtpPort = 25 });
        await t.Db.SaveChangesAsync();
        var page = NewPage(t);
        page.SettingsInput = new AppSetting { SmtpHostInternal = "typed-host", SmtpPort = 0 };

        await page.OnPostSaveSettingsAsync();

        var saved = await t.Db.Settings.FindAsync(1);
        Assert.Equal("saved-host", saved!.SmtpHostInternal);
        Assert.Equal(25, saved.SmtpPort);
    }

    [Fact]
    public async Task Get_loads_the_saved_values_into_the_bound_input()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        t.Db.Settings.Add(new AppSetting { Id = 1, Recipients = "saved@example.com", SmtpPort = 587 });
        await t.Db.SaveChangesAsync();
        var page = NewPage(t);

        await page.OnGetAsync();

        Assert.Equal("saved@example.com", page.SettingsInput.Recipients);
        Assert.Equal(587, page.SettingsInput.SmtpPort);
    }
}
