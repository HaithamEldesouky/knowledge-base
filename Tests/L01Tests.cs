using Xunit;

namespace Tests;

/// <summary>L01: unticking Admin on Account &amp; settings must re-enable the capability boxes and
/// reset them to the person's own grants. The behaviour is view script, so these checks pin the markup it needs.</summary>
public class L01Tests
{
    private static string View() => RepoFile.Read("Pages", "Account", "_SettingsUsers.cshtml");

    [Theory]
    [InlineData("canRead")]
    [InlineData("canWrite")]
    [InlineData("canDelete")]
    [InlineData("isMentor")]
    public void Capability_box_carries_own_grant(string name)
    {
        var line = View().Split('\n').Single(l => l.Contains($"name=\"{name}\""));

        Assert.Contains("data-own=", line);
        Assert.Matches("data-own=\"@\\(.*\\)\"\\s", line);
    }

    [Fact]
    public void Unticking_admin_reenables_and_resets_boxes()
    {
        var view = View();

        Assert.Contains("c.disabled = false;", view);
        Assert.Contains("c.checked = c.dataset.own === '1';", view);
    }
}
