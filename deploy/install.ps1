<#
.SYNOPSIS
    Install the IT Knowledge Base onto IIS: app pool, site, HTTP/HTTPS bindings,
    a self-signed certificate, and folder permissions.

.DESCRIPTION
    Reads deploy.config.json (SiteName, AppPoolName, ports, cert
    subject, environment, etc.). With -Interactive, each value is shown and can be
    changed at the prompt; the resolved config is written back to the file.

    Extract the package zip into the folder the site is served from, then run this
    script from the deploy\ folder inside it. The app files are already in place, so
    nothing is copied: the site's physical path is the folder containing deploy\.
    App_Data (kb.db + uploads) is created if absent and never overwritten. Migrations
    are applied automatically by the app on first start.

    Must run elevated (Administrator). Requires the IIS role and the ASP.NET Core
    Hosting Bundle's IIS module (AspNetCoreModuleV2) on the server.

.PARAMETER ConfigPath
    Path to deploy.config.json. Default: deploy.config.json next to this script.

.PARAMETER Interactive
    Prompt for each configurable value before installing.

.EXAMPLE
    .\install.ps1 -Interactive
    .\install.ps1 -ConfigPath C:\deploy\prod.json
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string]$ConfigPath,
    [switch]$Interactive
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $ConfigPath) { $ConfigPath = Join-Path $scriptDir 'deploy.config.json' }

# The package is extracted into the site folder, so the app root is the folder that
# holds this deploy\ folder. That is the site's physical path; it is never configured.
$appRoot = Split-Path -Parent $scriptDir
if (-not (Test-Path (Join-Path $appRoot 'web.config'))) {
    throw "No published app found at $appRoot (web.config missing). Extract the package zip into the site folder and run deploy\install.ps1 from inside it."
}

Import-Module WebAdministration -ErrorAction Stop

# --- Preflight: IIS ASP.NET Core module -----------------------------------------
$ancm = "$env:SystemRoot\System32\inetsrv\aspnetcorev2.dll"
if (-not (Test-Path $ancm)) {
    Write-Warning "AspNetCoreModuleV2 not found ($ancm). Install the ASP.NET Core Hosting Bundle (IIS module) before the site will start. Continuing with IIS configuration."
}

# --- Load config -----------------------------------------------------------------
if (-not (Test-Path $ConfigPath)) { throw "Config file not found: $ConfigPath" }
$cfg = Get-Content $ConfigPath -Raw | ConvertFrom-Json

function Read-Setting {
    param([string]$Prompt, [string]$Current)
    if (-not $Interactive) { return $Current }
    $entry = Read-Host "$Prompt [$Current]"
    if ([string]::IsNullOrWhiteSpace($entry)) { return $Current } else { return $entry }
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

# --- Resolve settings (prompt when -Interactive) ---------------------------------
$cfg.PhysicalPath      = $appRoot
$cfg.SiteName          = Read-Setting 'Site name'                 $cfg.SiteName
$cfg.AppPoolName       = Read-Setting 'App pool name'             $cfg.AppPoolName
$cfg.Environment       = Read-Setting 'ASPNETCORE_ENVIRONMENT'    $cfg.Environment
$cfg.HostName          = Read-Setting 'Host name (blank = any)'   $cfg.HostName
$cfg.Http.Enabled      = [System.Convert]::ToBoolean((Read-Setting 'Enable HTTP (true/false)'  ([string]$cfg.Http.Enabled)))
$cfg.Http.Port         = [int](Read-Setting 'HTTP port'          ([string]$cfg.Http.Port))
$cfg.Https.Enabled     = [System.Convert]::ToBoolean((Read-Setting 'Enable HTTPS (true/false)' ([string]$cfg.Https.Enabled)))
$cfg.Https.Port        = [int](Read-Setting 'HTTPS port'         ([string]$cfg.Https.Port))
if ([string]::IsNullOrWhiteSpace($cfg.Https.CertSubject)) {
    $cfg.Https.CertSubject = if ($cfg.HostName) { $cfg.HostName } else { 'localhost' }
}
$cfg.Https.CertSubject = Read-Setting 'Certificate subject (CN)' $cfg.Https.CertSubject
$cfg.UpdatePath        = Read-Setting 'Update path (blank = <site root>\dist)' $cfg.UpdatePath
$cfg.SeedPassword      = Read-Setting 'Seed password (blank = app default)'       $cfg.SeedPassword

if (-not $cfg.Http.Enabled -and -not $cfg.Https.Enabled) {
    throw 'Neither HTTP nor HTTPS is enabled; enable at least one binding.'
}

# --- App data --------------------------------------------------------------------
# Nothing is copied: the package was extracted into the site folder.
Write-Host "Installing in place at $appRoot" -ForegroundColor Cyan
$appData = Join-Path $appRoot 'App_Data'
New-Item -ItemType Directory -Path $appData, (Join-Path $appData 'uploads') -Force | Out-Null

# --- Environment variables into web.config ---------------------------------------
$webConfig = Join-Path $appRoot 'web.config'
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
    Set-EnvVar 'ASPNETCORE_ENVIRONMENT' $cfg.Environment
    if ($cfg.SeedPassword) { Set-EnvVar 'ITKB_Auth__SeedPassword' $cfg.SeedPassword }
    $xml.Save($webConfig)
}

