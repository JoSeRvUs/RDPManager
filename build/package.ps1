#Requires -Version 7
<#
.SYNOPSIS
    Publishes the self-contained production build (no test code, symbols or samples) and zips it:
    artifacts/RDPManager-<version>-win-x64.zip  (unzip anywhere, run RDPManager.exe).
    With -Installer it also builds the per-user installer artifacts/RDPManager-<version>-setup.exe (Inno Setup 6).
.PARAMETER Dotnet
    Path of dotnet.exe (default: the one on PATH).
.PARAMETER Installer
    Also build the installer. Needs Inno Setup 6 (winget install JRSoftware.InnoSetup --scope user).
.PARAMETER SampleData
    Add the sample library and Start-with-sample-data.cmd to the zip.
.PARAMETER UpdateRepository
    The GitHub repository (owner/name) whose releases the app checks for updates. Empty: no update check.
.PARAMETER BuildVersion
    Builds this version instead of the one in the project file (to try an update).
#>
param([string] $Dotnet = 'dotnet', [switch] $Installer, [switch] $SampleData, [string] $UpdateRepository = 'JoSeRvUs/RDPManager', [string] $BuildVersion = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src/RDPManager.Desktop/RDPManager.Desktop.csproj'
[xml] $csproj = Get-Content $project
$version = @($csproj.Project.PropertyGroup.InformationalVersion | Where-Object { $_ })[0]
$fileVersion = @($csproj.Project.PropertyGroup.Version | Where-Object { $_ })[0]
$versionArguments = @()
if ($BuildVersion) {
    $version = $fileVersion = $BuildVersion
    $versionArguments = "-p:Version=$BuildVersion", "-p:InformationalVersion=$BuildVersion"
}
$name = "RDPManager-$version-win-x64"
$out = Join-Path $root "artifacts/$name"
$zip = "$out.zip"

if (Test-Path $out) { Remove-Item -Recurse -Force $out }
& $Dotnet publish $project -c Release -r win-x64 --self-contained -p:Production=true -p:PublishReadyToRun=true -p:DebugType=none -p:PublishDocumentationFiles=false -p:PublishReferencesDocumentationFiles=false "-p:UpdateRepository=$UpdateRepository" @versionArguments -o $out
if ($LASTEXITCODE -ne 0) { throw "publish failed ($LASTEXITCODE)" }

Get-ChildItem $out -Filter *.pdb | Remove-Item -Force # native libraries bring theirs (80 MB)
Copy-Item (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') $out

if ($Installer) {
    # Before any sample data is added for the zip.
    $iscc = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue)?.Source
        (Join-Path $env:LOCALAPPDATA 'Programs/Inno Setup 6/ISCC.exe')
        (Get-Item "${env:ProgramFiles(x86)}/Inno Setup */ISCC.exe" -ErrorAction SilentlyContinue | Select-Object -Last 1)?.FullName
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 was not found: winget install JRSoftware.InnoSetup --scope user' }
    & $iscc /Qp "/DAppVersion=$version" "/DRepository=$UpdateRepository" "/DFileVersion=$fileVersion.0" "/DSourceDir=$out" "/DOutputDir=$(Join-Path $root 'artifacts')" (Join-Path $PSScriptRoot 'installer.iss')
    if ($LASTEXITCODE -ne 0) { throw "installer failed ($LASTEXITCODE)" }
    $setup = Join-Path $root "artifacts/RDPManager-$version-setup.exe"
    Write-Host "$setup  ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)" -ForegroundColor Green
    Write-Host "SHA-256 $((Get-FileHash $setup -Algorithm SHA256).Hash)"
}

if ($SampleData) {
    Copy-Item -Recurse (Join-Path $root 'samples/large') (Join-Path $out 'sample-data')
    Copy-Item (Join-Path $root 'samples/Start-with-sample-data.cmd') $out
}

if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "$zip  ($size MB)" -ForegroundColor Green
Write-Host "SHA-256 $hash"
