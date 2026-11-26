<#
.SYNOPSIS
    Carry out an update or rollback requested from Account & settings > Update.

.DESCRIPTION
    Runs every minute as SYSTEM (scheduled task made by register-helper.ps1). Each run
    stamps App_Data\update\helper.json so the app knows the helper is alive, then looks
    for App_Data\update\request.json, written by the app:

      update    Snapshot the current app files, run update.ps1 with the staged package,
                and check the new version answers. If update.ps1 fails after touching the
                site, or the site does not come back, put the snapshot and the pre-update
                backup (taken by the app) back: state "rolled-back".
      rollback  Put back the files and data of the version the last update replaced.

    The outcome goes to App_Data\update\status.json (the app reports it to admins) and the
    run's transcript to App_Data\update\last-run.log. The snapshot of the version an update
    replaced is kept in deploy\rollback\app until the next update or a rollback.

.PARAMETER UpdateScript
    The script that installs a package. Default: update.ps1 next to this one. For tests.

.PARAMETER HealthUrl
    URL that proves the site is up. Default: worked out from deploy.config.json the same
    way update.ps1 does. For tests.

.PARAMETER NoIis
    Skip starting the IIS app pool/site after a rollback. For tests on a machine without IIS.
#>
[CmdletBinding()]
param(
    [string]$UpdateScript,
    [string]$HealthUrl,
    [switch]$NoIis
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$siteRoot  = Split-Path -Parent $scriptDir
$updDir    = Join-Path $siteRoot 'App_Data\update'
$snapshot  = Join-Path $scriptDir 'rollback\app'
$incoming  = Join-Path $scriptDir 'rollback\incoming'
$appOffline = Join-Path $siteRoot 'app_offline.htm'
if (-not $UpdateScript) { $UpdateScript = Join-Path $scriptDir 'update.ps1' }
$cfgPath = Join-Path $scriptDir 'deploy.config.json'
$cfg = if (Test-Path $cfgPath) { Get-Content $cfgPath -Raw | ConvertFrom-Json } else { $null }

function Get-Now { (Get-Date).ToUniversalTime().ToString('o') }
function Save-Json([string]$path, $value) { $value | ConvertTo-Json -Depth 6 | Set-Content -Path $path -Encoding UTF8 }

# --- Heartbeat; nothing more to do without a request ------------------------------
New-Item -ItemType Directory -Path $updDir -Force | Out-Null
Save-Json (Join-Path $updDir 'helper.json') ([ordered]@{ lastRun = (Get-Now) })

$statusFile  = Join-Path $updDir 'status.json'
$requestFile = Join-Path $updDir 'request.json'
$processing  = Join-Path $updDir 'request.processing.json'
$oldStatus = if (Test-Path $statusFile) { Get-Content $statusFile -Raw | ConvertFrom-Json } else { $null }

# A run that died halfway (server restart, task killed) leaves its request behind: close it.
if (Test-Path $processing) {
    if ($oldStatus -and ($oldStatus.PSObject.Properties.Name -contains 'state') -and $oldStatus.state -eq 'running') {
        # Add-Member -Force sets a field whether or not the file had it.
        $oldStatus | Add-Member -Force NoteProperty state 'failed'
        $oldStatus | Add-Member -Force NoteProperty finishedAt (Get-Now)
        $oldStatus | Add-Member -Force NoteProperty message 'The update helper was interrupted. Check the site, and the log of that run.'
        Save-Json $statusFile $oldStatus
    }
    Remove-Item $processing -Force
}
if (-not (Test-Path $requestFile)) { return }

Move-Item $requestFile $processing -Force
$req = Get-Content $processing -Raw | ConvertFrom-Json
$previous = if ($oldStatus -and ($oldStatus.PSObject.Properties.Name -contains 'previous')) { $oldStatus.previous } else { $null }
$status = [ordered]@{
    id = $req.id; action = $req.action; state = 'running'
    fromVersion = $req.fromVersion; toVersion = $req.toVersion; message = $null
    requestedBy = $req.requestedBy; startedAt = (Get-Now); finishedAt = $null; previous = $previous
}
Save-Json $statusFile $status

# --- Helpers -----------------------------------------------------------------------
# A path the app wrote must stay inside App_Data\update and have the expected shape.
function Resolve-Request([string]$relative, [string]$pattern) {
    if ($relative -notmatch $pattern) { throw "Refusing an unexpected path in the request: $relative" }
    return Join-Path $updDir ($relative -replace '/', '\')
}

function Get-InstalledVersion {
    $m = Join-Path $siteRoot 'package.manifest.json'
    if (Test-Path $m) { return (Get-Content $m -Raw | ConvertFrom-Json).version }
    $a = Join-Path $siteRoot 'appsettings.json'
    if (Test-Path $a) { return (Get-Content $a -Raw | ConvertFrom-Json).AppInfo.Version }
    return $null
}

# Same probe as update.ps1: the site's real IIS bindings, any answer below 500 means up.
. (Join-Path $scriptDir 'site-health.ps1')
function Test-SiteHealth([int]$seconds = 120) { Test-KbSiteHealth $cfg $seconds $HealthUrl }

# Mirror the app files (never App_Data, logs, deploy or the site's own settings).
function Copy-AppFiles([string]$from, [string]$to) {
    New-Item -ItemType Directory -Path $to -Force | Out-Null
    & robocopy $from $to /MIR /XD App_Data logs deploy /XF appsettings.Production.json app_offline.htm /R:2 /W:2 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying app files from $from to $to failed (robocopy exit $LASTEXITCODE)." }
}

# Put a backup zip's database and uploads back, the same way BackupService.RestoreAsync does,
# while the app is offline (so kb.db is closed).
function Restore-Data([string]$backupZip) {
    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('itkb-restore-' + [guid]::NewGuid().ToString('N'))
    try {
        Expand-Archive -Path $backupZip -DestinationPath $tmp -Force
        $db = Join-Path $tmp 'kb.db'
        if (-not (Test-Path $db)) { throw "The backup $backupZip has no kb.db." }
        $dataDir = Join-Path $siteRoot 'App_Data'
        foreach ($f in 'kb.db-wal', 'kb.db-shm') { Remove-Item (Join-Path $dataDir $f) -Force -ErrorAction SilentlyContinue }
        Copy-Item $db (Join-Path $dataDir 'kb.db') -Force
        $up = Join-Path $dataDir 'uploads'
        New-Item -ItemType Directory -Path $up -Force | Out-Null
        $keep = @{}
        $srcUp = Join-Path $tmp 'uploads'
        if (Test-Path $srcUp) {
            Get-ChildItem $srcUp -File | ForEach-Object { $keep[$_.Name] = $true; Copy-Item $_.FullName (Join-Path $up $_.Name) -Force }
        }
        Get-ChildItem $up -File | Where-Object { -not $keep.ContainsKey($_.Name) -and $_.Name -ne '.gitkeep' } | Remove-Item -Force
    } finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

function Wait-AppReleased {
    $pinned = @('ITKnowledgeBase.dll', 'ITKnowledgeBase.exe') | ForEach-Object { Join-Path $siteRoot $_ } | Where-Object { Test-Path $_ }
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        $free = $true
        foreach ($f in $pinned) { try { $h = [System.IO.File]::Open($f, 'Open', 'ReadWrite', 'None'); $h.Close() } catch { $free = $false } }
        if ($free) { return }
        Start-Sleep -Milliseconds 500
    }
    if (-not $NoIis -and $cfg) {
        Import-Module WebAdministration
        $pool = (Get-Item "IIS:\Sites\$($cfg.SiteName)").applicationPool
        if ((Get-WebAppPoolState -Name $pool).Value -ne 'Stopped') { Stop-WebAppPool -Name $pool }
        Start-Sleep -Seconds 3
    }
}

# Files from a snapshot + data from a backup, behind the Updating page; then check it answers.
function Restore-Version([string]$files, [string]$backupZip) {
    if (-not (Test-Path $appOffline)) {
        Set-Content -Path $appOffline -Encoding UTF8 -Value '<!doctype html><html><head><meta charset="utf-8"><meta http-equiv="refresh" content="15"><title>Updating</title></head><body style="font-family:Segoe UI,sans-serif;text-align:center;padding-top:20vh"><h1>Updating the IT Knowledge Base</h1><p>Back in a minute.</p></body></html>'
    }
    Wait-AppReleased
    Copy-AppFiles $files $siteRoot
    Restore-Data $backupZip
    Remove-Item $appOffline -Force -ErrorAction SilentlyContinue
    if (-not $NoIis -and $cfg) {
        Import-Module WebAdministration
        $pool = (Get-Item "IIS:\Sites\$($cfg.SiteName)").applicationPool
        if ((Get-WebAppPoolState -Name $pool).Value -ne 'Started') { Start-WebAppPool -Name $pool }
        if ((Get-Website -Name $cfg.SiteName).State -ne 'Started') { Start-Website -Name $cfg.SiteName }
    }
    if (-not (Test-SiteHealth)) { throw 'The site did not respond after putting the previous version back. Check it on the server.' }
}

# --- Run the request -----------------------------------------------------------------
Start-Transcript -Path (Join-Path $updDir 'last-run.log') -Force | Out-Null
try {
    Write-Host "Request $($req.id): $($req.action) $($req.fromVersion) -> $($req.toVersion), by $($req.requestedBy)"
    if ($req.action -eq 'update') {
        $package = Resolve-Request $req.package '^packages/ITKnowledgeBase-[\w.\-]+-win-x64\.zip$'
        $backup  = Resolve-Request $req.backup '^backups/[\w.\-]+\.zip$'
        if (-not (Test-Path $package)) { throw "The package $($req.package) is missing." }
        if (-not (Test-Path $backup))  { throw "The pre-update backup $($req.backup) is missing." }

        # Snapshot into 'incoming' first: the snapshot of the version before (deploy\rollback\app)
        # stays valid until this update has succeeded.
        Write-Host 'Snapshotting the current app files...'
        Copy-AppFiles $siteRoot $incoming

        $updateArgs = @{ PackageZip = $package; KeepOfflineOnFailure = $true }
        if ($req.reinstall) { $updateArgs.Reinstall = $true }
        if ($req.force)     { $updateArgs.Force = $true }
        try {
            & $UpdateScript @updateArgs
            $now = Get-InstalledVersion
            if ($now -ne $req.toVersion) { throw "update.ps1 finished, but the installed version is $now, not $($req.toVersion)." }
            if (Test-Path $snapshot) { Remove-Item $snapshot -Recurse -Force }
            Move-Item $incoming $snapshot
            $status.state = 'succeeded'
            $status.previous = [ordered]@{ version = $req.fromVersion; backup = $req.backup; at = $req.requestedAt }
            Write-Host "Updated to $($req.toVersion)."
        } catch {
            $err = $_.Exception.Message
            Write-Host "Update failed: $err"
            # Roll back only if the site was touched; a refusal before that changed nothing.
            $touched = (Test-Path $appOffline) -or ((Get-InstalledVersion) -ne $req.fromVersion) -or -not (Test-SiteHealth 20)
            if ($touched) {
                Write-Host 'Putting the previous version back...'
                Restore-Version $incoming $backup
                $status.state = 'rolled-back'
                $status.message = "$err The previous version and its data were put back."
            } else {
                $status.state = 'failed'
                $status.message = $err
            }
            Remove-Item $incoming -Recurse -Force -ErrorAction SilentlyContinue
        } finally {
            # Installed or not, the package is spent: an admin stages a new one to try again.
            Remove-Item $package -Force -ErrorAction SilentlyContinue
        }
    }
    elseif ($req.action -eq 'rollback') {
        if (-not $previous) { throw 'There is no previous version to roll back to.' }
        if (-not (Test-Path $snapshot)) { throw 'The previous version''s files are missing (deploy\rollback\app).' }
        $backup = Resolve-Request $previous.backup '^backups/[\w.\-]+\.zip$'
        if (-not (Test-Path $backup)) { throw "The pre-update backup $($previous.backup) is missing." }
        Restore-Version $snapshot $backup
        Remove-Item $snapshot -Recurse -Force -ErrorAction SilentlyContinue
        $status.state = 'rolled-back'
        $status.previous = $null
        $status.message = "Data restored from the backup taken $($previous.at). Today's data was backed up first to $($req.backup)."
        Write-Host "Rolled back to $($req.toVersion)."
    }
    else { throw "Unknown request action '$($req.action)'." }
}
catch {
    Write-Host "Failed: $($_.Exception.Message)"
    $status.state = 'failed'
    $status.message = $_.Exception.Message
}
finally {
    $status.finishedAt = (Get-Now)
    Save-Json $statusFile $status
    Remove-Item $processing -Force -ErrorAction SilentlyContinue
    Stop-Transcript | Out-Null
}