# --- Site: decide what to do when it already exists ------------------------------
# A site with this name may already serve something else, so never silently repoint it.
$siteExists = Test-Path "IIS:\Sites\$($cfg.SiteName)"
if ($siteExists) {
    $existingPath = (Get-Item "IIS:\Sites\$($cfg.SiteName)").physicalPath
    Write-Host "Site '$($cfg.SiteName)' already exists in IIS (physical path: $existingPath)." -ForegroundColor Yellow
    $choice = Read-Choice 'What should install.ps1 do with it?' ([ordered]@{
        'R' = "Reuse it: point it at $appRoot and at app pool '$($cfg.AppPoolName)', and rebuild its http/https bindings."
        'N' = 'Install under a different site name, entered next; the existing site is left alone.'
        'D' = 'Delete the existing site and create it again. Its bindings and site-level IIS config are lost; no files are deleted.'
        'A' = 'Abort now without changing anything.'
    }) 'R'
    switch ($choice) {
        'A' {
            Write-Host 'Aborted; IIS was not changed.' -ForegroundColor Yellow
            return
        }
        'N' {
            $newName = ''
            while (-not $newName) {
                $entry = (Read-Host 'New site name').Trim()
                if (-not $entry) { Write-Host 'Site name cannot be empty.' -ForegroundColor Red }
                elseif (Test-Path "IIS:\Sites\$entry") { Write-Host "Site '$entry' also exists; pick another name." -ForegroundColor Red }
                else { $newName = $entry }
            }
            $cfg.SiteName = $newName
            $siteExists = $false
        }
        'D' {
            Remove-Website -Name $cfg.SiteName
            $siteExists = $false
        }
    }
}

# --- App pool (No Managed Code - the app is self-contained) ----------------------
if (Test-Path "IIS:\AppPools\$($cfg.AppPoolName)") {
    $poolUsers = @(Get-Website | Where-Object { $_.applicationPool -eq $cfg.AppPoolName -and $_.Name -ne $cfg.SiteName })
    if ($poolUsers) {
        Write-Host "App pool '$($cfg.AppPoolName)' is already used by: $($poolUsers.Name -join ', ')." -ForegroundColor Yellow
        $poolChoice = Read-Choice 'What should install.ps1 do with the app pool?' ([ordered]@{
            'S' = 'Share it. Those sites recycle whenever this app is updated.'
            'N' = 'Create a separate app pool under a different name, entered next.'
            'A' = 'Abort now without changing anything.'
        }) 'N'
        switch ($poolChoice) {
            'A' {
                Write-Host 'Aborted; IIS was not changed.' -ForegroundColor Yellow
                return
            }
            'N' {
                $newPool = ''
                while (-not $newPool) {
                    $entry = (Read-Host 'New app pool name').Trim()
                    if (-not $entry) { Write-Host 'App pool name cannot be empty.' -ForegroundColor Red }
                    elseif (Test-Path "IIS:\AppPools\$entry") { Write-Host "App pool '$entry' also exists; pick another name." -ForegroundColor Red }
                    else { $newPool = $entry }
                }
                $cfg.AppPoolName = $newPool
                New-WebAppPool -Name $cfg.AppPoolName | Out-Null
            }
        }
    } else {
        Write-Host "App pool '$($cfg.AppPoolName)' exists; reusing." -ForegroundColor Yellow
    }
} else {
    New-WebAppPool -Name $cfg.AppPoolName | Out-Null
}
Set-ItemProperty "IIS:\AppPools\$($cfg.AppPoolName)" managedRuntimeVersion ''
Set-ItemProperty "IIS:\AppPools\$($cfg.AppPoolName)" startMode 'AlwaysRunning'

# --- Folder permissions: app pool identity needs write on App_Data ---------------
$identity = "IIS AppPool\$($cfg.AppPoolName)"
& icacls "$appData" /grant "${identity}:(OI)(CI)M" /T /Q | Out-Null

# --- Site + HTTP binding ---------------------------------------------------------
if ($siteExists) {
    Write-Host "Reusing site $($cfg.SiteName); updating physical path and bindings." -ForegroundColor Yellow
    Set-ItemProperty "IIS:\Sites\$($cfg.SiteName)" physicalPath $cfg.PhysicalPath
    Set-ItemProperty "IIS:\Sites\$($cfg.SiteName)" applicationPool $cfg.AppPoolName
} else {
    # New-Website has no -Protocol parameter; -Ssl is what makes the initial binding
    # https. The rebuild below replaces this binding with the configured set anyway.
    $firstPort = if ($cfg.Http.Enabled) { $cfg.Http.Port } else { $cfg.Https.Port }
    $newSite = @{
        Name            = $cfg.SiteName
        PhysicalPath    = $cfg.PhysicalPath
        ApplicationPool = $cfg.AppPoolName
        Port            = $firstPort
        HostHeader      = $cfg.HostName
    }
    if (-not $cfg.Http.Enabled) { $newSite.Ssl = $true }
    New-Website @newSite | Out-Null
}

