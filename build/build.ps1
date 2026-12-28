#Requires -Version 7
<#
.SYNOPSIS
    Restore, build and test the whole solution. CI will run exactly this script later.
.PARAMETER Configuration
    Debug or Release (default: Release).
.PARAMETER Locked
    Fail if packages.lock.json files are out of date (use in CI once lock files are committed).
#>
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [switch] $Locked
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$solution = Join-Path $root 'RDPManager.slnx'

function Invoke-Step([string] $name, [scriptblock] $action) {
    Write-Host "==> $name" -ForegroundColor Cyan
    & $action
    if ($LASTEXITCODE -ne 0) { throw "$name failed with exit code $LASTEXITCODE" }
}

Invoke-Step 'dotnet --version' { dotnet --version }
$restoreArgs = @($solution)
if ($Locked) { $restoreArgs += '--locked-mode' }
Invoke-Step 'restore' { dotnet restore @restoreArgs }
Invoke-Step 'build'   { dotnet build $solution -c $Configuration --no-restore }
Invoke-Step 'test'    { dotnet test --solution $solution -c $Configuration --no-build }
Write-Host 'Build succeeded.' -ForegroundColor Green
