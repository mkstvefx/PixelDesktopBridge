# Downloads the programs PixelDesktopBridge is built on, checks them against the hashes in scrcpy/scrcpy.env and puts
# what is needed into artifacts/scrcpy. The build copies that folder next to the application.
param(
    # The part that runs on the phone, built by packaging/scrcpy/build-server.sh
    [Parameter(Mandatory)] [string] $Server,
    [ValidateSet('x64', 'arm64')] [string] $Architecture = 'x64'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # drawing the progress takes longer than the download
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = Split-Path $PSScriptRoot
$release = @{}
foreach ($line in Get-Content "$PSScriptRoot/scrcpy/scrcpy.env") {
    if ($line -match '^(\w+)=(.*)$') { $release[$Matches[1]] = $Matches[2] }
}

$system = @{ x64 = 'win64'; arm64 = 'winarm64' }[$Architecture]
$name = "scrcpy-$system-v$($release.SCRCPY_VERSION)"
$downloads = Join-Path $root 'artifacts/downloads'
$archive = Join-Path $downloads "$name.zip"
New-Item -ItemType Directory -Force $downloads | Out-Null
if (-not (Test-Path $archive)) {
    Invoke-WebRequest -UseBasicParsing "https://github.com/Genymobile/scrcpy/releases/download/v$($release.SCRCPY_VERSION)/$name.zip" -OutFile $archive
}

$hash = (Get-FileHash $archive -Algorithm SHA256).Hash
if ($hash -ne $release["SCRCPY_$($system.ToUpperInvariant())_SHA256"]) {
    Remove-Item $archive
    throw "$name.zip is not the file that was released: its SHA-256 is $hash"
}

$target = Join-Path $root 'artifacts/scrcpy'
if (Test-Path $target) { Remove-Item -Recurse $target }
New-Item -ItemType Directory $target | Out-Null

# Not needed: the original server and the scripts that open a console.
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($entry in $zip.Entries) {
        if ($entry.Name -match '\.(exe|dll|txt)$' -or $entry.Name -eq 'disconnected.png') {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $target $entry.Name))
        }
    }
}
finally {
    $zip.Dispose()
}

Copy-Item $Server (Join-Path $target 'pixeldesktopbridge-server')
# scrcpy shows this picture as the icon of its window, which is the window of the desktop.
Copy-Item (Join-Path $root 'src/PixelDesktopBridge.App/Assets/PixelDesktopBridge.png') (Join-Path $target 'scrcpy.png')

Get-ChildItem $target | Select-Object Name, Length, @{ Name = 'SHA256'; Expression = { (Get-FileHash $_.FullName).Hash.ToLowerInvariant() } } |
    Format-Table -AutoSize | Out-String -Width 160
