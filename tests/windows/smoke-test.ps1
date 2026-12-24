# Installs PixelDesktopBridge, opens every page without a phone, updates it and removes it again.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Screen.ps1"
. "$PSScriptRoot/App.ps1"
Set-ScreenSize 1920 1080

function Uninstall-App {
    (Start-Process "$folder\unins000.exe" -PassThru -Wait -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES').ExitCode
}

function Close-App($Process) {
    "closing: $($Process.CloseMainWindow())"
    if (-not $Process.WaitForExit(20000)) { throw 'the application does not close' }
    "closed with $($Process.ExitCode)"
    Start-Sleep 1
}

$folder = Install-App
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

    # Neither setup nor uninstaller replaces files under the running application.
    $codes = (Invoke-Setup), (Uninstall-App)
    "while the application is open, setup ends with $($codes[0]) and the uninstaller with $($codes[1])"
    if ($app.HasExited -or 0 -in $codes) { throw 'they did not wait for the application to be closed' }

    Invoke-Element Settings
    Start-Sleep 1
    Set-Switch 'Start in fullscreen' $true
    Close-App $app
    if (Get-Process adb -ErrorAction SilentlyContinue) { throw 'adb is still running' }

    # An update keeps the settings, and the adb of another program running.
    $other = (New-Item -ItemType Directory -Force "$env:TEMP\another program").FullName
    Copy-Item "$folder\scrcpy\adb.exe", "$folder\scrcpy\AdbWin*.dll" $other
    [void](Start-Process "$other\adb.exe" 'start-server' -PassThru -WindowStyle Hidden).WaitForExit(20000)
    $server = Get-Process adb
    [void](Install-App)
    if ($server.HasExited) { throw 'the update has stopped the adb of another program' }
    "updated, the other program's adb $($server.Id) still runs"
    [void](Start-Process "$other\adb.exe" 'kill-server' -PassThru -WindowStyle Hidden).WaitForExit(20000)
    $app = Start-Process "$folder\PixelDesktopBridge.exe" -PassThru
    Wait-Text Situation 'Connect' 30
    Invoke-Element Settings
    Start-Sleep 1
    if (-not (Test-Switch 'Start in fullscreen')) { throw 'the update has lost the settings' }
    'the setting has survived the update'

    # As after a crash: the application is gone, its adb is not.
    Stop-Process -Id $app.Id
    Start-Sleep 1
    "left behind by the crash: $((Get-Process adb).Path)"
}
catch {
    if ($app.HasExited) { Show-Start "$folder\PixelDesktopBridge.exe" }
    throw
}
finally {
    Show-AppLog
}

"uninstaller ended with $(Uninstall-App)"
Start-Sleep 3
if (Test-Path $folder) { Get-ChildItem $folder -Recurse | Select-Object -First 20 FullName; throw 'files are left behind' }
if (Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Filter PixelDesktopBridge*) { throw 'the start menu entry is left behind' }
if (Get-Process adb -ErrorAction SilentlyContinue) { throw 'adb is still running' }
if (-not (Test-Path "$env:LOCALAPPDATA\PixelDesktopBridge\settings.json")) { throw 'the settings were removed without being asked' }
'everything is gone, settings and logs were kept'
