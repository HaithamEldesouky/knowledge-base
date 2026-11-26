namespace ITKnowledgeBase.Models;

/// <summary>Single-row runtime configuration (email notifications + SMTP, API access, deploy update path). Id is always 1.</summary>
public class AppSetting
{
    public int Id { get; set; } = 1;

    // Notifications
    public bool NotificationsEnabled { get; set; } = true;
    public bool NotifyOnCreate { get; set; } = true;
    public bool NotifyOnEdit { get; set; } = false;
    /// <summary>Comma-separated recipient addresses. Configure real recipients in the app (Account &amp; settings).</summary>
    public string Recipients { get; set; } = "";

    // SMTP — set the real relay hosts/addresses at runtime on the Account & settings page (stored in the DB).
    public string SmtpHostInternal { get; set; } = "smtp.internal.example.com";
    public string SmtpHostExternal { get; set; } = "smtp.external.example.com";
    public int SmtpPort { get; set; } = 25;
    public string FromAddress { get; set; } = "no-reply@example.com";
    /// <summary>Use the external relay (for recipients outside the corporate domain). Otherwise the internal relay is used.</summary>
    public bool UseExternalServer { get; set; } = false;

    // Read-only API access
    /// <summary>When true, the read-only JSON API under /api/v1 accepts requests carrying a valid key.</summary>
    public bool ApiEnabled { get; set; } = false;
    /// <summary>Secret key required in the X-Api-Key header for /api/v1 requests. Null until generated.</summary>
    public string? ApiKey { get; set; }
    /// <summary>When true, the API also allows writes (create/update/delete). Off = read-only.</summary>
    public bool ApiWriteEnabled { get; set; } = false;

    /// <summary>Folder (relative to the site root, or absolute) that <c>deploy/update.ps1</c> scans
    /// for new package zips. Mirrored to App_Data/update-path.txt on save so the script can read it.</summary>
    public string UpdatePath { get; set; } = "dist";

    /// <summary>Months an item may go unedited and unreviewed before the Audit page lists it as stale.</summary>
    public int ReviewPeriodMonths { get; set; } = 3;
}
