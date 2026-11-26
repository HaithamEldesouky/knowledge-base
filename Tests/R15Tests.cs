using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>
/// Guards the attachment panel's client-side size pre-check: past the 200 MB limit the
/// connection used to reset mid-upload and the user saw only "Upload error: TypeError: Failed
/// to fetch". The panel must refuse an oversize file before it ever reaches the network, and
/// name it as "over 200 MB" rather than leave the old unexplained failure.
/// </summary>
public class R15Tests
{
    private static string PanelSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ITKnowledgeBase.csproj")))
            dir = dir.Parent;
        var path = Path.Combine(dir?.FullName ?? ".", "Pages", "Shared", "_Attachments.cshtml");
        return File.ReadAllText(path);
    }

    [Fact]
    public void Panel_checks_each_file_against_the_server_size_limit_before_uploading()
    {
        var src = PanelSource();

        // The limit is read from the same constant the server enforces, not a hardcoded copy.
        Assert.Contains("FileStorageService.MaxBytes", src);
        Assert.Contains("f.size > maxBytes", src);
    }

    [Fact]
    public void Panel_names_an_oversize_file_as_over_200_mb_before_sending_the_request()
    {
        var src = PanelSource();

        Assert.Contains("over 200 MB", src);
    }

    [Fact]
    public void Design_limit_is_still_200_mb()
    {
        // Confirms the figure named in the panel's message matches the real limit, so the two
        // never drift apart.
        Assert.Equal(200L * 1024 * 1024, FileStorageService.MaxBytes);
    }

    [Fact]
    public void Panel_also_checks_the_combined_size_of_the_whole_selection()
    {
        var src = PanelSource();

        // Several files can each pass the per-file check yet still exceed the server's combined
        // multipart body limit (ServiceRegistration's MultipartBodyLengthLimit, set to the same
        // FileStorageService.MaxBytes constant) — the panel must sum the selection and check it too.
        Assert.Contains("totalBytes > maxBytes", src);
    }

    [Fact]
    public void Combined_size_message_is_distinct_from_the_per_file_message()
    {
        var src = PanelSource();

        // The combined-selection refusal must name the total/number of files, not reuse the
        // exact per-file "over 200 MB" wording, so the user understands which limit was hit.
        Assert.Contains("combined upload limit", src);
    }
}
