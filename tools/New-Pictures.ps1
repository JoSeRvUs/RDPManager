#Requires -Version 7
<#
.SYNOPSIS
    Draws the pictures of the README and the guide again (docs/images), from the real windows with the sample library.
.DESCRIPTION
    Runs DocumentationPictures of the desktop tests. Sessions are simulated, their desktops are drawn: no server is needed.
#>
param([string] $Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:RDPMANAGER_PICTURES = Join-Path $root 'docs/images'
try {
    & $Dotnet run --project (Join-Path $root 'tests/RDPManager.Desktop.Tests') -c Release -- -class RDPManager.Desktop.Tests.DocumentationPictures
    if ($LASTEXITCODE -ne 0) { throw "drawing failed ($LASTEXITCODE)" }
}
finally { Remove-Item Env:RDPMANAGER_PICTURES }
