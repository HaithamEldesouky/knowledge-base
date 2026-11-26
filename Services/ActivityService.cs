using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;

namespace ITKnowledgeBase.Services;

/// <summary>Records audit-log entries for content changes.</summary>
public class ActivityService
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly ILogger<ActivityService> _logger;
    public ActivityService(AppDbContext db, IUserContext user, ILogger<ActivityService> logger)
    {
        _db = db; _user = user; _logger = logger;
    }

    /// <summary>Log an action performed by the current signed-in user.</summary>
    public Task LogAsync(string action, string entityType, int entityId, string title)
        => LogAsync(action, entityType, entityId, title, _user.Name);

    /// <summary>Log an action attributed to a specific actor (e.g. an API key or the author of an
    /// approved change), not the request user. <paramref name="details"/> carries the rejection
    /// reason or the submitter behind an approval decision.</summary>
    public async Task LogAsync(string action, string entityType, int entityId, string title, string actor, string? details = null)
    {
        try
        {
            _db.ActivityLogs.Add(new ActivityLog
            {
                When = DateTime.UtcNow,
                UserName = actor.Length > 120 ? actor[..120] : actor,
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                Title = title,
                Details = string.IsNullOrWhiteSpace(details) ? null : (details.Length > 500 ? details[..500] : details)
            });
            await _db.SaveChangesAsync();
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Activity log write failed"); }
    }
}
