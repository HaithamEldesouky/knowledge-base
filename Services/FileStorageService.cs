using Microsoft.AspNetCore.StaticFiles;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Stores uploaded files on the local disk under App_Data/uploads and returns a
/// public URL (served under /media). Keeping uploads outside wwwroot means they
/// survive redeploys and are easy to back up alongside the DB.
/// </summary>
public class FileStorageService
{
    private readonly string _uploadRoot;
    private readonly ILogger<FileStorageService> _logger;

    // Editor media (inline images/videos) and a featured video's WebVTT captions.
    private static readonly Dictionary<string, string[]> MediaKinds = new()
    {
        ["image"] = new[] { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".bmp" },
        ["video"] = new[] { ".mp4", ".webm", ".ogg", ".mov", ".m4v" },
        ["captions"] = new[] { ".vtt" },
    };

    /// <summary>Content types for serving /media: the framework's map plus WebVTT, which it lacks
    /// (an unmapped extension is not served at all, so captions would 404).</summary>
    public static FileExtensionContentTypeProvider MediaContentTypes()
    {
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".vtt"] = "text/vtt";
        return types;
    }

    // Attachments (downloadable files). Media types plus common IT documents,
    // scripts, configs and archives. Dangerous binaries are excluded.
    private static readonly HashSet<string> AttachmentExts = new(StringComparer.OrdinalIgnoreCase)
    {
        // media
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".bmp", ".mp4", ".webm", ".ogg", ".mov", ".m4v",
        // documents
        ".pdf", ".txt", ".md", ".rtf", ".csv", ".tsv", ".log", ".docx", ".xlsx", ".pptx", ".doc", ".xls", ".ppt", ".vsdx",
        // scripts / code
        ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".sh", ".py", ".sql", ".js", ".ts", ".pl", ".rb",
        // config / data
        ".json", ".xml", ".yml", ".yaml", ".ini", ".conf", ".config", ".reg", ".env",
        // archives
        ".zip", ".7z", ".gz", ".tar", ".rar",
    };

    public const long MaxBytes = 200L * 1024 * 1024; // 200 MB per file

    /// <summary>The URL prefix every stored upload is served under.</summary>
    public const string MediaPrefix = "/media/";

    // A picture that ships with the site (wwwroot/img/seed), such as a seeded article's cover. One file name, no
    // folders, and it can't start with a dot, so ".." never matches.
    private static readonly System.Text.RegularExpressions.Regex BuiltInImagePattern = new(@"^/img/seed/\w[\w.-]*$");

    /// <summary>Is this the address of one of the site's built-in pictures (<c>/img/seed/…</c>)?</summary>
    public static bool IsBuiltInImage(string? url) => url is not null && BuiltInImagePattern.IsMatch(url);

    /// <summary>A thumbnail address a new item may carry in (an import's): one of our uploads or a built-in picture.</summary>
    public static bool IsOwnThumbnail(string url) => url.StartsWith(MediaPrefix) || IsBuiltInImage(url);

    public FileStorageService(IWebHostEnvironment env, ILogger<FileStorageService> logger)
    {
        _uploadRoot = Path.Combine(env.ContentRootPath, "App_Data", "uploads");
        Directory.CreateDirectory(_uploadRoot);
        _logger = logger;
    }

    public string UploadRoot => _uploadRoot;

    /// <summary>Maps a public /media URL back to its file on disk.</summary>
    public string LocalPath(string url) => Path.Combine(_uploadRoot, Path.GetFileName(url));

    /// <summary>Removes the stored file behind a /media URL. Best effort: a missing or locked file is left alone.</summary>
    public void Delete(string url)
    {
        var local = LocalPath(url);
        try { if (File.Exists(local)) File.Delete(local); }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not delete upload {Path}", local); }
    }

    public static string? MediaKindFor(string extension)
    {
        extension = extension.ToLowerInvariant();
        foreach (var (kind, exts) in MediaKinds)
            if (exts.Contains(extension))
                return kind;
        return null;
    }

    /// <summary>Saves inline editor media (image/video) or captions. Returns (publicUrl, kind).</summary>
    public async Task<(string Url, string Kind)> SaveAsync(IFormFile file, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(file.FileName);
        var kind = MediaKindFor(ext);
        if (kind is null)
            throw new InvalidOperationException($"File type '{ext}' is not allowed here.");
        var url = await SaveCoreAsync(file, ext, ct);
        return (url, kind);
    }

    /// <summary>Saves media that is not an upload — a file inside an import zip, an image inside a Word file —
    /// under the same rules as <see cref="SaveAsync(IFormFile, CancellationToken)"/>: an allowed media type, not empty,
    /// not over <see cref="MaxBytes"/>. Returns (publicUrl, kind).</summary>
    public (string Url, string Kind) Save(Stream data, string fileName)
    {
        var ext = Path.GetExtension(fileName);
        var kind = MediaKindFor(ext)
            ?? throw new InvalidOperationException($"File type '{ext}' is not allowed here.");
        var name = $"{Guid.NewGuid():N}{ext.ToLowerInvariant()}";
        var fullPath = Path.Combine(_uploadRoot, name);
        long written = 0;
        try
        {
            using (var stream = new FileStream(fullPath, FileMode.CreateNew))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = data.Read(buffer, 0, buffer.Length)) > 0)
                {
                    written += read;
                    if (written > MaxBytes) throw new InvalidOperationException($"File exceeds the {MaxBytes / (1024 * 1024)} MB limit.");
                    stream.Write(buffer, 0, read);
                }
            }
            if (written == 0) throw new InvalidOperationException("Empty file.");
        }
        catch
        {
            try { File.Delete(fullPath); } catch { /* best effort */ }
            throw;
        }
        _logger.LogInformation("Stored imported media {Name} ({Bytes} bytes)", name, written);
        return (MediaPrefix + name, kind);
    }

    /// <summary>Saves a downloadable attachment. Returns (publicUrl, sizeBytes, contentType).</summary>
    public async Task<(string Url, long Size, string? ContentType)> SaveAttachmentAsync(IFormFile file, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(file.FileName);
        if (string.IsNullOrEmpty(ext) || !AttachmentExts.Contains(ext))
            throw new InvalidOperationException($"File type '{ext}' is not allowed as an attachment.");
        var url = await SaveCoreAsync(file, ext, ct);
        return (url, file.Length, file.ContentType);
    }

    private async Task<string> SaveCoreAsync(IFormFile file, string ext, CancellationToken ct)
    {
        if (file.Length == 0)
            throw new InvalidOperationException("Empty file.");
        if (file.Length > MaxBytes)
            throw new InvalidOperationException($"File exceeds the {MaxBytes / (1024 * 1024)} MB limit.");

        var name = $"{Guid.NewGuid():N}{ext.ToLowerInvariant()}";
        var fullPath = Path.Combine(_uploadRoot, name);
        await using (var stream = new FileStream(fullPath, FileMode.CreateNew))
        {
            await file.CopyToAsync(stream, ct);
        }
        _logger.LogInformation("Stored upload {Name} ({Bytes} bytes)", name, file.Length);
        return MediaPrefix + name;
    }
}
