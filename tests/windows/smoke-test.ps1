# Installs PixelDesktopBridge, opens every page without a phone, and removes it again.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Screen.ps1"
. "$PSScriptRoot/App.ps1"
Set-ScreenSize 1920 1080

$setup = Get-ChildItem artifacts/release/*-setup.exe | Select-Object -First 1
"$($setup.Name): $([Math]::Round($setup.Length / 1MB, 1)) MB"
$p = Start-Process $setup.FullName -PassThru -Wait -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/CURRENTUSER', "/LOG=$PWD\setup.log"
if ($p.ExitCode -ne 0) { Get-Content setup.log -Tail 40; throw "setup ended with $($p.ExitCode)" }
$folder = "$env:LOCALAPPDATA\Programs\PixelDesktopBridge"
$files = Get-ChildItem $folder -Recurse -File
"installed: $($files.Count) files, $([Math]::Round(($files | Measure-Object Length -Sum).Sum / 1MB)) MB"
Get-ChildItem $folder -Directory | Where-Object Name -in scrcpy, licenses | Get-ChildItem | ForEach-Object { '  ' + $_.FullName.Substring($folder.Length + 1) }

try {
    $begin = Get-Date
    $app = Start-Process "$folder\PixelDesktopBridge.exe" -PassThru
    [void](Get-AppWindow)
    "window after $([Math]::Round(((Get-Date) - $begin).TotalSeconds, 1)) s"
    Wait-Text Situation 'Connect' 30
    Start-Sleep 2
    Save-Screen page-dashboard
    foreach ($page in 'Desktop', 'Settings', 'Diagnostics') {
        Invoke-Element $page
        Start-Sleep 2
        Save-Screen "page-$($page.ToLowerInvariant())"
    }

    '::group::texts of the last page'; Get-AllText; '::endgroup::'
    Get-Process PixelDesktopBridge, adb | Select-Object Name, Id, @{ n = 'MB'; e = { [int]($_.WorkingSet64 / 1MB) } }, CPU, Path | Format-List
    Get-NetTCPConnection -State Listen | Where-Object OwningProcess -in (Get-Process PixelDesktopBridge, adb).Id | Select-Object LocalAddress, LocalPort, OwningProcess | Format-Table

    # A second start brings the first one to the front.
    $second = Start-Process "$folder\PixelDesktopBridge.exe" -PassThru
    if (-not $second.WaitForExit(15000)) { throw 'the second instance stays open' }
    "second instance ended with $($second.ExitCode), running: $((Get-Process PixelDesktopBridge).Count)"

    "closing: $($app.CloseMainWindow())"
    if (-not $app.WaitForExit(20000)) { throw 'the application does not close' }
    "closed with $($app.ExitCode)"
    Start-Sleep 1
    if (Get-Process adb -ErrorAction SilentlyContinue) { throw 'adb is still running' }
}
catch {
    if ($app.HasExited) { Show-Start "$folder\PixelDesktopBridge.exe" }
    throw
}
finally {
    Show-AppLog
}

$p = Start-Process "$folder\unins000.exe" -PassThru -Wait -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES'
Start-Sleep 3
"uninstaller ended with $($p.ExitCode)"
if (Test-Path $folder) { Get-ChildItem $folder -Recurse | Select-Object -First 20 FullName; throw 'files are left behind' }
if (Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Filter PixelDesktopBridge*) { throw 'the start menu entry is left behind' }
'everything is gone, settings and logs were kept'
