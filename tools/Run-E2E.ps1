#Requires -Version 7
<#
.SYNOPSIS
    End-to-end test of RDPManager against a real Remote Desktop host (docs/development/TESTING.md).
.DESCRIPTION
    Runs the built app off-screen with a temporary library, drives it through the scenario in E2EScenario.cs and prints
    the result of every step. The password comes from $env:E2E_PASSWORD or is asked for; it is never written to a file.
    The app gets it through its own environment and types it into its own sign-in prompt. The full-screen steps cover every
    monitor for a few seconds (skip them with -NoFullScreen). Exit code 0 = every step passed.
.EXAMPLE
    ./tools/Run-E2E.ps1 -TargetHost TESTPC -User tester
#>
param(
    [Parameter(Mandatory)] [string] $TargetHost,
    [Parameter(Mandatory)] [string] $User,
    [int] $TargetPort = 3389,
    [string] $TargetIp = $TargetHost,
    [string] $Exe = (Join-Path $PSScriptRoot '../src/RDPManager.Desktop/bin/Release/net10.0-windows10.0.22000.0/RDPManager.exe'),
    [string] $OutDir = (Join-Path $PSScriptRoot "../artifacts/e2e/$(Get-Date -Format 'yyyyMMdd-HHmmss')"),
    [switch] $NoFullScreen,
    # full    = the normal scenario
    # network = the same host through the fault proxy (slow, frozen and cut lines)
    # server  = faults and other security settings on the host itself. Needs Enable-TestDevice.ps1 on the host and an
    #           administrator account; changes Remote Desktop settings there and puts them back at the end.
    # stress  = loses and restores one session 60 times through the proxy
    # exit    = closes the app while a session is open; the process has to end by itself
    [ValidateSet('full', 'network', 'server', 'stress', 'exit')] [string] $Scenario = 'full',
    # server scenario: also restart the whole computer
    [switch] $Reboot
)
$ErrorActionPreference = 'Stop'
if (-not $env:E2E_PASSWORD) { $env:E2E_PASSWORD = [Net.NetworkCredential]::new('', (Read-Host "Password of $User on $TargetHost" -AsSecureString)).Password }
if (-not $env:E2E_PASSWORD) { throw 'A password is needed.' }
$proxyPort = 33990
$proxy = $null
if ($Scenario -in 'network', 'stress') {
    $simulator = Join-Path $PSScriptRoot '../tests/RDPManager.Simulator/bin/Release/net10.0-windows10.0.22000.0/RDPManager.Simulator.exe'
    New-Item -ItemType Directory -Force $OutDir | Out-Null
    $proxy = Start-Process $simulator -ArgumentList 'proxy', "${TargetHost}:$TargetPort", $proxyPort, '127.0.0.2' -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $OutDir 'proxy.txt')
    $TargetHost = '127.0.0.2' # not 127.0.0.1: the engine refuses to connect to its own computer
    $TargetPort = $proxyPort
}

