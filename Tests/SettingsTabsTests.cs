using ITKnowledgeBase.Pages.Account;
using Xunit;

namespace Tests;

/// <summary>Which Account &amp; settings tab a <c>?tab=</c> request shows: admins reach every tab,
/// everyone else only Account, and an unknown or missing tab falls back to Account.</summary>
public class SettingsTabsTests
{
    [Theory]
    [InlineData("Users")]
    [InlineData("Permissions")]
    [InlineData("Integrations")]
    [InlineData("System")]
    public void ResolveTab_gives_non_admin_account_for_admin_tabs(string tab)
    {
        var shown = SettingsModel.ResolveTab(tab, isAdmin: false);

        Assert.Equal("Account", shown);
    }

    [Theory]
    [InlineData("Users", "Users")]
    [InlineData("integrations", "Integrations")]
    [InlineData("SYSTEM", "System")]
    [InlineData("Permissions", "Permissions")]
    [InlineData("Account", "Account")]
    public void ResolveTab_gives_admin_the_requested_tab(string tab, string expected)
    {
        var shown = SettingsModel.ResolveTab(tab, isAdmin: true);

        Assert.Equal(expected, shown);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nope")]
    public void ResolveTab_falls_back_to_account_for_unknown_tab(string? tab)
    {
        var shown = SettingsModel.ResolveTab(tab, isAdmin: true);

        Assert.Equal("Account", shown);
    }
}
