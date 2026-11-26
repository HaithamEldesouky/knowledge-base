<#
.SYNOPSIS
    Start the app locally for development at http://localhost:5162.

.DESCRIPTION
    Stops any running instance (it locks the exe), optionally pulls the latest master,
    then runs the "http" launch profile (ASPNETCORE_ENVIRONMENT=Development).
    First run creates App_Data\kb.db and seeds it; sign in as admin with Auth:SeedPassword.
    Press Ctrl+C to stop.

.PARAMETER Pull
    Run "git pull --ff-only" before starting.
#>
[CmdletBinding()]
param([switch]$Pull)

$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

Get-Process ITKnowledgeBase -ErrorAction SilentlyContinue | Stop-Process -Force

if ($Pull) { git pull --ff-only }

dotnet run --launch-profile http
