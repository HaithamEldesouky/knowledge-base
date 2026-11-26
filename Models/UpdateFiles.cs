namespace ITKnowledgeBase.Models;

/// <summary>The JSON files under App_Data/update that the app and the server's update helper
/// (deploy/update-helper.ps1) pass between them. The app writes the request; the helper, running
/// as SYSTEM, writes the status and its heartbeat. Dates are ISO-8601 UTC strings on both sides,
/// because Windows PowerShell 5.1 would otherwise write them as <c>/Date(...)/</c>.</summary>
public record StagedPackage(string File, string Version, string Source, string StagedBy, DateTime StagedAt);

/// <summary>What the helper is asked to do: <c>update</c> (install <see cref="Package"/>) or
/// <c>rollback</c> (put the previous version's files and data back).</summary>
public record UpdateRequest(string Id, string Action, string? Package, string FromVersion, string ToVersion,
    bool Reinstall, bool Force, string Backup, string RequestedBy, DateTime RequestedAt);

/// <summary>The helper's account of the latest request. <see cref="State"/> is <c>running</c>,
/// <c>succeeded</c>, <c>failed</c> (nothing was changed) or <c>rolled-back</c> (the update broke the
/// site and the previous version was put back, or an admin asked for it).</summary>
public record UpdateStatus(string Id, string Action, string State, string FromVersion, string ToVersion,
    string? Message, string RequestedBy, DateTime? StartedAt, DateTime? FinishedAt, PreviousVersion? Previous);

/// <summary>The version an update replaced, kept so it can be put back: the helper's snapshot of
/// its files plus the backup taken just before the update.</summary>
public record PreviousVersion(string Version, string Backup, DateTime At);

/// <summary>Everything the Update card shows.</summary>
public record UpdateState(string InstalledVersion, bool HelperReady, DateTime? HelperSeenAt,
    StagedPackage? Staged, string? StagedKind, UpdateRequest? Pending, UpdateStatus? Last);
