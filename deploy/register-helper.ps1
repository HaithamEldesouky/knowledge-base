<#
.SYNOPSIS
    Register the update helper: a scheduled task that runs update-helper.ps1 as SYSTEM
    every minute, so Account & settings > Update can update the site.

.DESCRIPTION
    Called by update.ps1 (after every successful update) and install.ps1; safe to run again.
    The helper runs with full rights and acts on requests the app writes to App_Data, so the
    app pool identity is explicitly denied write access to the deploy\ folder: the app can
    ask for an update, but can never change the scripts that carry it out.

.EXAMPLE
    .\register-helper.ps1 -SiteName ITKnowledgeBase -AppPoolName ITKnowledgeBase
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SiteName,
    [Parameter(Mandatory)][string]$AppPoolName
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$helper = Join-Path $scriptDir 'update-helper.ps1'
if (-not (Test-Path $helper)) { throw "update-helper.ps1 not found next to this script ($scriptDir)." }

$taskName = "ITKnowledgeBase Update Helper ($SiteName)"
$action = New-ScheduledTaskAction -Execute 'powershell.exe' `
    -Argument "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$helper`""
# No -RepetitionDuration: the task repeats every minute indefinitely.
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 1)
$principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 30) `
    -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal `
    -Settings $settings -Description 'Runs updates requested from the IT Knowledge Base (Account & settings > Update).' -Force | Out-Null

# The app pool may write App_Data (requests) but never the scripts SYSTEM runs.
& icacls "$scriptDir" /deny "IIS AppPool\${AppPoolName}:(OI)(CI)(W,D,DC)" /Q | Out-Null

Write-Host "Update helper registered (task '$taskName', runs every minute as SYSTEM)." -ForegroundColor Green
