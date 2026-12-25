# A phone with an Android that has no Desktop Mode for USB: the application has to say so, and must not start or change anything.
# Expects an emulator with Android 16 or older that was booted with PREPARE=no.
$ErrorActionPreference = 'Stop'
foreach ($file in 'Screen', 'Input', 'App', 'Phone') { . "$PSScriptRoot/$file.ps1" }
Set-ScreenSize 1920 1080

$folder = Install-App
$script:Adb = "$folder\scrcpy\adb.exe"
$env:PDB_ALLOW_EMULATOR = '1'
[void](Start-Process "$folder\PixelDesktopBridge.exe" -PassThru)
try {
    Wait-Text SituationText 'needs Android 17' 120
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
