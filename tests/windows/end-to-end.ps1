# Uses the installed application like a person would. An Android 17 emulator stands in for the phone. The application prepares it,
# opens the desktop and goes through its hardware test. Clicks and keys on the desktop are real ones; what a person would look at is
# read from Android itself. Expects an emulator that was booted with PREPARE=no.
$ErrorActionPreference = 'Stop'
foreach ($file in 'Screen', 'Input', 'App', 'Phone') { . "$PSScriptRoot/$file.ps1" }
Set-ScreenSize 1920 1080

$failures = [System.Collections.Generic.List[string]]::new()
function Assert-That([string]$What, $Condition) {
    if ($Condition) { "ok    $What" } else { "FAIL  $What"; $failures.Add($What); Write-Host "::error::$What" }
}
function Write-Title([string]$Text) { ''; "######## $Text" }

# Answers the questions of the hardware test. Each answer is what Android reports, never a mere "yes".
function Complete-HardwareTest([int]$Minutes = 12) {
    $limit = (Get-Date).AddMinutes($Minutes); $done = @{}
    while ((Get-Date) -lt $limit) {
        $title = Get-Text TestTitle; $text = Get-Text TestText
        if ($title -in 'The test is complete', 'The test was stopped') { "$title. $text"; return }
        if (-not (Find-Element TestYes)) {
            if ($title -eq "The phone's screen stays off" -and -not $done[$title]) {
                $done[$title] = $true
                $script:dark = Move-PhoneWindow contacts -140 70; "in the dark: $($dark.App) $($dark.From) -> $($dark.To)"
                Save-Screen dark
            }
            elseif ($title -eq 'Pull the USB cable now' -and -not $done[$title]) {
                $done[$title] = $true
                # The phone cannot tell a pulled cable from a computer that is gone: the connection ends without a goodbye.
                Start-PanelLog 60; Start-Sleep 2; & $Adb kill-server; "connection cut at $(Get-Date -Format HH:mm:ss)"
            }
            Start-Sleep -Milliseconds 300
            continue
        }

        $answer = switch ($title) {
            'Look at the desktop window' {
                Start-Sleep 5; [void](Show-Desktop); Save-Screen desktop | Out-Host
                [bool]((Invoke-Phone 'dumpsys window windows') -match "Window #\d+ Window\{.*Taskbar")
            }
            'Move a window' { Start-Sleep 8; $moved = Move-PhoneWindow documentsui 170 90; Write-Host "$($moved.App) $($moved.From) -> $($moved.To)"; Save-Screen moved | Out-Host; $true }
            'Type something' { Write-ToPhone 'lazy-42'; Save-Screen typed | Out-Host; $true }
            'Which keyboard and pointer?' { $false } # Neither: the input came from this script.
            'Look at the phone' {
                if ($text -match 'by itself') {
                    [void](Wait-Phone 'reaching the phone again' { Get-NetTCPConnection -State Listen -LocalPort 5037 -ErrorAction SilentlyContinue } 60)
                    [void](& $Adb wait-for-device); $log = Get-PanelLog; $log | Select-Object -First 25 | Out-Host
                    $off = [array]::IndexOf([string[]]($log -replace '.*=' ), 'Off'); $on = [array]::LastIndexOf([string[]]($log -replace '.*='), 'On')
                    $off -ge 0 -and $on -gt $off
                }
                else { $power = Get-PanelPower; Write-Host "power mode of the phone's screen: $power"; $power -eq $(if ($text -match 'black') { 'Off' } else { 'On' }) }
            }
            'Look at the desktop' { $dark.HasMoved }
            'Installing and starting' { $true } # By the installer and three clicks.
            default { throw "unknown question: $title" }
        }
        "[$(Get-Date -Format HH:mm:ss)] $title ($text) -> $answer"
        Invoke-Element $(if ($answer) { 'TestYes' } else { 'TestNo' })
        Start-Sleep -Milliseconds 700
    }
    throw 'the hardware test did not come to an end'
}

# Opens a form with text fields on the desktop and types into it.
function Write-ToPhone([string]$Word) {
    foreach ($permission in 'READ_CONTACTS', 'WRITE_CONTACTS', 'GET_ACCOUNTS', 'READ_PHONE_STATE', 'READ_PHONE_NUMBERS', 'CALL_PHONE', 'POST_NOTIFICATIONS') {
        [void](Invoke-Phone "pm grant com.google.android.contacts android.permission.$permission")
    }
    [void](Invoke-Phone "am start --display $((Get-Desktop).Id) -a android.intent.action.INSERT -t vnd.android.cursor.dir/contact")
    $field = Wait-Phone 'opening a form' { Find-OnPhone -Class 'android.widget.EditText' } 60
    $x, $y = ConvertTo-Screen $field.X $field.Y
    Send-Click $x $y; Start-Sleep 5; Send-Text $Word; Start-Sleep 2
}

Write-Title 'install and start'
$folder = Install-App
$script:Adb = "$folder\scrcpy\adb.exe"
$env:PDB_ALLOW_EMULATOR = '1'
$app = Start-Process "$folder\PixelDesktopBridge.exe" -PassThru
try {
    Write-Title 'prepare the phone'
    Wait-Text Situation '^Prepare ' 120
    Save-Screen prepare
    Invoke-Element MainAction
    Invoke-Element 'Prepare and restart' -Name
    Wait-Text Situation 'is restarting' 30
    Wait-Text Situation 'is ready$' 400
    Assert-That 'the developer option for floating windows is on' ((Invoke-Phone 'settings get global enable_freeform_support') -eq '1')
    Save-Screen ready

    Write-Title 'the hardware test, with this script as the person'
    Invoke-Element Diagnostics
    Invoke-Element TestStart
    Complete-HardwareTest
    foreach ($id in [char[]]'ABCDEFGHIJ') {
        $result = Get-Text "Result $id"
        # The connection of an emulator is no USB cable, its bootloader is none, and nobody has touched this computer's keyboard.
        $expected = if ("$id" -in 'A', 'D', 'I') { 'not tested' } else { 'passed' }
        Assert-That "$id is '$result', expected '$expected'" ($result -eq $expected)
    }
    (Find-Element TestSave).SetFocus(); Save-Screen result
    Invoke-Element TestSave
    New-Item -ItemType Directory -Force evidence | Out-Null
    Save-ToFile "$PWD\evidence\hardware-test-on-an-emulator.txt"
    '::group::the report'; Get-Content evidence\hardware-test-on-an-emulator.txt; '::endgroup::'
    $report = Get-Content evidence\hardware-test-on-an-emulator.txt -Raw
    Assert-That 'the word that was typed has arrived' ($report -match 'show “lazy-42”: [1-9]')
    Assert-That 'the report does not name the phone''s serial number' ($report -notmatch 'emulator-\d+')
    Invoke-Element Dashboard
    Wait-Text Situation 'is ready$' 60
    Assert-That 'the phone''s screen is on again' ((Get-PanelPower) -eq 'On')
    Assert-That 'the desktop is gone' (-not (Get-Desktop))
}
catch {
    Save-Screen failure
    "FAIL  $_"; $failures.Add("$_"); $_.ScriptStackTrace
    '::group::texts of the window'; Get-AllText; '::endgroup::'
}
finally {
    Show-AppLog 400
}

Write-Title 'result'
if ($failures.Count) { $failures; throw "$($failures.Count) checks have failed" }
'everything is as expected'
