namespace Tests;

/// <summary>
/// Guards the Newcomer menu entry's visibility condition in _Layout.cshtml: a paired newcomer
/// without Read must still see it, alongside the existing CanRead/IsMentor cases.
/// </summary>
public class S10Tests
{
    [Fact]
    public void Newcomer_menu_entry_checks_CanRead_IsMentor_and_IsPairedNewcomer()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ITKnowledgeBase.csproj")))
            dir = dir.Parent;
        var path = Path.Combine(dir?.FullName ?? ".", "Pages", "Shared", "_Layout.cshtml");

        var lines = File.ReadAllLines(path);
        var index = Array.FindIndex(lines, l => l.Contains("GetStarted/Index"));
        Assert.True(index >= 0);

        var condition = lines
            .Take(index)
            .Reverse()
            .FirstOrDefault(l => l.TrimStart().StartsWith("@if"));
        Assert.NotNull(condition);

        Assert.Contains("CurrentUser.CanRead", condition);
        Assert.Contains("CurrentUser.IsMentor", condition);
        Assert.Contains("IsPairedNewcomer", condition);
    }
}
