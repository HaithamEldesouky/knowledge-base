using System.Net;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>Tells admins how an update ended. The helper cannot reach the database or SMTP
/// settings, so it only writes status.json; the app reports a finished status once, through the
/// Activity log and an email to every admin with an address.</summary>
public sealed partial class UpdateService
{
    /// <summary>Report the latest finished request if it has not been reported yet. Returns true when it did.</summary>
    public async Task<bool> ReportAsync(CancellationToken ct = default)
    {
        var last = GetState().Last;
        if (last == null || last.State == "running" || last.FinishedAt == null) return false;
        if (File.Exists(ReportedFile) && File.ReadAllText(ReportedFile).Trim() == last.Id) return false;
        // Mark first: a crash between the two would at worst skip one email, never repeat them forever.
        File.WriteAllText(ReportedFile, last.Id);

        var (action, subject) = (last.Action, last.State) switch
        {
            ("rollback", "rolled-back") => ("Rolled back", $"IT Knowledge Base rolled back to {last.ToVersion}"),
            (_, "succeeded") => ("Updated", $"IT Knowledge Base updated to {last.ToVersion}"),
            (_, "rolled-back") => ("Update rolled back", $"IT Knowledge Base update to {last.ToVersion} failed and was rolled back"),
            ("rollback", _) => ("Rollback failed", $"IT Knowledge Base rollback to {last.ToVersion} failed"),
            _ => ("Update failed", $"IT Knowledge Base update to {last.ToVersion} failed"),
        };
        await _activity.LogAsync(action, "System", 0, $"Version {last.FromVersion} → {last.ToVersion}", last.RequestedBy, last.Message);

        var to = await _db.Users.Where(u => u.Role == "Admin" && u.Email != null && u.Email != "")
            .Select(u => u.Email!).ToListAsync(ct);
        if (to.Count > 0)
        {
            var body = $"<p>{WebUtility.HtmlEncode(subject)}.</p>"
                + $"<p>Requested by {WebUtility.HtmlEncode(last.RequestedBy)}; finished {last.FinishedAt:yyyy-MM-dd HH:mm} UTC.</p>"
                + (string.IsNullOrWhiteSpace(last.Message) ? "" : $"<p>{WebUtility.HtmlEncode(last.Message)}</p>")
                + "<p>Details are on Account &amp; settings → Update.</p>";
            await _email.SendAsync(subject, body, string.Join(",", to));
        }
        return true;
    }
}

/// <summary>Checks every 30 seconds whether the update helper has finished, and reports it
/// (<see cref="UpdateService.ReportAsync"/>) — so the email goes out even if no admin is watching the page.</summary>
public sealed class UpdateReporter : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<UpdateReporter> _log;
    public UpdateReporter(IServiceScopeFactory scopes, ILogger<UpdateReporter> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<UpdateService>().ReportAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Update report failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
