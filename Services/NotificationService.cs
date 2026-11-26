using System.Text.RegularExpressions;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>Creates and reads in-app notifications. Currently powers @mentions in notes.</summary>
public partial class NotificationService
{
    private readonly AppDbContext _db;
    public NotificationService(AppDbContext db) => _db = db;

    [GeneratedRegex(@"@([A-Za-z0-9._\-]+)")]
    private static partial Regex MentionRegex();

    /// <summary>Parse @username tokens in <paramref name="body"/> and notify each matched
    /// user (except the author). Silent if nothing matches.</summary>
    public async Task CreateMentionsAsync(string body, string authorName, string authorUsername,
        string itemType, int itemId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(body)) return;

        var tokens = MentionRegex().Matches(body)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .Distinct().ToHashSet();
        if (tokens.Count == 0) return;

        var users = await _db.Users.Select(u => new { u.Username, u.DisplayName }).ToListAsync(ct);
        var targets = users.Where(u => tokens.Contains(u.Username.ToLowerInvariant())
                                    || tokens.Contains(u.DisplayName.Replace(" ", "").ToLowerInvariant()))
            .Select(u => u.Username)
            .Where(u => !string.Equals(u, authorUsername, StringComparison.OrdinalIgnoreCase))
            .Distinct().ToList();
        if (targets.Count == 0) return;

        var title = await _db.ResolveTitleAsync(itemType, itemId, ignoreFilters: true, ct) ?? itemType;
        var text = $"{authorName} mentioned you in a note on {itemType} “{title}”";
        var url = $"/{itemType}s/Details/{itemId}";

        foreach (var uname in targets)
            _db.Notifications.Add(new Notification { Username = uname, Text = text, Url = url });
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Raise the same bell notification for several users at once. Silent when nobody
    /// is targeted.</summary>
    public async Task NotifyAsync(IEnumerable<string> usernames, string text, string? url, CancellationToken ct = default)
    {
        var targets = usernames
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (targets.Count == 0) return;

        foreach (var uname in targets)
            _db.Notifications.Add(new Notification
            {
                Username = uname,
                Text = text.Length > 400 ? text[..400] : text,
                Url = url
            });
        await _db.SaveChangesAsync(ct);
    }

    public Task<int> UnreadCountAsync(string username, CancellationToken ct = default)
        => _db.Notifications.CountAsync(n => n.Username == username && !n.IsRead, ct);

    public Task<List<Notification>> RecentAsync(string username, int take, CancellationToken ct = default)
        => _db.Notifications.Where(n => n.Username == username)
            .OrderByDescending(n => n.CreatedAt).Take(take).ToListAsync(ct);

    public Task<List<Notification>> AllAsync(string username, CancellationToken ct = default)
        => _db.Notifications.Where(n => n.Username == username)
            .OrderByDescending(n => n.CreatedAt).ToListAsync(ct);

    public async Task<string?> MarkReadAsync(int id, string username, CancellationToken ct = default)
    {
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.Username == username, ct);
        if (n is null) return null;
        if (!n.IsRead) { n.IsRead = true; await _db.SaveChangesAsync(ct); }
        return n.Url;
    }

    public async Task MarkAllReadAsync(string username, CancellationToken ct = default)
    {
        await _db.Notifications.Where(n => n.Username == username && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);
    }
}
