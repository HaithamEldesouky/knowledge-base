using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using UglyToad.PdfPig;
using A = DocumentFormat.OpenXml.Drawing;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Extracts plain text from uploaded attachments so their contents are searchable.
/// Supports PDF (PdfPig), Word .docx (OpenXml) and plain-text/code/config files.
/// Anything else (images, archives, legacy .doc, spreadsheets) returns null.
/// </summary>
public class AttachmentTextExtractor
{
    private readonly ILogger<AttachmentTextExtractor> _logger;
    public AttachmentTextExtractor(ILogger<AttachmentTextExtractor> logger) => _logger = logger;

    private const int MaxChars = 1_000_000; // cap stored text at ~1 MB

    private static readonly HashSet<string> PlainText = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".csv", ".tsv", ".log", ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".sh",
        ".py", ".sql", ".js", ".ts", ".pl", ".rb", ".json", ".xml", ".yml", ".yaml", ".ini",
        ".conf", ".config", ".reg", ".env"
    };

    /// <summary>Returns extracted text, or null if the type isn't extractable or extraction fails.</summary>
    public string? Extract(string localPath, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        try
        {
            string? text = ext switch
            {
                ".pdf" => ExtractPdf(localPath),
                ".docx" => ExtractDocx(localPath),
                ".xlsx" => ExtractXlsx(localPath),
                ".pptx" => ExtractPptx(localPath),
                _ when PlainText.Contains(ext) => File.ReadAllText(localPath),
                _ => null
            };
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            return text.Length > MaxChars ? text[..MaxChars] : text;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Text extraction failed for {File}", fileName);
            return null;
        }
    }

    private static string ExtractPdf(string path)
    {
        var sb = new StringBuilder();
        using var doc = PdfDocument.Open(path);
        foreach (var page in doc.GetPages())
        {
            sb.AppendLine(page.Text);
            if (sb.Length > MaxChars) break;
        }
        return sb.ToString();
    }

    private static string ExtractDocx(string path)
    {
        using var doc = WordprocessingDocument.Open(path, false);
        return doc.MainDocumentPart?.Document?.Body?.InnerText ?? string.Empty;
    }

    private static string ExtractXlsx(string path)
    {
        var sb = new StringBuilder();
        using var doc = SpreadsheetDocument.Open(path, false);
        var wb = doc.WorkbookPart;
        // Most cell text lives in the shared-string table.
        var sst = wb?.SharedStringTablePart?.SharedStringTable;
        if (sst is not null)
            foreach (var item in sst.Elements<SharedStringItem>())
            {
                sb.AppendLine(item.InnerText);
                if (sb.Length > MaxChars) break;
            }
        return sb.ToString();
    }

    private static string ExtractPptx(string path)
    {
        var sb = new StringBuilder();
        using var doc = PresentationDocument.Open(path, false);
        var slideParts = doc.PresentationPart?.SlideParts;
        if (slideParts is not null)
            foreach (var slide in slideParts)
            {
                var texts = slide.Slide?.Descendants<A.Text>().Select(t => t.Text) ?? Enumerable.Empty<string>();
                sb.AppendLine(string.Join(" ", texts));
                if (sb.Length > MaxChars) break;
            }
        return sb.ToString();
    }
}
