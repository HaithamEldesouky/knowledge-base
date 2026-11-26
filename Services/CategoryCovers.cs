using ITKnowledgeBase.Models;

namespace ITKnowledgeBase.Services;

/// <summary>
/// The built-in "cover" banner a content item gets when nobody gave it a picture, so no card is
/// left as a bare letter. One rule, used when an item is saved (<see cref="CategoryCoverInterceptor"/>)
/// and by the startup backfill for rows saved before this existed.
/// <para>
/// A Queue entry (Request) takes its category's banner first — the category is the team
/// (Service Desk, Infra, Internal Applications…), which is what a reader filters by. Every other
/// type looks for a known word in its title and tags first, then its category, then a type default.
/// </para>
/// </summary>
public static class CategoryCovers
{
    /// <summary>The banners shipped in wwwroot/img/seed as cover-&lt;slug&gt;.svg. A test keeps this
    /// list and the folder in step.</summary>
    public static readonly IReadOnlySet<string> Slugs = new HashSet<string>(StringComparer.Ordinal)
    {
        "accounts", "allocation", "azure", "backup", "code", "compliance", "email", "general", "hardware",
        "infra", "internal-applications", "inventory", "network", "printing", "project", "report",
        "security", "service-desk", "software", "storage", "subscriptions", "teams", "vpn",
    };

    private static readonly (string Word, string Slug)[] Keywords =
    {
        ("vpn", "vpn"), ("password", "accounts"), ("login", "accounts"), ("account", "accounts"),
        ("print", "printing"), ("outlook", "email"), ("email", "email"), ("mail", "email"), ("exchange", "email"),
        ("teams", "teams"), ("backup", "backup"), ("restore", "backup"),
        ("disk", "storage"), ("drive", "storage"), ("volume", "storage"), ("storage", "storage"),
        ("defender", "security"), ("antivirus", "security"), ("security", "security"), ("violation", "security"), ("compliance", "compliance"),
        ("update", "software"), ("patch", "software"), ("install", "software"),
        ("network", "network"), ("dns", "network"), ("dhcp", "network"), ("connectivity", "network"), ("ip ", "network"),
        ("azure", "azure"), ("cloud", "azure"),
        ("datacenter", "hardware"), ("inventory", "inventory"), ("hardware", "hardware"), ("asset", "inventory"),
        ("subscription", "subscriptions"), ("licens", "subscriptions"),
    };

    public static string Url(string slug) => $"/img/seed/cover-{slug}.svg";

    /// <summary>The cover URL for <paramref name="item"/>, from its type, words and category.</summary>
    public static string For(IContentItem item) => item switch
    {
        Project p => Url(Pick("Project", $"{p.Name} {p.Tags}", null)),
        Solution s => Url(Pick("Solution", $"{s.Title} {s.Tags}", s.Category)),
        Script s => Url(Pick("Script", $"{s.Title} {s.Tags} {s.Language}", null)),
        TaskReport r => Url(Pick("TaskReport", $"{r.Title} {r.Tags}", r.Category)),
        Request r => Url(Pick("Request", $"{r.Title} {r.Tags}", r.Category, categoryFirst: true)),
        _ => Url("general"),
    };

    /// <summary>Choose a slug: a known word in the text, then the category, then the type's default
    /// (for a Queue entry the category comes first).</summary>
    public static string Pick(string type, string? text, string? category, bool categoryFirst = false)
    {
        var catSlug = Slug(category);
        if (categoryFirst && Slugs.Contains(catSlug)) return catSlug;

        var lower = (text ?? "").ToLowerInvariant();
        foreach (var (word, slug) in Keywords)
            if (lower.Contains(word) && Slugs.Contains(slug)) return slug;

        if (Slugs.Contains(catSlug)) return catSlug;
        return type switch { "Project" => "project", "Script" => "code", "TaskReport" => "report", _ => "general" };
    }

    /// <summary>"Internal Applications" → "internal-applications".</summary>
    public static string Slug(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var chars = s.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        return string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
    }
}
