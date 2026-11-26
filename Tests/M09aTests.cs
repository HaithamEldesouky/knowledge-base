namespace Tests;

/// <summary>The import box shows the model-level import error itself, so a refused file is not met with a silent form.</summary>
public class M09aTests
{
    [Fact]
    public void Import_box_renders_the_model_level_error()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Pages", "Shared", "_ImportBox.cshtml")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);

        var markup = File.ReadAllText(Path.Combine(dir!, "Pages", "Shared", "_ImportBox.cshtml"));

        Assert.Contains("ViewData.ModelState.TryGetValue(string.Empty", markup);
        Assert.Contains("error.ErrorMessage", markup);
    }
}
