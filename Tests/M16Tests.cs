namespace Tests;

public class M16Tests
{
    [Fact]
    public void Users_tab_gives_users_and_mentors_the_full_row()
    {
        var html = RepoFile.Read("Pages", "Account", "Settings.cshtml");

        Assert.Contains("<div class=\"col-12\"><partial name=\"_SettingsUsers\"", html);
        Assert.Contains("<div class=\"col-12\"><partial name=\"_SettingsMentors\"", html);
    }

    [Fact]
    public void Users_table_keeps_row_actions_in_one_cell()
    {
        var html = RepoFile.Read("Pages", "Account", "_SettingsUsers.cshtml");

        Assert.Contains("<th class=\"text-center\">Mentor</th><th></th>\n", html.Replace("\r\n", "\n"));
        Assert.DoesNotContain("<th></th><th></th>", html);
    }
}
