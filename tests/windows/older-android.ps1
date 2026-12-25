# A phone whose Android has no Desktop Mode for a computer: the application has to say so, and must not show anything else instead.
# Expects an emulator with Android 16 that was booted with PREPARE=no.
# 36: there is no Desktop Mode at all, and nothing may be started or changed. 36.1: there is one, but only for monitors, which shows at the start.
param([ValidateSet('36', '36.1')][string] $Api = '36')
$ErrorActionPreference = 'Stop'
foreach ($file in 'Screen', 'Input', 'App', 'Phone') { . "$PSScriptRoot/$file.ps1" }
Set-ScreenSize 1920 1080

$folder = Install-App
$script:Adb = "$folder\scrcpy\adb.exe"
$env:PDB_ALLOW_EMULATOR = '1'
[void](Start-Process "$folder\PixelDesktopBridge.exe" -PassThru)
try {
    if ($Api -eq '36.1') {
        Wait-Text Situation '^Prepare ' 400
        Invoke-Element MainAction
        Invoke-Element 'Prepare and restart' -Name
        Wait-Text Situation 'is ready$' 420
        Invoke-Element MainAction
        Wait-Text SituationText 'only for a monitor' 180
        '::group::texts of the window'; Get-AllText; '::endgroup::'
        Save-Screen older-android-refused
        if (Find-Element MainAction) { throw 'the application offers to try again, or a restart that would not help' }
        # The window has just closed, and Android takes a moment to remove the display that belonged to it.
        $closed = Get-Date
        [void](Wait-Phone 'removing the display' { -not (Get-Desktop) } 30)
        "the display is gone $([Math]::Round(((Get-Date) - $closed).TotalSeconds, 1)) s after the message"
        if (Get-Process scrcpy -ErrorAction SilentlyContinue) { throw 'the window is still open, and it does not show a desktop' }
        'nothing is shown in place of the desktop'
        return
    }

    Wait-Text SituationText 'no Desktop Mode' 120
    '::group::texts of the window'; Get-AllText; '::endgroup::'
    Save-Screen older-android
    if (Find-Element MainAction) { throw 'the application offers to start or prepare something' }
    'it offers no button to start'
    Invoke-Element Diagnostics; Start-Sleep 2; Save-Screen older-android-checks
    $version = Invoke-Phone 'getprop ro.build.version.release'
    $freeform = Invoke-Phone 'settings get global enable_freeform_support'
    "Android $version, enable_freeform_support=$freeform"
    if ($freeform -eq '1') { throw 'the application has changed a setting of the phone' }
    if (Get-Desktop) { throw 'there is a desktop' }
    if (Invoke-Phone 'ls /data/local/tmp' | Where-Object { $_ -match 'pixeldesktopbridge|scrcpy' }) { throw 'something was left on the phone' }
    'nothing was changed on the phone'
}
finally { Show-AppLog }
