# Builds a release: stamps the version, compiles Release, makes the installer and a portable zip in dist\.
#   powershell -ExecutionPolicy Bypass -File tools\build-release.ps1 -Version 2.0.0
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# 1. stamp the version into AssemblyInfo
$info = 'Properties\AssemblyInfo.cs'
$text = [IO.File]::ReadAllText($info)
$text = $text -replace 'AssemblyVersion\("[^"]*"\)', "AssemblyVersion(""$Version.0"")" `
              -replace 'AssemblyFileVersion\("[^"]*"\)', "AssemblyFileVersion(""$Version.0"")" `
              -replace 'AssemblyInformationalVersion\("[^"]*"\)', "AssemblyInformationalVersion(""$Version"")"
[IO.File]::WriteAllText($info, $text, (New-Object Text.UTF8Encoding $true))

# 2. build
$msbuild = (Get-Command msbuild -ErrorAction SilentlyContinue).Source
if (-not $msbuild) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
}
& $msbuild DesktopDisplayBoard.csproj /t:Rebuild /p:Configuration=Release /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

# 3. installer (Inno Setup 6)
$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
          "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc -and $env:CI) {
    choco install innosetup -y --no-progress | Out-Null
    $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
}
if (-not $iscc) { throw "Inno Setup 6 not found. Install it with:  winget install JRSoftware.InnoSetup" }

if (Test-Path dist) { Remove-Item -Recurse -Force dist }
New-Item -ItemType Directory dist | Out-Null
& $iscc /Q "/DAppVersion=$Version" installer\TaskDock.iss
if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }

# 4. portable zip (no install needed — just unzip and run)
$stage = Join-Path $env:TEMP "TaskDock-$Version"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory $stage | Out-Null
Copy-Item bin\Release\TaskDock.exe $stage
if (Test-Path bin\Release\TaskDock.exe.config) { Copy-Item bin\Release\TaskDock.exe.config $stage }
Compress-Archive -Path "$stage\*" -DestinationPath "dist\TaskDock-$Version-portable.zip"
Remove-Item -Recurse -Force $stage

Get-ChildItem dist | ForEach-Object { "{0}  ({1:N0} KB)" -f $_.Name, ($_.Length / 1KB) }
