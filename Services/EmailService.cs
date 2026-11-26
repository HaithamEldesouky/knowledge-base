using System.Net;
using System.Net.Mail;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;

namespace ITKnowledgeBase.Services;

/// <summary>Sends notification emails through the corporate SMTP relay, using the settings row.</summary>
public class EmailService
{
    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly ILogger<EmailService> _logger;

    public EmailService(AppDbContext db, IHttpContextAccessor http, ILogger<EmailService> logger)
    {
        _db = db; _http = http; _logger = logger;
    }

    public async Task<AppSetting> GetSettingsAsync() => await _db.Settings.FindAsync(1) ?? new AppSetting();

    /// <summary>Send an email. Returns (ok, error) — never throws. recipientsOverride is comma-separated.</summary>
    public virtual async Task<(bool ok, string? error)> SendAsync(string subject, string htmlBody, string? recipientsOverride = null)
    {
        var s = await GetSettingsAsync();
        var to = (recipientsOverride ?? s.Recipients ?? "")
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (to.Length == 0) return (false, "No recipients configured.");
        if (string.IsNullOrWhiteSpace(s.SmtpHostInternal)) return (false, "SMTP host is not configured.");

        try
        {
            using var msg = new MailMessage { From = new MailAddress(s.FromAddress), Subject = subject, Body = htmlBody, IsBodyHtml = true };
            foreach (var r in to) msg.To.Add(r);
            using var client = new SmtpClient(s.SmtpHostInternal, s.SmtpPort) { EnableSsl = false, Timeout = 15000, DeliveryMethod = SmtpDeliveryMethod.Network };
            await client.SendMailAsync(msg);
            _logger.LogInformation("Sent email '{Subject}' via {Host} to {To}", subject, s.SmtpHostInternal, string.Join(",", to));
            return (true, null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Email send failed via {Host}", s.SmtpHostInternal);
            return (false, Describe(ex));
        }
    }

    /// <summary>The exception message plus its inner exceptions' — SmtpException alone says only "Failure sending mail."</summary>
    public static string Describe(Exception ex)
    {
        var parts = new List<string> { ex.Message };
        for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
            if (!parts.Contains(inner.Message)) parts.Add(inner.Message);
        return string.Join(" ", parts);
    }

    /// <summary>Notify (if enabled) that a content item was created or updated. Never throws.</summary>
    public async Task NotifyContentChangeAsync(string type, string title, string action, string byUser, string relativeUrl)
    {
        try
        {
            var s = await GetSettingsAsync();
            if (!s.NotificationsEnabled) return;
            if (action == "created" && !s.NotifyOnCreate) return;
            if (action == "updated" && !s.NotifyOnEdit) return;

            var link = AbsoluteUrl(relativeUrl);
            // "Task report", never the raw "TaskReport" / "taskreport".
            var name = ApprovalService.TypeName(type);
            var typeLower = name.ToLowerInvariant();
            var verb = action == "created" ? "added" : "updated";
            var subject = action == "created" ? $"New {typeLower} added — {title}" : $"{name} updated — {title}";

            var card = Card(name, title, $"{char.ToUpper(verb[0]) + verb[1..]} by {Enc(byUser)} &middot; {DateTime.Now:dd MMM yyyy, HH:mm}");
            var button = Button(link, "Open in the Knowledge Base");

            var inner =
                $"<p style='margin:0 0 4px;font-size:15px;color:#1f2933'>Hello,</p>" +
                $"<p style='margin:0 0 16px;font-size:15px;color:#334155'>A {typeLower} was just <strong>{verb}</strong> in the IT Knowledge Base:</p>" +
                card + button;

            await SendAsync(subject, Shell(inner), string.Join(",", (s.Recipients ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
        }
        catch (Exception ex) { _logger.LogWarning(ex, "NotifyContentChange failed"); }
    }

    /// <summary>Tell the admins a change is waiting for them. Sent whatever the notification
    /// toggles say — an approval queue nobody is told about is a queue that never empties.
    /// Never throws.</summary>
    public async Task NotifyApprovalSubmittedAsync(string recipients, string submittedBy, string what, string title, string reviewUrl)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(recipients)) return;
            var button = Button(AbsoluteUrl(reviewUrl), "Review the change");
            var inner =
                "<p style='margin:0 0 4px;font-size:15px;color:#1f2933'>Hello,</p>" +
                $"<p style='margin:0 0 16px;font-size:15px;color:#334155'><strong>{Enc(submittedBy)}</strong> submitted a change that needs approval:</p>" +
                Card("Awaiting approval", title, $"{Enc(what)} &middot; {DateTime.Now:dd MMM yyyy, HH:mm}") + button;
            await SendAsync($"Approval needed — {title}", Shell(inner), recipients);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "NotifyApprovalSubmitted failed"); }
    }

