# Restore a backup zip (Account & settings -> Download backup) on the IIS server itself,
# without the browser: kb.db and App_Data\uploads are replaced by the zip's, exactly like
# Account & settings -> Restore. Before touching anything it copies the current kb.db and uploads
# to <site root>\App_Data-before-restore-<time>; delete that folder once the site checks out.
#
#   powershell -ExecutionPolicy Bypass -File C:\inetpub\KnowledgeBase\deploy\restore-on-server.ps1 -Zip <backup.zip>
#
# Run it elevated. The site is down for as long as the copy takes. Content restored this way is
# added to the search-by-meaning index when the app starts again (DatabaseStartup).
param(
    [Parameter(Mandatory = $true)][string]$Zip
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module WebAdministration

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$site = Split-Path -Parent $scriptDir
$Zip = (Resolve-Path $Zip).Path
$cfg = Get-Content (Join-Path $scriptDir 'deploy.config.json') -Raw | ConvertFrom-Json
$pool = (Get-Item "IIS:\Sites\$($cfg.SiteName)").applicationPool
$data = Join-Path $site 'App_Data'
if (-not (Test-Path (Join-Path $data 'kb.db'))) { throw "No kb.db under $data" }

# Unpack first, so a bad zip stops us before the site goes down.
$tmp = Join-Path $env:TEMP ('kb-restore-' + [guid]::NewGuid().ToString('N'))
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($Zip, $tmp)
try {
    if (-not (Test-Path (Join-Path $tmp 'kb.db')) -or -not (Test-Path (Join-Path $tmp 'uploads'))) {
        throw 'The zip has no kb.db or uploads\ at its root; is it a KB backup?'
    }

    Write-Host "Stopping app pool $pool"
    Stop-WebAppPool $pool
    $t = 0; while ((Get-WebAppPoolState $pool).Value -ne 'Stopped' -and $t -lt 60) { Start-Sleep 1; $t++ }
    if ((Get-WebAppPoolState $pool).Value -ne 'Stopped') { throw 'The app pool did not stop; nothing was changed.' }

    try {
        $keep = Join-Path $site ('App_Data-before-restore-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
        New-Item -ItemType Directory $keep | Out-Null
        Copy-Item (Join-Path $data 'kb.db*') $keep
        Copy-Item (Join-Path $data 'uploads') $keep -Recurse
        Write-Host "Current data copied to $keep"

        Remove-Item (Join-Path $data 'kb.db*') -Force
        Copy-Item (Join-Path $tmp 'kb.db') $data
        Remove-Item (Join-Path $data 'uploads\*') -Recurse -Force
        Copy-Item (Join-Path $tmp 'uploads\*') (Join-Path $data 'uploads') -Recurse
        Write-Host 'Restored kb.db and uploads.'
    }
    finally {
        Start-WebAppPool $pool
        Write-Host "App pool $pool started."
    }
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
