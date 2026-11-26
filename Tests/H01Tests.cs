namespace Tests;

/// <summary>
/// Guards the attachments panel script: a raw line break inside a single-quoted JS string
/// stops the whole script parsing, which kills Add files, drag-and-drop and remove.
/// </summary>
public class H01Tests
{
    [Fact]
    public void Attachments_script_has_no_string_literal_spanning_lines()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ITKnowledgeBase.csproj")))
            dir = dir.Parent;
        var path = Path.Combine(dir?.FullName ?? ".", "Pages", "Shared", "_Attachments.cshtml");

        var lines = File.ReadAllLines(path);
        var start = Array.FindIndex(lines, l => l.Contains("<script"));
        Assert.True(start >= 0);

        var broken = new List<int>();
        for (var i = start; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith("//")) continue;
            var quotes = 0;
            for (var c = 0; c < line.Length; c++)
            {
                if (line[c] == '\\') { c++; continue; }
                if (line[c] == '\'') quotes++;
            }
            if (quotes % 2 != 0) broken.Add(i + 1);
        }

        Assert.True(broken.Count == 0, "Unbalanced single quotes on lines: " + string.Join(", ", broken));
    }
}
