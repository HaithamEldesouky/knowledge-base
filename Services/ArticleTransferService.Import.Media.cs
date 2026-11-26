using System.IO.Compression;

namespace ITKnowledgeBase.Services;

public sealed partial class ArticleTransferService
{
    /// <summary>Store the media an export carries and point the matching fields at it. Attachments and inline videos are
    /// only counted: an attachment needs the article to exist first, and an inline video is just a note in the document.</summary>
    private void ReadMedia(ZipArchive zip, TransferSpec spec, Dictionary<string, string?> values, List<string> notes)
    {
        var attachments = 0;
        foreach (var entry in zip.Entries.Where(e => e.Length > 0))
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.StartsWith("media/attachments/", StringComparison.OrdinalIgnoreCase)) { attachments++; continue; }
            if (name.StartsWith("media/inline/", StringComparison.OrdinalIgnoreCase)) continue;

            (string? property, string? kind) = Path.GetFileNameWithoutExtension(name).ToLowerInvariant() switch
            {
                "thumbnail" when name.StartsWith("media/", StringComparison.OrdinalIgnoreCase) => ("ThumbnailUrl", "image"),
                "featured-video" when HasField(spec, "VideoUrl") => ("VideoUrl", "video"),
                "captions" when HasField(spec, "VideoUrl") => ("VideoCaptionsUrl", "captions"),
                _ => (null, null),
            };
            if (property is null) continue;
            StoreEntry(entry, property, kind!, values, notes);
        }
        if (attachments > 0)
            notes.Add($"{attachments} attachment file{(attachments == 1 ? "" : "s")} in the zip {(attachments == 1 ? "was" : "were")} not imported — add {(attachments == 1 ? "it" : "them")} on the article once it is created.");
    }

    private static bool HasField(TransferSpec spec, string property) => spec.Fields.Any(f => f.Property == property);

    private void StoreEntry(ZipArchiveEntry entry, string property, string expectedKind, Dictionary<string, string?> values, List<string> notes)
    {
        if (FileStorageService.MediaKindFor(Path.GetExtension(entry.Name)) != expectedKind)
        {
            notes.Add($"“{entry.Name}” is not a {expectedKind} file, so it was left out.");
            return;
        }
        try
        {
            using var data = entry.Open();
            values[property] = _storage.Save(data, entry.Name).Url;
        }
        catch (InvalidOperationException ex)
        {
            notes.Add($"“{entry.Name}” was left out: {ex.Message}");
        }
    }
}
