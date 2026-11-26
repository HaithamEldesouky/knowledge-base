namespace Tests;

public class M12Tests
{
    [Fact]
    public void Step_edit_link_carries_the_newcomer()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Pages", "GetStarted", "Step.cshtml")))
            dir = Path.GetDirectoryName(dir);
        var html = File.ReadAllText(Path.Combine(dir!, "Pages", "GetStarted", "Step.cshtml"));

        var link = html.Split('\n').Single(l => l.Contains("asp-page=\"Manage\""));
        Assert.Contains("asp-route-newcomer=\"@Model.Newcomer\"", link);
    }
}
