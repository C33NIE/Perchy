# Builds the Windows release of Perchy (the cross-platform app in Perchy.Desktop): one self-contained
# Perchy.exe, the installer and a portable zip in dist\. Needs the .NET 8 SDK and Inno Setup 6.
#   powershell -ExecutionPolicy Bypass -File tools\build-release.ps1 -Version 2.2.0
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# 1. publish one self-contained Perchy.exe (no .NET install needed on the user's PC)
$dotnet = if (Test-Path "$env:ProgramFiles\dotnet\dotnet.exe") { "$env:ProgramFiles\dotnet\dotnet.exe" } else { 'dotnet' }
$pub = Join-Path $root 'obj\win-publish'
if (Test-Path $pub) { Remove-Item -Recurse -Force $pub }
& $dotnet publish Perchy.Desktop\Perchy.Desktop.csproj -c Release -r win-x64 --self-contained true -nologo `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -p:InformationalVersion=$Version -o $pub
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

# 2. installer (Inno Setup 6)
$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
          "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc -and $env:CI) {
    choco install innosetup -y --no-progress | Out-Null
    $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
}
if (-not $iscc) { throw "Inno Setup 6 not found. Install it with:  winget install JRSoftware.InnoSetup" }

if (Test-Path dist) { Remove-Item -Recurse -Force dist }
New-Item -ItemType Directory dist | Out-Null
& $iscc /Q "/DAppVersion=$Version" installer\Perchy.iss
if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }

# 3. portable zip (no install needed: just unzip and run)
Compress-Archive -Path "$pub\Perchy.exe" -DestinationPath "dist\Perchy-$Version-portable.zip"

Get-ChildItem dist | ForEach-Object { "{0}  ({1:N0} KB)" -f $_.Name, ($_.Length / 1KB) }