# --- control of the host (server scenario)
$rdpKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
$blockRule = 'RDPManager test: silent network'
$original = $null
function Invoke-OnHost([scriptblock] $Script, [object[]] $Arguments = @()) {
    $credential = [pscredential]::new($User, (ConvertTo-SecureString $env:E2E_PASSWORD -AsPlainText -Force))
    # The certificate is the host's own (Enable-TestDevice.ps1), so it can't be checked; the password is never sent (NTLM).
    $options = New-PSSessionOption -SkipCACheck -SkipCNCheck -OpenTimeout 15000
    Invoke-Command -ComputerName $TargetIp -UseSSL -SessionOption $options -Credential $credential -ScriptBlock $Script -ArgumentList $Arguments -ErrorAction Stop
}
function Set-HostRdp($Nla, $Layer, $Deny) {
    Invoke-OnHost -Arguments $rdpKey, $Nla, $Layer, $Deny -Script {
        param($key, $nla, $layer, $deny)
        if ($null -ne $nla) { Set-ItemProperty "$key\WinStations\RDP-Tcp" UserAuthentication $nla }
        if ($null -ne $layer) { Set-ItemProperty "$key\WinStations\RDP-Tcp" SecurityLayer $layer }
        if ($null -ne $deny) { Set-ItemProperty $key fDenyTSConnections $deny }
    }
}
function Invoke-HostCommand([string] $Command) {
    switch ($Command) {
        'nla off' { Set-HostRdp 0 $null $null }
        'layer negotiate' { Set-HostRdp 0 1 $null }
        'layer legacy' { Set-HostRdp 0 0 $null }
        'deny' { Set-HostRdp $null $null 1 }
        'restore' { Set-HostRdp $original.Nla $original.Layer $original.Deny }
        'restart service' { Invoke-OnHost { Restart-Service TermService -Force -WarningAction SilentlyContinue } }
        'block' {
            Invoke-OnHost -Arguments $blockRule {
                param($name)
                [void](New-NetFirewallRule -DisplayName $name -Direction Inbound -Protocol TCP -LocalPort 3389 -Action Block)
                Set-NetFirewallProfile -All -Enabled True # may be off on a test device; put back by "unblock"
            }
            $test = [Net.Sockets.TcpClient]::new()
            try { $open = $test.ConnectAsync($TargetIp, 3389).Wait(3000) } catch { $open = $false } finally { $test.Dispose() }
            if ($open) { throw 'the network is not silent: port 3389 still answers' }
        }
        'unblock' {
            Invoke-OnHost -Arguments $blockRule, $original.FirewallOff {
                param($name, $off)
                Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue | Remove-NetFirewallRule
                if ($off) { Set-NetFirewallProfile -Name $off.Split(',') -Enabled False }
            }
        }
        'sign out' {
            Invoke-OnHost {
                $id = (Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -ne 0 | Select-Object -First 1).SessionId
                if ($null -eq $id) { throw 'nobody is signed in' }
                logoff.exe $id
            }
        }
        'reboot' { if (-not $Reboot) { return 'skipped' }; Invoke-OnHost { shutdown.exe /r /t 0 /f } }
        default { throw "unknown command: $Command" }
    }
    'ok'
}
if ($Scenario -eq 'server') {
    $original = Invoke-OnHost -Arguments $rdpKey {
        param($key)
        $tcp = Get-ItemProperty "$key\WinStations\RDP-Tcp"
        [pscustomobject]@{ Nla = $tcp.UserAuthentication; Layer = $tcp.SecurityLayer; Deny = (Get-ItemProperty $key).fDenyTSConnections
            FirewallOff = @(Get-NetFirewallProfile | Where-Object { "$($_.Enabled)" -ne 'True' }).Name -join ',' }
    }
    New-Item -ItemType Directory -Force $OutDir | Out-Null
    $original | Select-Object Nla, Layer, Deny, FirewallOff | ConvertTo-Json | Set-Content (Join-Path $OutDir 'host-settings-before.json')
    "host settings before: NLA $($original.Nla), security layer $($original.Layer), deny $($original.Deny)"
}

$folder = [guid]::NewGuid()
function Conn($name, $hostName, $port, $icon, $color) {
    [ordered]@{ id = [guid]::NewGuid().ToString(); name = $name; host = $hostName; port = $port; folderId = $folder.ToString(); userName = $User; domain = $null
        tags = @('e2e'); isFavorite = $false; icon = $icon; iconColor = $color; overrides = @{} }
}
$library = [ordered]@{
    schemaVersion = 2
    folders = @([ordered]@{ id = $folder.ToString(); name = 'E2E'; parentId = $null; color = $null; overrides = @{} })
    connections = @(
        (Conn 'E2E target' $TargetHost $TargetPort 'Desktop' '#0078D4'),
        (Conn 'E2E target (IP)' $TargetIp 3389 'Desktop' '#0078D4'),
        (Conn 'E2E wrong password' $TargetHost 3389 'Lock' '#E81123'),
        (Conn 'E2E refused port' '127.0.0.1' 1 'Flash' '#FF8C00'),
        (Conn 'E2E unknown host' 'no-such-host.invalid' 3389 'Flash' '#FF8C00')
    )
}
$data = Join-Path $env:TEMP ("rdpm-e2e-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $data, $OutDir | Out-Null
$library | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $data 'library.json') -Encoding utf8NoBOM
[ordered]@{ schemaVersion = 1; theme = 'Dark' } | ConvertTo-Json | Set-Content (Join-Path $data 'settings.json') -Encoding utf8NoBOM