# Rebuild the http/https bindings from config so a changed port on re-run doesn't
# leave the old binding alongside the new one. Only http/https are touched; any
# other protocol (net.tcp etc.) is left as-is.
Get-WebBinding -Name $cfg.SiteName -ErrorAction SilentlyContinue |
    Where-Object { $_.protocol -in @('http', 'https') } |
    Remove-WebBinding -ErrorAction SilentlyContinue

if ($cfg.Http.Enabled)  { New-WebBinding -Name $cfg.SiteName -Protocol 'http'  -Port $cfg.Http.Port  -HostHeader $cfg.HostName | Out-Null }
if ($cfg.Https.Enabled) { New-WebBinding -Name $cfg.SiteName -Protocol 'https' -Port $cfg.Https.Port -HostHeader $cfg.HostName | Out-Null }

# --- HTTPS certificate -----------------------------------------------------------
if ($cfg.Https.Enabled) {
    $cert = Get-ChildItem Cert:\LocalMachine\My |
        Where-Object { $_.Subject -eq "CN=$($cfg.Https.CertSubject)" } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) {
        Write-Host "Creating self-signed certificate for CN=$($cfg.Https.CertSubject)" -ForegroundColor Cyan
        $cert = New-SelfSignedCertificate -DnsName $cfg.Https.CertSubject `
            -CertStoreLocation Cert:\LocalMachine\My `
            -FriendlyName $cfg.Https.CertFriendlyName `
            -NotAfter (Get-Date).AddYears(5)
    }
    $cfg.CertThumbprint = $cert.Thumbprint
    $thumb = $cert.Thumbprint

    if ($cfg.HostName) {
        # SNI binding: mark the binding SNI (sslFlags=1) and register the cert per
        # hostname:port with netsh — the reliable path for SNI (the WebAdministration
        # AddSslCertificate helper binds IP:port, not hostname:port). Errors surface.
        Set-WebBinding -Name $cfg.SiteName -BindingInformation "*:$($cfg.Https.Port):$($cfg.HostName)" `
            -PropertyName sslFlags -Value 1
        $hostPort = "$($cfg.HostName):$($cfg.Https.Port)"
        $appId = '{4dc3e181-e14b-4a21-b022-59fc669b0914}'  # IIS's well-known appid
        netsh http delete sslcert hostnameport="$hostPort" *> $null
        $out = netsh http add sslcert hostnameport="$hostPort" certhash=$thumb appid="$appId" certstorename=MY
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "Could not bind the HTTPS certificate to $hostPort. netsh reported: $out"
        } else {
            Write-Host "Bound HTTPS certificate to $hostPort (SNI)." -ForegroundColor Green
        }
    } else {
        # No host name: plain IP:port SSL binding.
        $binding = Get-WebBinding -Name $cfg.SiteName -Protocol 'https' -Port $cfg.Https.Port
        try {
            $binding.AddSslCertificate($thumb, 'My')
            Write-Host "Bound HTTPS certificate (*:$($cfg.Https.Port))." -ForegroundColor Green
        } catch {
            Write-Warning "Could not bind the HTTPS certificate: $($_.Exception.Message)"
        }
    }
}

# --- Persist resolved config -----------------------------------------------------
$cfg | ConvertTo-Json -Depth 6 | Set-Content $ConfigPath -Encoding UTF8

# --- Start -----------------------------------------------------------------------
Start-WebAppPool -Name $cfg.AppPoolName -ErrorAction SilentlyContinue
Start-Website    -Name $cfg.SiteName    -ErrorAction SilentlyContinue

# --- Update helper (Account & settings > Update) ------------------------------------
$register = Join-Path $scriptDir 'register-helper.ps1'
if (Test-Path $register) { & $register -SiteName $cfg.SiteName -AppPoolName $cfg.AppPoolName }

Write-Host "`nInstall complete." -ForegroundColor Green
if ($cfg.Http.Enabled)  { Write-Host "  http://$(if($cfg.HostName){$cfg.HostName}else{'localhost'}):$($cfg.Http.Port)/" }
if ($cfg.Https.Enabled) { Write-Host "  https://$(if($cfg.HostName){$cfg.HostName}else{'localhost'}):$($cfg.Https.Port)/  (self-signed - browsers will warn)" }
Write-Host "  Physical path: $($cfg.PhysicalPath)"
Write-Host "  Update path:   $(if($cfg.UpdatePath){$cfg.UpdatePath}else{Join-Path $cfg.PhysicalPath 'dist'})"
