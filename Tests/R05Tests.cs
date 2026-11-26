namespace Tests;

public class R05Tests
{
    private static string LoadLayout()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Pages", "Shared", "_Layout.cshtml")))
            dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "Pages", "Shared", "_Layout.cshtml"));
    }

    [Fact]
    public void Content_menu_entries_are_gated_on_CanRead()
    {
        var layout = LoadLayout();

        // The content entries (Solutions, Projects, Tasks and Reports, Queue, Scripts, Systems
        // Owners) must sit behind a CanRead check so a user with no capabilities sees none of them.
        Assert.Contains("@if (CurrentUser.CanRead)", layout);
        Assert.Contains("asp-page=\"/Solutions/Index\"", layout);
        Assert.Contains("asp-page=\"/Projects/Index\"", layout);
        Assert.Contains("asp-page=\"/TaskReports/Index\"", layout);
        Assert.Contains("asp-page=\"/Requests/Index\"", layout);
        Assert.Contains("asp-page=\"/Scripts/Index\"", layout);
        Assert.Contains("asp-page=\"/Contacts/Index\"", layout);
    }

    [Fact]
    public void Newcomer_menu_entry_stays_visible_for_mentors_without_Read()
    {
        var layout = LoadLayout();

        // Newcomer must stay reachable for a mentor even without CanRead (ReadGate lets a mentor
        // through to /GetStarted regardless of Read), as well as for anyone with CanRead. A paired
        // newcomer without Read is also let through (ticket #296) — the condition still has to
        // contain the CanRead and IsMentor clauses this test guards.
        Assert.Contains("@if (CurrentUser.CanRead || CurrentUser.IsMentor || IsPairedNewcomer)", layout);
        Assert.Contains("asp-page=\"/GetStarted/Index\"", layout);
    }

    [Fact]
    public void User_menu_is_not_gated_on_CanRead()
    {
        var layout = LoadLayout();

        // The account/sign-out dropdown stays visible to any authenticated user, regardless of
        // capabilities — it only checks IsAuthenticated.
        Assert.Contains("@if (CurrentUser.IsAuthenticated)", layout);
        Assert.Contains("asp-page=\"/Account/Settings\"", layout);
        Assert.Contains("asp-page=\"/Account/Logout\"", layout);
    }
}
