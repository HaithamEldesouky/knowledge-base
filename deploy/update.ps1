<#
.SYNOPSIS
    Update an installed IT Knowledge Base to a newer package, or reinstall the same
    version, then restart and let the app apply any EF migrations on startup.

.DESCRIPTION
    Runs from the deploy\ folder of the installed site, so the site root is the folder
    that holds it. Resolves the update path (-UpdatePath param > App_Data\update-path.txt,
    written by the app's Account & settings page > deploy.config.json UpdatePath >
    <site root>\dist) and picks the newest ITKnowledgeBase-*.zip there (or the zip
    given by -PackageZip). Compares the package version against the installed version
    (package.manifest.json, falling back to appsettings.json AppInfo:Version):

      * newer  -> installs it
      * same   -> skips, unless -Reinstall (redeploy the same version)
      * older  -> skips, unless -Force

    On install it puts up an "Updating" page (app_offline.htm, which also releases the
    exe; the app pool is stopped only if that is not enough), replaces app files
    while preserving App_Data (kb.db + uploads), appsettings.Production.json and the
    resolved deploy.config.json, then restarts. Migrations are additive and applied by the app itself on first start;
    the script then polls the site and fails if it does not respond within 120s. Last, it
    registers the update helper (register-helper.ps1) that Account & settings > Update uses.

.PARAMETER ConfigPath
    Path to deploy.config.json. Default: deploy.config.json next to this script.

.PARAMETER UpdatePath
    Override the folder scanned for package zips. Takes precedence over
    App_Data\update-path.txt and deploy.config.json.

.PARAMETER PackageZip
    Install this specific package zip instead of scanning the update path.

.PARAMETER Reinstall
    Redeploy even when the package version equals the installed version.

.PARAMETER Force
    Install even when the package version is older than installed.

.PARAMETER KeepOfflineOnFailure
    Leave the "Updating" page (app_offline.htm) up when the update fails, instead of
    removing it. update-helper.ps1 passes it so it can roll back before anyone sees a
    half-updated site.

.EXAMPLE
    .\update.ps1
    .\update.ps1 -Reinstall
    .\update.ps1 -PackageZip C:\dist\ITKnowledgeBase-1.8.0-win-x64.zip
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string]$ConfigPath,
    [string]$UpdatePath,
    [string]$PackageZip,
    [switch]$Reinstall,
    [switch]$Force,
    [switch]$KeepOfflineOnFailure
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $ConfigPath) { $ConfigPath = Join-Path $scriptDir 'deploy.config.json' }
if (-not (Test-Path $ConfigPath)) { throw "Config file not found: $ConfigPath. Run install.ps1 first." }

Import-Module WebAdministration -ErrorAction Stop
$cfg = Get-Content $ConfigPath -Raw | ConvertFrom-Json

# The site root is the folder holding this deploy\ folder - the same place install.ps1
# configured, so no configured path can drift out of sync with where the scripts live.
$physicalPath = Split-Path -Parent $scriptDir
if (-not (Test-Path (Join-Path $physicalPath 'web.config'))) {
    throw "No installed app found at $physicalPath (web.config missing). Run update.ps1 from the installed site's deploy\ folder."
}

# Ask the operator how to proceed when IIS is not in the state the script expects.
# Choices is an ordered key -> description map; the returned key is upper case.
function Read-Choice {
    param(
        [Parameter(Mandatory)][string]$Prompt,
        [Parameter(Mandatory)][System.Collections.IDictionary]$Choices,
        [Parameter(Mandatory)][string]$Default
    )
    $keys = @($Choices.Keys)
    Write-Host ''
    Write-Host $Prompt -ForegroundColor Yellow
    foreach ($k in $keys) { Write-Host "  [$k] $($Choices[$k])" }
    while ($true) {
        # No console (scheduled task, -NonInteractive): fail with the question rather
        # than loop on an unanswerable prompt.
        try { $entry = Read-Host "Choice [$Default]" }
        catch { throw "Cannot ask which option to take - no console is attached. Re-run this script interactively. Question: $Prompt" }
        $answer = $entry.Trim().ToUpperInvariant()
        if (-not $answer) { $answer = $Default.ToUpperInvariant() }
        if ($keys -contains $answer) { return $answer }
        Write-Host "Enter one of: $($keys -join ', ')" -ForegroundColor Red
    }
}

