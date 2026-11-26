using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Account;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Tests;

// Disabling the API also switches write mode off, so a later key does not silently re-enable writes.
public class L05Tests
{
    [Fact]
    public async Task DisableApi_resets_write_mode()
    {
        using var t = new TestDb(FakeUser.Admin("boss"));
        t.Db.Settings.Add(new AppSetting { Id = 1, ApiEnabled = true, ApiWriteEnabled = true });
        await t.Db.SaveChangesAsync();
        var page = SettingsPage(t, FakeUser.Admin("boss"));

        await page.OnPostDisableApiAsync();

        var s = await t.Db.Settings.AsNoTracking().SingleAsync();
        Assert.False(s.ApiEnabled);
        Assert.False(s.ApiWriteEnabled);
    }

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

    private sealed class FakeUrl : IUrlHelper
    {
        public ActionContext ActionContext => null!;
        public string? Action(UrlActionContext c) => "/";
        public string? Content(string? contentPath) => contentPath;
        public bool IsLocalUrl(string? url) => true;
        public string? RouteUrl(UrlRouteContext c) => "/";
        public string? Link(string? routeName, object? values) => "/";
    }

    private sealed class NoTempDataStore : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
