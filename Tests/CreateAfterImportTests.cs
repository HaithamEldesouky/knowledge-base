using System.Text.RegularExpressions;

namespace Tests;

/// <summary>Create after an import: the import posts to ?handler=Import and re-renders the page there, so
/// the Create form must name its own page. Without an action it posted back to the import handler, which
/// answered "Choose a .docx or .zip file to import." and saved nothing — found in the v2.3 retest.</summary>
public class CreateAfterImportTests
{
    private static string Read(string relative)
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, relative)))
            dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, relative));
    }

    [Theory]
    [InlineData("Solutions")]
    [InlineData("Projects")]
    [InlineData("Scripts")]
    [InlineData("TaskReports")]
    public void Create_form_posts_to_its_own_page_not_the_current_url(string area)
    {
        var page = Read(Path.Combine("Pages", area, "Create.cshtml"));

        Assert.Contains("<partial name=\"_ImportBox\"", page);
        var forms = Regex.Matches(page, "<form [^>]*>").Select(m => m.Value).ToList();
        Assert.Single(forms);
        Assert.Contains("asp-page=\"Create\"", forms[0]);
        Assert.DoesNotContain("asp-page-handler", forms[0]);
    }
}
