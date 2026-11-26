<#
.SYNOPSIS
    Shared "is the site serving?" probe for update.ps1 and update-helper.ps1 (dot-source it).

.DESCRIPTION
    The probe targets come from the site's real IIS bindings, not from deploy.config.json: a
    site that was later changed to HTTPS-only still has Http.Enabled = true in its config, and
    probing http://localhost:80/ then fails although the site is up (v2.9.1, 2026-11-24).

    Each binding is probed on this machine. With curl.exe (built into Windows Server 2019+)
    the host name is pinned to the local address with --resolve, so an HTTPS host-header
    binding gets the right SNI without DNS and without any proxy. Without curl, Windows
    PowerShell's Invoke-WebRequest is used: HTTP via localhost + Host header, HTTPS via the
    host name. Any answer below 500 counts as up (a 4xx, a redirect to sign-in, and the
    Updating page's 503 does not).
#>

# One probe target per http/https binding of the site, HTTP first; falls back to the config.
function Get-KbProbeTargets($Config) {
    $targets = @()
    try {
        Import-Module WebAdministration -ErrorAction Stop
        foreach ($b in @(Get-WebBinding -Name $Config.SiteName)) {
            if ($b.protocol -ne 'http' -and $b.protocol -ne 'https') { continue }
            if ($b.bindingInformation -notmatch '^(.*):(\d+):(.*)$') { continue }
            $ip = $Matches[1]; $port = $Matches[2]; $hostName = $Matches[3]
            $addr = if ($ip -and $ip -ne '*') { $ip } else { '127.0.0.1' }
            $targets += [pscustomobject]@{ Scheme = $b.protocol; Port = $port; HostName = $hostName; Address = $addr }
        }
    } catch { }
    if (-not $targets) {
        if ($Config.Http.Enabled)  { $targets += [pscustomobject]@{ Scheme = 'http';  Port = $Config.Http.Port;  HostName = $Config.HostName; Address = '127.0.0.1' } }
        if ($Config.Https.Enabled) { $targets += [pscustomobject]@{ Scheme = 'https'; Port = $Config.Https.Port; HostName = $Config.HostName; Address = '127.0.0.1' } }
    }
    return @($targets | Sort-Object { if ($_.Scheme -eq 'http') { 0 } else { 1 } })
}

function Get-KbProbeLabel($t) {
    $name = if ($t.HostName) { $t.HostName } else { 'localhost' }
    return "$($t.Scheme)://${name}:$($t.Port)/"
}

# HTTP status of one probe, or 0 when nothing answered.
function Invoke-KbProbe($t, [string]$Url) {
    $curl = Get-Command curl.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $Url -and $curl) {
        $name = if ($t.HostName) { $t.HostName } else { 'localhost' }
        $curlArgs = @('-s', '-k', '-o', 'NUL', '-w', '%{http_code}', '--max-time', '5', '--noproxy', '*')
        if ($name -ne 'localhost') { $curlArgs += @('--resolve', "${name}:$($t.Port):$($t.Address)") }
        $curlArgs += "$($t.Scheme)://${name}:$($t.Port)/"
        # Windows PowerShell turns a native command's stderr into an error under 'Stop'.
        $eap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        try { $code = & $curl.Source @curlArgs 2>$null } finally { $ErrorActionPreference = $eap }
        return [int]("0" + ($code -replace '\D', ''))
    }
    $headers = @{}
    if (-not $Url) {
        if ($t.Scheme -eq 'http') {
            $Url = "http://$($t.Address):$($t.Port)/"
            if ($t.HostName) { $headers.Host = $t.HostName }
        } else {
            $name = if ($t.HostName) { $t.HostName } else { 'localhost' }
            $Url = "https://${name}:$($t.Port)/"
        }
    }
    # The callback must be compiled: .NET calls it on a thread without a PowerShell runspace,
    # so a scriptblock ({ $true }) throws there and every HTTPS probe fails.
    if (-not ('KbTrustAllCerts' -as [type])) {
        Add-Type 'public static class KbTrustAllCerts { public static System.Net.Security.RemoteCertificateValidationCallback Callback { get { return (s, c, ch, e) => true; } } }'
    }
    [System.Net.ServicePointManager]::ServerCertificateValidationCallback = [KbTrustAllCerts]::Callback
    # Windows PowerShell 5.1 may offer only TLS 1.0/1.1; IIS on Server 2022 wants 1.2+.
    [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor [System.Net.SecurityProtocolType]::Tls12
    try {
        $r = Invoke-WebRequest -Uri $Url -Headers $headers -UseBasicParsing -TimeoutSec 5 -MaximumRedirection 0 -ErrorAction Stop
        return [int]$r.StatusCode
    } catch {
        $resp = $_.Exception.Response
        if ($resp) { try { return [int]$resp.StatusCode } catch { } }
        return 0
    } finally { [System.Net.ServicePointManager]::ServerCertificateValidationCallback = $null }
}

# True once any binding answers below 500 within $Seconds. -Url probes just that URL (tests).
function Test-KbSiteHealth($Config, [int]$Seconds = 120, [string]$Url) {
    $targets = if ($Url) { @([pscustomobject]@{ Scheme = 'url'; Port = 0; HostName = $null; Address = $null }) } else { Get-KbProbeTargets $Config }
    if (-not $targets) { Write-Host 'The site has no http/https binding to probe.'; return $false }
    $labels = if ($Url) { $Url } else { ($targets | ForEach-Object { Get-KbProbeLabel $_ }) -join ', ' }
    Write-Host "Waiting for $labels ..."
    $deadline = (Get-Date).AddSeconds($Seconds)
    $last = @{}
    do {
        foreach ($t in $targets) {
            $code = Invoke-KbProbe $t $Url
            $last[(Get-KbProbeLabel $t)] = $code
            if ($code -ge 100 -and $code -lt 500) { Write-Host "Site answered $code."; return $true }
        }
        Start-Sleep -Seconds 2
    } while ((Get-Date) -lt $deadline)
    Write-Host ("Last answers: " + (($last.GetEnumerator() | ForEach-Object { "$($_.Key) -> $(if ($_.Value) { $_.Value } else { 'no answer' })" }) -join '; '))
    return $false
}
