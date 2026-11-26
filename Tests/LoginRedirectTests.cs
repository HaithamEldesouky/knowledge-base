using System.Security.Claims;
using ITKnowledgeBase.Pages.Account;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;

namespace Tests;

/// <summary>Opening the login page while already signed in (e.g. a kept "Keep me logged in"
/// cookie) skips the form and goes on to where the user was headed, or their home.</summary>
public class LoginRedirectTests
{
    private static LoginModel Page(TestDb t, bool signedIn)
    {
        var http = new DefaultHttpContext();
        if (signedIn)
            http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("username", "alice") }, "Cookies"));
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        return new LoginModel(t.Db, new HomePage(t.Db))
        {
            PageContext = new PageContext(action),
            Url = new UrlHelper(action),
        };
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData("/", "/")]
    [InlineData("/Solutions", "/Solutions")]
    [InlineData("https://evil.example/", "/")]
    public void Signed_in_user_skips_the_form(string? returnUrl, string expected)
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var result = Page(t, signedIn: true).OnGet(returnUrl);
        Assert.Equal(expected, Assert.IsType<LocalRedirectResult>(result).Url);
    }

    [Fact]
    public void Anonymous_visitor_sees_the_form()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var page = Page(t, signedIn: false);
        Assert.IsType<PageResult>(page.OnGet("/Solutions"));
        Assert.Equal("/Solutions", page.ReturnUrl);
    }
}
