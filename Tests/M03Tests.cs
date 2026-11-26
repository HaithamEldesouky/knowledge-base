namespace Tests;

/// <summary>The Access denied page must not tell a user without Read that they have view access.</summary>
public class M03Tests
{
    private static string PageSource()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Pages", "AccessDenied.cshtml")))
            dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "Pages", "AccessDenied.cshtml"));
    }

    [Fact]
    public void AccessDenied_branches_on_read_and_has_no_access_message()
    {
        var src = PageSource();

        Assert.Matches(@"@if\s*\(\s*Model\.CanRead\s*\)", src);
        Assert.Contains("ITKnowledgeBase.Pages.AccessDeniedModel", src);
        Assert.DoesNotContain("@inject", src);
        Assert.Contains("You do not have access to the knowledge base", src);
    }
}