    /// <summary>Tell the author their change was approved or rejected. Never throws.</summary>
    public async Task NotifyApprovalDecisionAsync(string recipients, bool approved, string reviewedBy,
        string what, string title, string? reason, string? itemUrl, bool edited = false)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(recipients)) return;
            var verdict = approved ? (edited ? "approved with edits" : "approved") : "rejected";
            var button = approved && itemUrl is not null
                ? Button(AbsoluteUrl(itemUrl), "Open in the Knowledge Base")
                : "";
            var why = approved || string.IsNullOrWhiteSpace(reason) ? "" :
                $"<p style='margin:16px 0 0;font-size:15px;color:#334155'><strong>Reason:</strong> {Enc(reason)}</p>";
            var inner =
                "<p style='margin:0 0 4px;font-size:15px;color:#1f2933'>Hello,</p>" +
                $"<p style='margin:0 0 16px;font-size:15px;color:#334155'>Your change was <strong>{verdict}</strong> by {Enc(reviewedBy)}:</p>" +
                Card(approved ? "Approved" : "Rejected", title, Enc(what)) + why + button;
            await SendAsync($"Change {verdict} — {title}", Shell(inner), recipients);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "NotifyApprovalDecision failed"); }
    }

    /// <summary>Tell one author that the changes they had waiting were closed together, because the
    /// item they were queued against was deleted. One mail however many changes they had: each send
    /// is synchronous, so a mail per change made a delete take seconds longer per pending change.
    /// <paramref name="changes"/> is one already-worded line per closed change. Never throws.</summary>
    public async Task NotifyChangesClosedAsync(string recipients, string closedBy, string itemName,
        IReadOnlyList<string> changes)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(recipients) || changes.Count == 0) return;
            var many = changes.Count > 1;
            var lead = many ? $"Your {changes.Count} pending changes were <strong>closed</strong>" : "Your pending change was <strong>closed</strong>";
            var list = "<ul style='margin:16px 0 0;padding-left:20px;font-size:15px;color:#334155'>" +
                string.Join("", changes.Select(c => $"<li style='margin:0 0 6px'>{Enc(c)}</li>")) + "</ul>";
            var inner =
                "<p style='margin:0 0 4px;font-size:15px;color:#1f2933'>Hello,</p>" +
                $"<p style='margin:0 0 16px;font-size:15px;color:#334155'>{lead} by {Enc(closedBy)}, because “{Enc(itemName)}” was deleted:</p>" +
                Card("Closed", itemName, $"{(many ? $"{changes.Count} changes" : "1 change")} closed &middot; {DateTime.Now:dd MMM yyyy, HH:mm}") +
                list;
            await SendAsync($"{(many ? "Changes" : "Change")} closed — {itemName}", Shell(inner), recipients);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "NotifyChangesClosed failed"); }
    }

    /// <summary>Tell a mentor their newcomer completed a roadmap step. Never throws.</summary>
    public async Task NotifyMentorStepAsync(string recipients, string newcomer, string step, int done, int total, string menteesUrl)
    {
        try
        {
            var inner =
                "<p style='margin:0 0 4px;font-size:15px;color:#1f2933'>Hello,</p>" +
                $"<p style='margin:0 0 16px;font-size:15px;color:#334155'><strong>{Enc(newcomer)}</strong> completed a step on the newcomer roadmap:</p>" +
                Card("Step completed", step, $"{done} of {total} steps complete &middot; {DateTime.Now:dd MMM yyyy, HH:mm}") +
                Button(AbsoluteUrl(menteesUrl), "See their progress");
            await SendAsync($"{newcomer} completed “{step}”", Shell(inner), recipients);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "NotifyMentorStep failed"); }
    }

    /// <summary>Tell a mentor their newcomer finished the whole roadmap and is ready for
    /// handover. Never throws.</summary>
    public async Task NotifyMentorHandoverAsync(string recipients, string newcomer, string menteesUrl)
    {
        try
        {
            var inner =
                "<p style='margin:0 0 4px;font-size:15px;color:#1f2933'>Hello,</p>" +
                $"<p style='margin:0 0 16px;font-size:15px;color:#334155'><strong>{Enc(newcomer)}</strong> completed every step on the newcomer roadmap.</p>" +
                Card("Ready for handover", newcomer, "Confirm the handover once you're satisfied.") +
                Button(AbsoluteUrl(menteesUrl), "Confirm handover");
            await SendAsync($"{newcomer} is ready for handover", Shell(inner), recipients);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "NotifyMentorHandover failed"); }
    }

    /// <summary>The call-to-action button shared by the notification templates. Empty when the
    /// request context can't produce an absolute link.</summary>
    private static string Button(string? link, string text) => link is null ? "" :
        $"<div style='margin:22px 0 6px'><a href='{link}' style='background:#1f5fbf;color:#ffffff;text-decoration:none;padding:11px 20px;border-radius:8px;font-weight:600;display:inline-block'>{Enc(text)}</a></div>";

    /// <summary>The boxed item summary shared by the notification templates.</summary>
    private static string Card(string label, string title, string meta) =>
        "<table role='presentation' cellpadding='0' cellspacing='0' style='width:100%;border:1px solid #e3e8ef;border-radius:10px;background:#f8fafc'>" +
        "<tr><td style='padding:16px 18px'>" +
        $"<div style='font-size:11px;font-weight:700;letter-spacing:.6px;text-transform:uppercase;color:#1f5fbf'>{Enc(label)}</div>" +
        $"<div style='font-size:18px;font-weight:600;color:#1f2933;margin:5px 0 6px'>{Enc(title)}</div>" +
        $"<div style='font-size:13px;color:#64748b'>{meta}</div>" +
        "</td></tr></table>";

    /// <summary>Send a friendly test email using the same template.</summary>
    public async Task<(bool ok, string? error)> SendTestAsync(string? to)
    {
        var inner =
            "<p style='margin:0 0 4px;font-size:15px;color:#1f2933'>Hello,</p>" +
            "<p style='margin:0 0 16px;font-size:15px;color:#334155'>This is a test message from the <strong>IT Knowledge Base</strong>. " +
            "If you're reading it, email notifications are configured correctly.</p>";
        return await SendAsync("IT Knowledge Base — test email", Shell(inner), to);
    }

    /// <summary>Wrap content in the branded email shell (inline styles for email-client compatibility).</summary>
    private static string Shell(string innerHtml) =>
        "<div style='background:#f1f5f9;padding:24px 12px;font-family:Segoe UI,Roboto,Arial,sans-serif'>" +
        "<table role='presentation' cellpadding='0' cellspacing='0' style='max-width:560px;margin:0 auto;width:100%;background:#ffffff;border:1px solid #e3e8ef;border-radius:14px;overflow:hidden'>" +
        "<tr><td style='background:#1f5fbf;padding:18px 22px'>" +
        "<span style='color:#ffffff;font-size:18px;font-weight:700'>IT Knowledge Base</span>" +
        "</td></tr>" +
        $"<tr><td style='padding:22px'>{innerHtml}</td></tr>" +
        "<tr><td style='padding:14px 22px;border-top:1px solid #eef2f7;color:#94a3b8;font-size:12px'>" +
        "You're receiving this because you're on the IT Knowledge Base notification list. This is an automated message — no reply needed." +
        "</td></tr></table></div>";

    private static string Enc(string s) => WebUtility.HtmlEncode(s ?? "");

    private string? AbsoluteUrl(string relativeUrl)
    {
        var req = _http.HttpContext?.Request;
        return req is null ? null : $"{req.Scheme}://{req.Host}{relativeUrl}";
    }
}
