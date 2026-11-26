namespace Tests;

public class U04Tests
{
    private static string LoadLayout()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Pages", "Shared", "_Layout.cshtml")))
            dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "Pages", "Shared", "_Layout.cshtml"));
    }

    [Fact]
    public void My_lists_entry_is_gated_on_CanRead()
    {
        var layout = LoadLayout();

        // My lists leads to /Lists, which ReadGate sends anyone without CanRead to Access
        // denied (ticket #313) — the menu entry must not be offered to them in the first place.
        var idx = layout.IndexOf("asp-page=\"/Lists/Index\"", StringComparison.Ordinal);
        Assert.True(idx >= 0, "My lists entry not found in layout");

        var before = layout[..idx];
        var ifIdx = before.LastIndexOf("@if", StringComparison.Ordinal);
        Assert.True(ifIdx >= 0, "No @if block found before the My lists entry");

        var condition = before[ifIdx..];
        Assert.Contains("CurrentUser.CanRead", condition);
    }

    [Fact]
    public void Other_user_menu_entries_stay_reachable_for_any_authenticated_user()
    {
        var layout = LoadLayout();

        // Settings and sign-out must not have picked up a CanRead gate alongside My lists.
        Assert.Contains("@if (CurrentUser.IsAuthenticated)", layout);
        Assert.Contains("asp-page=\"/Account/Settings\"", layout);
        Assert.Contains("asp-page=\"/Account/Logout\"", layout);
    }
}