$logDir = Join-Path $env:LOCALAPPDATA 'RDPManager\logs'
$started = Get-Date
$env:RDPMANAGER_DATA_DIR = $data
$env:RDPMANAGER_SCENARIO = $Scenario -eq 'full' ? 'e2e' : $Scenario
$env:RDPMANAGER_E2E_PROXY_CONTROL = "$($proxyPort + 1)"
$env:RDPMANAGER_START_OFFSCREEN = '1'
$env:RDPMANAGER_SNAPSHOT_DIR = $OutDir
$env:RDPMANAGER_E2E_FULLSCREEN = if ($NoFullScreen) { '0' } else { '1' }
$control = $null
try {
    if ($Scenario -eq 'server') {
        $control = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $proxyPort + 1) # the app asks for each fault here
        $control.Start()
    }
    $p = Start-Process -FilePath $Exe -PassThru
    $limit = (Get-Date).AddMinutes($Scenario -eq 'server' ? 15 : $Scenario -eq 'exit' ? 1 : 7)
    $hungSince = $null
    while (-not $p.WaitForExit(100) -and (Get-Date) -lt $limit) {
        $p.Refresh()
        if ($p.Responding) { $hungSince = $null } elseif (-not $hungSince) { $hungSince = Get-Date }
        elseif (((Get-Date) - $hungSince).TotalSeconds -gt 30) { 'FROZEN: the app stopped responding for 30 s'; break }
        if ($control -and $control.Pending()) {
            $client = $control.AcceptTcpClient()
            try {
                $stream = $client.GetStream()
                $command = [IO.StreamReader]::new($stream).ReadLine()
                $answer = try { Invoke-HostCommand $command } catch { "error: $($_.Exception.Message -replace '\s+', ' ')" }
                $bytes = [Text.Encoding]::UTF8.GetBytes("$answer`n")
                $stream.Write($bytes, 0, $bytes.Length)
            }
            finally { $client.Dispose() }
        }
    }
    $ended = $p.HasExited
    if (-not $ended) { $p.Kill(); 'TIMEOUT: the app did not end by itself, killed' }
    "exit code $($p.ExitCode)"
}
finally {
    if ($control) { $control.Stop() }
    if ($original) {
        $giveUp = (Get-Date).AddMinutes(6) # after a restart the host accepts remote control later than Remote Desktop
        while ($true) {
            try { [void](Invoke-HostCommand 'unblock'); [void](Invoke-HostCommand 'restore'); 'host settings restored'; break }
            catch {
                if ((Get-Date) -gt $giveUp) {
                    Write-Host "The host's settings could NOT be restored: $($_.Exception.Message) See host-settings-before.json in $OutDir." -ForegroundColor Red
                    break
                }
                Start-Sleep 10
            }
        }
    }
    Copy-Item (Join-Path $data 'logs') (Join-Path $OutDir 'logs') -Recurse -Force -ErrorAction SilentlyContinue
    if ($proxy -and -not $proxy.HasExited) { $proxy.Kill() }
    Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
    Remove-Item Env:\E2E_PASSWORD -ErrorAction SilentlyContinue
}
$log = Get-ChildItem (Join-Path $OutDir 'logs') -Filter *.log | Where-Object { $_.LastWriteTime -ge $started } | Sort-Object LastWriteTime | Select-Object -Last 1
"log: $($log.FullName)"
Select-String -Path $log.FullName -Pattern 'E2E |disconnected from|signed in|remote desktop size|Full screen|\[ERR\]|\[FTL\]|Exception' | ForEach-Object { $_.Line -replace '^\S+ \S+ ', '' }

$done = Select-String -Path $log.FullName -Pattern 'E2E DONE passed=(\d+) failed=(\d+)' | Select-Object -Last 1
if (-not $done) { Write-Host 'The scenario did not finish.' -ForegroundColor Red; exit 1 }
exit ([int]$done.Matches[0].Groups[2].Value -gt 0 -or -not $ended ? 1 : 0)
