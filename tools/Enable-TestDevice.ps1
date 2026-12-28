<#
.SYNOPSIS
    Run ON THE TEST DEVICE, as administrator: lets one PC manage it through encrypted PowerShell remoting.
.DESCRIPTION
    Turns on PowerShell remoting over HTTPS (port 5986) with a self-signed certificate and opens the firewall only for
    the PC given in -AllowFrom. Unencrypted remoting (port 5985) stays closed. Also makes sure Remote Desktop is on.
    Local administrators can then act as administrators remotely. For test devices only.
.PARAMETER AllowFrom
    The address of the only PC that may connect.
.PARAMETER Undo
    Turns remote control off again. Remote Desktop itself is left as it is.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\Enable-TestDevice.ps1
#>
param(
    [string] $AllowFrom = '192.168.137.1',
    [switch] $Undo
)

$ErrorActionPreference = 'Stop'

$me = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Open PowerShell with "Run as administrator" and start this again.'
}

$ruleName = 'RDPManager test control (HTTPS 5986)'
$certName = 'RDPManager test control'
$policyKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
$rdpKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'

function Remove-Listener([string] $Transport) {
    Get-ChildItem WSMan:\localhost\Listener |
        Where-Object { $_.Keys -contains "Transport=$Transport" } |
        Remove-Item -Recurse -Force
}

function Remove-OwnRuleAndCertificate {
    Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.FriendlyName -eq $certName } | Remove-Item
}

if ($Undo) {
    if ((Get-Service WinRM).Status -eq 'Running') { Remove-Listener 'HTTPS' }
    Remove-OwnRuleAndCertificate
    Remove-ItemProperty -Path $policyKey -Name LocalAccountTokenFilterPolicy -ErrorAction SilentlyContinue
    Stop-Service WinRM -Force
    Set-Service WinRM -StartupType Manual
    Write-Host 'Remote control is off again.' -ForegroundColor Green
    return
}

# Block the unencrypted way in straight after Windows opens it.
Enable-PSRemoting -Force -SkipNetworkProfileCheck | Out-Null
Get-NetFirewallRule -Name 'WINRM-HTTP-In-TCP*' -ErrorAction SilentlyContinue | Disable-NetFirewallRule
Remove-Listener 'HTTP'
Remove-Listener 'HTTPS'
Remove-OwnRuleAndCertificate

$cert = New-SelfSignedCertificate -DnsName $env:COMPUTERNAME -CertStoreLocation Cert:\LocalMachine\My `
    -FriendlyName $certName -NotAfter (Get-Date).AddYears(1)
New-Item -Path WSMan:\localhost\Listener -Transport HTTPS -Address * -CertificateThumbPrint $cert.Thumbprint -Force | Out-Null
New-ItemProperty -Path $policyKey -Name LocalAccountTokenFilterPolicy -Value 1 -PropertyType DWord -Force | Out-Null
New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Protocol TCP -LocalPort 5986 `
    -RemoteAddress $AllowFrom -Action Allow -Profile Any | Out-Null
Set-Service WinRM -StartupType Automatic
Restart-Service WinRM -Force

if ((Get-ItemProperty $rdpKey).fDenyTSConnections -ne 0) {
    Set-ItemProperty $rdpKey -Name fDenyTSConnections -Value 0
    Get-NetFirewallRule -Group '@FirewallAPI.dll,-28752' -ErrorAction SilentlyContinue | Enable-NetFirewallRule
}

# net.exe also works where Get-LocalGroupMember trips over orphaned or cloud accounts.
$groupName = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544').Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
Write-Host ''
$off = @(Get-NetFirewallProfile -PolicyStore ActiveStore | Where-Object { "$($_.Enabled)" -ne 'True' })
if ($off.Count -eq 0) {
    Write-Host "Ready: $env:COMPUTERNAME accepts remote control from $AllowFrom only." -ForegroundColor Green
}
else {
    Write-Host "Ready, but Windows Firewall is OFF ($($off.Name -join ', ')): every device on this network can reach the remote control port." -ForegroundColor Yellow
    Write-Host 'To limit it to one PC, turn the firewall on: Set-NetFirewallProfile -All -Enabled True'
}
Write-Host "Certificate: $($cert.Thumbprint)"
Write-Host ''
net.exe localgroup $groupName
