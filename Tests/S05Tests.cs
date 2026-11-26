namespace Tests;

public class S05Tests
{
    [Fact]
    public void Users_tab_help_text_says_sessions_end_immediately()
    {
        var html = RepoFile.Read("Pages", "Account", "_SettingsUsers.cshtml");

        Assert.Contains("Rights changes end the person's open sessions immediately.", html);
        Assert.DoesNotContain("next time that person signs in", html);
    }
}