function Select-Site {
    $sites = @(Get-Website | Sort-Object Name)
    if (-not $sites) { throw 'IIS has no sites to pick from. Run install.ps1 to create one.' }
    Write-Host ''
    for ($i = 0; $i -lt $sites.Count; $i++) {
        Write-Host ("  {0,2}) {1}  ->  {2}" -f ($i + 1), $sites[$i].Name, $sites[$i].physicalPath)
    }
    while ($true) {
        $entry = (Read-Host "Site number (blank to abort)").Trim()
        if (-not $entry) { return $null }
        $n = 0
        if ([int]::TryParse($entry, [ref]$n) -and $n -ge 1 -and $n -le $sites.Count) { return $sites[$n - 1].Name }
        Write-Host "Enter a number between 1 and $($sites.Count)." -ForegroundColor Red
    }
}

# --- Resolve the IIS site ---------------------------------------------------------
# The site can have been renamed or removed by hand since install.ps1 ran, so never
# assume the configured name is still there: ask rather than fail halfway through.
if (-not (Test-Path "IIS:\Sites\$($cfg.SiteName)")) {
    Write-Host "Site '$($cfg.SiteName)' from deploy.config.json was not found in IIS." -ForegroundColor Yellow
    $serving = @(Get-Website | Where-Object {
        $_.physicalPath -and [System.IO.Path]::GetFullPath($_.physicalPath).TrimEnd('\') -ieq [System.IO.Path]::GetFullPath($physicalPath).TrimEnd('\')
    })
    $choices = [ordered]@{}
    $default = 'S'
    if ($serving.Count -eq 1) {
        $choices['U'] = "Use site '$($serving[0].Name)', which already serves $physicalPath."
        $default = 'U'
    }
    $choices['S'] = 'Pick a site from the list of sites on this server.'
    $choices['A'] = 'Abort. Run install.ps1 to create the site.'
    $choice = Read-Choice 'Which site should be updated?' $choices $default
    $chosen = switch ($choice) {
        'U' { $serving[0].Name }
        'S' { Select-Site }
        'A' { $null }
    }
    if (-not $chosen) { Write-Host 'Aborted; nothing was changed.' -ForegroundColor Yellow; return }
    $cfg.SiteName = $chosen
}

# The site may point somewhere other than the folder these scripts live in; updating
# the files here would then leave the running site untouched.
$sitePath = (Get-Item "IIS:\Sites\$($cfg.SiteName)").physicalPath
if ([System.IO.Path]::GetFullPath($sitePath).TrimEnd('\') -ine [System.IO.Path]::GetFullPath($physicalPath).TrimEnd('\')) {
    Write-Host "Site '$($cfg.SiteName)' serves $sitePath, but these scripts are installed under $physicalPath." -ForegroundColor Yellow
    $choice = Read-Choice 'Which folder should be updated?' ([ordered]@{
        'S' = "Update $sitePath, the folder the site actually serves."
        'H' = "Update $physicalPath, where these scripts live, and repoint the site at it."
        'A' = 'Abort. Nothing is changed.'
    }) 'S'
    switch ($choice) {
        'A' { Write-Host 'Aborted; nothing was changed.' -ForegroundColor Yellow; return }
        'S' { $physicalPath = $sitePath }
        'H' { Set-ItemProperty "IIS:\Sites\$($cfg.SiteName)" physicalPath $physicalPath }
    }
}

# The app pool named on the site is the one to stop and start; a config left over from
# an earlier name would stop the wrong pool.
$cfg.AppPoolName = (Get-Item "IIS:\Sites\$($cfg.SiteName)").applicationPool
if (-not (Test-Path "IIS:\AppPools\$($cfg.AppPoolName)")) {
    throw "Site '$($cfg.SiteName)' references app pool '$($cfg.AppPoolName)', which does not exist. Run install.ps1 to recreate it."
}

# Persist the resolved names so the next update does not ask again.
$cfg.PhysicalPath = $physicalPath
$cfg | ConvertTo-Json -Depth 6 | Set-Content $ConfigPath -Encoding UTF8

# --- Resolve update path ---------------------------------------------------------
# -UpdatePath param > App_Data\update-path.txt (set from Account & settings) > deploy.config.json UpdatePath > <site root>\dist
if (-not $UpdatePath) {
    $updatePathFile = Join-Path $physicalPath 'App_Data\update-path.txt'
    if (Test-Path $updatePathFile) {
        $fromFile = (Get-Content $updatePathFile -Raw).Trim()
        if ($fromFile) { $UpdatePath = $fromFile }
    }
}
if (-not $UpdatePath) {
    $UpdatePath = if ($cfg.UpdatePath) { $cfg.UpdatePath } else { Join-Path $physicalPath 'dist' }
}
if (-not [System.IO.Path]::IsPathRooted($UpdatePath)) { $UpdatePath = Join-Path $physicalPath $UpdatePath }

# --- Pick the package ------------------------------------------------------------
if ($PackageZip) {
    if (-not (Test-Path $PackageZip)) { throw "Package not found: $PackageZip" }
    $package = Get-Item $PackageZip
} else {
    if (-not (Test-Path $UpdatePath)) { throw "Update path does not exist: $UpdatePath" }
    $package = Get-ChildItem -Path $UpdatePath -Filter 'ITKnowledgeBase-*.zip' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $package) { throw "No ITKnowledgeBase-*.zip found in $UpdatePath." }
}
Write-Host "Package: $($package.FullName)" -ForegroundColor Cyan

# --- Extract to a temp folder ----------------------------------------------------
function Get-ManifestVersion([string]$manifestPath, [string]$appSettingsPath) {
    if (Test-Path $manifestPath) {
        return (Get-Content $manifestPath -Raw | ConvertFrom-Json).version
    }
    if (Test-Path $appSettingsPath) {
        return (Get-Content $appSettingsPath -Raw | ConvertFrom-Json).AppInfo.Version
    }
    return $null
}

$staging = Join-Path ([System.IO.Path]::GetTempPath()) ("itkb-upd-" + [guid]::NewGuid().ToString('N'))
$appOffline = $null
try {
    Expand-Archive -Path $package.FullName -DestinationPath $staging -Force
    # The package holds the app at its root, with the deploy scripts under deploy\.
    $newAppSrc = $staging
    if (-not (Test-Path (Join-Path $newAppSrc 'web.config'))) {
        throw 'Package does not contain a published app at its root (web.config missing).'
    }

    $newVersion = Get-ManifestVersion (Join-Path $newAppSrc 'package.manifest.json') (Join-Path $newAppSrc 'appsettings.json')
    $installedVersion = Get-ManifestVersion (Join-Path $physicalPath 'package.manifest.json') (Join-Path $physicalPath 'appsettings.json')
    if (-not $newVersion) { throw 'Could not determine the package version.' }
    Write-Host "Installed: $installedVersion   Package: $newVersion" -ForegroundColor Cyan

    # --- Decide whether to proceed -----------------------------------------------
    # Parse the numeric core of a version, dropping any pre-release/build suffix
    # (e.g. "1.8.0-rc1" -> 1.8.0). [version] only accepts dotted numbers, so a raw
    # cast would throw on a suffixed tag. Returns $null when it can't be parsed.
    function ConvertTo-VersionCore([string]$v) {
        if ([string]::IsNullOrWhiteSpace($v)) { return $null }
        $core = ($v -split '[-+]', 2)[0]
        try { return [version]$core } catch { return $null }
    }
    $proceed = $true
    if ($installedVersion) {
        if ($newVersion -eq $installedVersion -and -not $Reinstall) {
            Write-Host 'Already at this version. Use -Reinstall to redeploy.' -ForegroundColor Yellow
            $proceed = $false
        } else {
            $newCore = ConvertTo-VersionCore $newVersion
            $instCore = ConvertTo-VersionCore $installedVersion
            if ($newCore -and $instCore -and $newCore -lt $instCore -and -not $Force) {
                Write-Host "Package ($newVersion) is older than installed ($installedVersion). Use -Force to downgrade." -ForegroundColor Yellow
                $proceed = $false
            }
        }
    }
    if (-not $proceed) { return }

    # --- Take the app offline (release the locked files) --------------------------
    # app_offline.htm makes the ASP.NET Core module stop the app and answer every request
    # with that page, so people see "Updating" instead of an error. If the files are still
    # locked after 30s, stop the app pool as before (IIS then answers 503 meanwhile).
    $appOffline = Join-Path $physicalPath 'app_offline.htm'
    Write-Host 'Taking the site offline (Updating page)...' -ForegroundColor Cyan
    Set-Content -Path $appOffline -Encoding UTF8 -Value @'
<!doctype html><html lang="en"><head><meta charset="utf-8"><meta http-equiv="refresh" content="15">
<meta name="viewport" content="width=device-width, initial-scale=1"><title>Updating - IT Knowledge Base</title>
<style>body{font-family:Segoe UI,system-ui,sans-serif;background:#f4f6fa;color:#1e293b;display:flex;align-items:center;justify-content:center;min-height:100vh;margin:0}
div{background:#fff;border-radius:12px;padding:32px 40px;box-shadow:0 4px 20px rgba(0,0,0,.08);text-align:center;max-width:420px}
h1{font-size:1.3rem;color:#1F5FBF;margin:0 0 8px}p{margin:0;color:#64748b}</style></head>
<body><div><h1>Updating the IT Knowledge Base</h1><p>We'll be back in a minute. This page refreshes by itself.</p></div></body></html>
'@
    $pinned = @('ITKnowledgeBase.dll', 'ITKnowledgeBase.exe') | ForEach-Object { Join-Path $physicalPath $_ } | Where-Object { Test-Path $_ }
    function Test-Released {
        foreach ($f in $pinned) {
            try { $h = [System.IO.File]::Open($f, 'Open', 'ReadWrite', 'None'); $h.Close() } catch { return $false }
        }
        return $true
    }
    $deadline = (Get-Date).AddSeconds(30)
    while (-not (Test-Released) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
    if (-not (Test-Released)) {
        Write-Host 'Files still locked; stopping the app pool...' -ForegroundColor Yellow
        if ((Get-WebAppPoolState -Name $cfg.AppPoolName).Value -ne 'Stopped') { Stop-WebAppPool -Name $cfg.AppPoolName }
        $deadline = (Get-Date).AddSeconds(30)
        while ((Get-WebAppPoolState -Name $cfg.AppPoolName).Value -ne 'Stopped' -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 500
        }
        Start-Sleep -Seconds 2
    }

    # --- Replace app files, preserving App_Data + Production overrides ------------
    # Keep runtime state and site-specific config: App_Data (kb.db + uploads),
    # the environment override file, and any app/IIS logs written under the site root.
    # 'deploy' is preserved whole so the resolved deploy.config.json survives; the two
    # scripts in it are refreshed from the package separately.
    $preserve = @('App_Data', 'appsettings.Production.json', 'logs', 'deploy', 'app_offline.htm')
    Write-Host 'Replacing application files...' -ForegroundColor Cyan
    Get-ChildItem -Path $newAppSrc -Force | Where-Object { $preserve -notcontains $_.Name } |
        Copy-Item -Destination $physicalPath -Recurse -Force
    # Every script the package ships (install, update and the update helper's two) - so a
    # script added in a newer release reaches the server with the update that brings it.
    Get-ChildItem -Path (Join-Path $staging 'deploy') -Filter '*.ps1' -ErrorAction SilentlyContinue |
        Copy-Item -Destination $scriptDir -Force

    # Re-apply environment variables that install.ps1 wrote (fresh web.config from the package).
    $webConfig = Join-Path $physicalPath 'web.config'
    [xml]$xml = Get-Content $webConfig
    $aspNetCore = $xml.SelectSingleNode('//aspNetCore')
    if ($aspNetCore) {
        $envNode = $aspNetCore.SelectSingleNode('environmentVariables')
        if (-not $envNode) { $envNode = $aspNetCore.AppendChild($xml.CreateElement('environmentVariables')) }
        function Set-EnvVar([string]$name, [string]$value) {
            $node = $envNode.SelectSingleNode("environmentVariable[@name='$name']")
            if (-not $node) {
                $node = $envNode.AppendChild($xml.CreateElement('environmentVariable'))
                $node.SetAttribute('name', $name)
            }
            $node.SetAttribute('value', $value)
        }
        if ($cfg.Environment)  { Set-EnvVar 'ASPNETCORE_ENVIRONMENT' $cfg.Environment }
        if ($cfg.SeedPassword) { Set-EnvVar 'ITKB_Auth__SeedPassword' $cfg.SeedPassword }
        $xml.Save($webConfig)
    }

    # --- Start; the app applies EF migrations on startup -------------------------
    Write-Host 'Bringing the site back (migrations apply on startup)...' -ForegroundColor Cyan
    Remove-Item $appOffline -Force -ErrorAction SilentlyContinue
    if ((Get-WebAppPoolState -Name $cfg.AppPoolName).Value -ne 'Started') { Start-WebAppPool -Name $cfg.AppPoolName }
    if ((Get-Website -Name $cfg.SiteName).State -ne 'Started') { Start-Website -Name $cfg.SiteName }

    # --- Health check ------------------------------------------------------------
    # Probe the site's real IIS bindings (deploy\site-health.ps1), not the config's ports.
    . (Join-Path $scriptDir 'site-health.ps1')
    $ok = Test-KbSiteHealth $cfg 120
    if (-not $ok) {
        throw "Site did not respond within 120s after the update. Check the app pool and the app's startup logs (migrations run on boot)."
    }
    Write-Host "Update to $newVersion complete; site is responding." -ForegroundColor Green

    # --- The update helper (Account & settings > Update) ---------------------------
    $register = Join-Path $scriptDir 'register-helper.ps1'
    if (Test-Path $register) { & $register -SiteName $cfg.SiteName -AppPoolName $cfg.AppPoolName }
}
finally {
    Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
    # A failed update must not leave the Updating page up for good - unless the helper
    # asked to keep it while it rolls back.
    if ($appOffline -and (Test-Path $appOffline) -and -not $KeepOfflineOnFailure) {
        Remove-Item $appOffline -Force -ErrorAction SilentlyContinue
    }
}
