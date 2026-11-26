namespace ITKnowledgeBase.Services;

public static class TagUtil
{
    /// <summary>Split a comma-separated tag string into trimmed, non-empty tags.</summary>
    public static string[] Split(string? tags) =>
        string.IsNullOrWhiteSpace(tags)
            ? Array.Empty<string>()
            : tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                  .Distinct(StringComparer.OrdinalIgnoreCase)
                  .ToArray();
}
