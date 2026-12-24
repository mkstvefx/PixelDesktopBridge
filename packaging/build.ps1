# Builds the installer: packaging/build.ps1 -Server scrcpy-server
#
# Needs the .NET SDK named in global.json and Inno Setup 6 or newer. The file for the phone comes from
# packaging/scrcpy/build-server.sh, which needs a JDK and the Android SDK.
param(
    [Parameter(Mandatory)] [string] $Server,
    [ValidateSet('x64', 'arm64')] [string] $Architecture = 'x64',
    # Stops after the application's folder is complete.
    [switch] $NoInstaller
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$source = Join-Path $root "artifacts/app-$Architecture"

& "$PSScriptRoot/get-programs.ps1" -Server $Server -Architecture $Architecture

if (Test-Path $source) { Remove-Item -Recurse $source }
dotnet publish "$root/src/PixelDesktopBridge.App" --configuration Release --runtime "win-$Architecture" --output $source --verbosity minimal
if ($LASTEXITCODE -ne 0) { throw 'the build failed' }
foreach ($file in 'PixelDesktopBridge.exe', 'PixelDesktopBridge.pri', 'scrcpy/scrcpy.exe', 'scrcpy/adb.exe', 'scrcpy/pixeldesktopbridge-server', 'licenses/THIRD-PARTY-NOTICES.txt') {
    if (-not (Test-Path "$source/$file")) { throw "$file is missing, the application would not work" }
}

$version = (Get-Item "$source/PixelDesktopBridge.dll").VersionInfo.FileVersion -replace '\.0$'
if ($NoInstaller) { return }

$compiler = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
    Get-ChildItem "$env:ProgramFiles\Inno Setup *\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup *\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup *\ISCC.exe" -ErrorAction SilentlyContinue |
        ForEach-Object FullName
) | Where-Object { $_ } | Select-Object -First 1
if (-not $compiler) { throw 'Inno Setup is not installed: https://jrsoftware.org/isdl.php' }
& $compiler /Qp "/DVersion=$version" "/DArchitecture=$Architecture" "/DSource=$source" "$PSScriptRoot/installer/PixelDesktopBridge.iss"
if ($LASTEXITCODE -ne 0) { throw 'the installer could not be built' }

$release = Join-Path $root 'artifacts/release'
Get-ChildItem $release -Filter *.exe | ForEach-Object { "$((Get-FileHash $_.FullName).Hash.ToLowerInvariant())  $($_.Name)" } |
    Tee-Object (Join-Path $release 'SHA256SUMS.txt')
