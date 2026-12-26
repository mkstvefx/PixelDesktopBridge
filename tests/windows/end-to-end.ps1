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

function Write-Failure($What) {
    Save-Screen "failure-$($failures.Count + 1)"
    "FAIL  $What"; $failures.Add("$What"); $What.ScriptStackTrace
    '::group::texts of the window'; Get-AllText; '::endgroup::'
}

# One part of the test. If it fails, the others can still find something out: they all begin with a phone that is ready.
function Test-Part([string]$Title, [scriptblock]$Steps) {
    if ($env:PDB_PARTS -and $Title -notmatch $env:PDB_PARTS) { "left out: $Title"; return }
    Write-Title $Title
    try { . $Steps }
    catch {
        Write-Failure $_
        foreach ($dialog in [Input32]::Dialogs()) { [Input32]::Close($dialog) }
        [void](Invoke-Phone 'locksettings clear --old 2468')
        if (-not $app.HasExited -and (Get-Desktop)) { [void](Show-Desktop); Send-Keys Ctrl+Shift+F12; Start-Sleep 10 }
    }
}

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

        # While the next question replaces the last one, the title may already be new and the text still old.
        Start-Sleep -Milliseconds 300
        if ((Get-Text TestTitle) -ne $title -or (Get-Text TestText) -ne $text) { continue }
        $answer = switch ($title) {
            'Look at the desktop window' {
                # Both have to be so: Android has a taskbar, and there is a bright bar at the bottom of the window.
                foreach ($i in 1..60) { $isSeen = Test-Picture; if ($isSeen) { break }; Start-Sleep 1 }
                Save-Screen desktop | Out-Host
                if (-not $isSeen) { Write-Taskbar }
                $isSeen -and (Test-Taskbar)
            }
            'Move a window' { Start-Sleep 8; $moved = Move-PhoneWindow documentsui 170 90 3; if (-not $moved.HasMoved) { $moved = Move-PhoneWindow settings 60 40 }; Write-Host "$($moved.App) $($moved.From) -> $($moved.To)"; Save-Screen moved | Out-Host; $moved.HasMoved }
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
        if (-not $script:hasLostTaskbar -and $title -in 'Move a window', 'Type something' -and -not (Test-Taskbar)) {
            $script:hasLostTaskbar = $true; 'The taskbar has disappeared from the desktop.'; Write-Taskbar
        }
        Invoke-Element $(if ($answer) { 'TestYes' } else { 'TestNo' })
        Start-Sleep -Milliseconds 700
    }
    throw 'the hardware test did not come to an end'
}

# Waits until something is so, and reports it either way.
function Assert-Soon([string]$What, [scriptblock]$Condition, [int]$Seconds = 15) {
    $begin = Get-Date
    do { $result = & $Condition; if ($result) { break }; Start-Sleep -Milliseconds 400 } while (((Get-Date) - $begin).TotalSeconds -lt $Seconds)
    Assert-That "$What ($([int]((Get-Date) - $begin).TotalSeconds) s)" $result
    if (-not $result) { Show-AppLog 60 | Out-Host } # By the end of the test, this moment is no longer among the last lines.
}

# What a session may change on the phone.
# Waits for the picture of a desktop, with its taskbar. If there is none, the log gets what Android says about it. The time includes
# what the application does about it: after 12 seconds without a taskbar it starts Android's launcher again, which takes as long here.
function Assert-Picture([string]$What) {
    Assert-Soon $What { $script:hasPicture = Test-Picture; $script:hasPicture } 60
    if (-not $script:hasPicture) { Save-Screen "no-picture-$($failures.Count)"; Write-Taskbar; try { Write-OtherViews "no-picture-$($failures.Count)" } catch { "no other view: $_" | Out-Host } }
}

function Get-PhoneSettings {
    (Invoke-Phone 'for s in "global stay_on_while_plugged_in" "secure mirror_built_in_display" "secure show_ime_with_hard_keyboard" "system screen_off_timeout" "system screen_brightness_mode" "system min_refresh_rate" "system peak_refresh_rate" "global power_button_short_press"; do echo $s: $(settings get $s); done') -join '; '
}

# What the application takes from this computer.
function Measure-App([string]$When, [int]$Seconds = 15) {
    $process = Get-Process -Id $app.Id; $before = $process.TotalProcessorTime; $begin = Get-Date
    Start-Sleep $Seconds; $process.Refresh()
    $cpu = ($process.TotalProcessorTime - $before).TotalSeconds / ((Get-Date) - $begin).TotalSeconds * 100
    $result = [pscustomobject]@{ Memory = [int]($process.PrivateMemorySize64 / 1MB); Handles = $process.HandleCount; Threads = $process.Threads.Count }
    Write-Host "measured, ${When}: $($result.Memory) MB private memory, $([int]($process.WorkingSet64 / 1MB)) MB in use, $($result.Handles) handles, $($result.Threads) threads, $([Math]::Round($cpu, 1)) % of one processor core"
    $result
}

# Opens the desktop with the large button and waits for it.
function Open-Desktop([switch]$New) {
    Invoke-Element Dashboard
    Wait-Text Situation 'is ready$|^The desktop was closed$' 60
    if ($New -and (Find-Element StartNew)) { Invoke-Element StartNew } else { Invoke-Element MainAction }
    Wait-Text Situation 'The desktop is open' 120
}

# Everything Android knows about windows that should be there and are not, or cannot be seen.
function Write-Desks {
    '::group::the desks of Android'
    'containers:'; Invoke-Phone 'dumpsys activity containers | grep -E "Display [0-9]+ name|Task=|ActivityRecord" | cut -c1-230'
    'windows:'; Invoke-Phone 'dumpsys window windows | grep -E "^  Window #|mDisplayId=|mHasSurface|isOnScreen|isVisible" | cut -c1-200 | head -250'
    'transitions:'; Invoke-Phone 'dumpsys activity service SystemUIService WMShell | grep -iE -A25 "ShellTransitions|^ *Transitions|DesktopRepository|DesktopUserRepositories|desk.*transition" | cut -c1-260 | head -260'
    'processes that have ended:'; Invoke-Phone 'logcat -b events,crash,main,system -d -v time | grep -E "am_proc_died|am_kill|am_anr|am_crash|FATAL EX|Fatal signal|Killing [0-9]+:com.android.systemui|systemui.*has died|am_proc_start.*systemui" | cut -c1-260 | tail -40'
    'what has happened:'; Invoke-Phone 'logcat -d -v time | grep -iE "ShellTransitions|TransitionController|WindowManager.*[tT]ransition|SyncTimeout|BLASTSync|ShellDesktopMode|DesktopTasksController|DesksTransition|DesksOrganizer|DesktopDisplay|FATAL|AndroidRuntime" | cut -c1-330 | tail -260'
    '::endgroup::'
}

# What Android draws on its displays, from top to bottom, and why it leaves something out.
function Write-Layers {
    '::group::the layers of Android'
    'all:'; Invoke-Phone 'dumpsys SurfaceFlinger --frontend | sed -n "/^Layer Hierarchy/,/^Offscreen/p" | cut -c1-260 | head -450'
    'drawn:'; Invoke-Phone 'dumpsys SurfaceFlinger | sed -n "/^Composition list/,/^Input list/p" | cut -c1-260 | head -80'
    '::endgroup::'
}

# Clicks "Resume previous session" and compares the desktop with the one before.
function Resume-Desktop([string]$Before, [string]$What) {
    $failed = $failures.Count
    Invoke-Element Dashboard
    Wait-Text Situation 'is ready$|^The desktop was closed$' 60
    Assert-That 'the button says so' ((Get-Text MainAction) -eq 'Resume previous session')
    Invoke-Element MainAction
    Wait-Text Situation 'The desktop is open' 180
    # After a restart of the phone, Android itself puts windows of earlier desktops onto the new one. The application minimizes those.
    Assert-Soon $What {
        $script:now = Format-Layout (Get-Layout (Get-Desktop).Id)
        $expected = $Before -split '; '; $found = $script:now -split '; '
        $others = @(Compare-Object $expected $found | Where-Object { $_.SideIndicator -eq '<=' -or $_.InputObject -notlike '* minimized' })
        $others.Count -eq 0 -and (($found | Where-Object { $_ -notlike '* minimized' }) -join '; ') -eq (($expected | Where-Object { $_ -notlike '* minimized' }) -join '; ')
    } 60
    "before: $Before"; "now:    $script:now"; "the application says: $(Get-Text SituationText)"
    Assert-Soon 'its windows can be seen' { -not (Test-Color 0.5 0.3 { param($c) $c.R -gt 180 -and $c.G -lt 60 -and $c.B -lt 60 }) } 20
    # The window that covers the desktop leaves the status bar free, and that is transparent.
    Assert-Soon 'and the wallpaper lies behind them' { Test-Color 0.5 0.012 { param($c) $c.R -gt 180 -and $c.G -lt 60 -and $c.B -lt 60 } } 20
    Write-Layers
    if ($failures.Count -gt $failed) { Write-Desks }
    # Exactly the picture that was chosen, by its checksum: the one the phone keeps, and the one the application shows now.
    $kept = (Invoke-Phone "grep -o '\`"wallpaper\`":\`"[0-9a-f]*' /data/user_de/0/com.android.shell/files/pixeldesktopbridge/default/session.json") -replace '.*"'
    $shown = (Get-ChildItem "$env:LOCALAPPDATA\PixelDesktopBridge" -Recurse -Filter 'wallpaper*' -File | Get-FileHash).Hash
    Assert-That "with its wallpaper ($kept)" ($kept.Length -eq 64 -and $kept -eq $script:wallpaper -and $shown -eq $kept)
    Start-Sleep 3; [void](Show-Desktop); Save-Screen "session-$($What -replace '[^a-z]+', '-')"
}

function Test-Fullscreen {
    $left, $top, $width, $height = [Input32]::ClientArea((Show-Desktop))
    "$left,$top ${width}x$height" -eq '0,0 1920x1080'
}

# Without these, the app for contacts asks for them in a window of its own.
function Grant-Contacts {
    foreach ($permission in 'READ_CONTACTS', 'WRITE_CONTACTS', 'GET_ACCOUNTS', 'READ_PHONE_STATE', 'READ_PHONE_NUMBERS', 'CALL_PHONE', 'POST_NOTIFICATIONS') {
        [void](Invoke-Phone "pm grant com.google.android.contacts android.permission.$permission")
    }
}

# Opens a form with text fields on the desktop and types into it.
function Write-ToPhone([string]$Word) {
    Grant-Contacts
    # Now and then Android's own app for contacts crashes in the emulator while it opens. Then the form is opened once more, as a person would.
    $script:formOpened = [datetime]::MinValue
    $field = Wait-Phone 'opening a form' {
        if (((Get-Date) - $script:formOpened).TotalSeconds -gt 60 -and -not (Get-PhoneWindow contacts (Get-Desktop).Id)) {
            if ($script:formOpened -ne [datetime]::MinValue) { Write-Host 'the form is gone, opening it again:'; Invoke-Phone 'dumpsys dropbox --print system_app_crash | head -20' | Out-Host }
            [void](Invoke-Phone "am start --display $((Get-Desktop).Id) -a android.intent.action.INSERT -t vnd.android.cursor.dir/contact")
            $script:formOpened = Get-Date
        }
        Close-NotResponding; Find-OnPhone -Class 'android.widget.EditText'
    } 180
    $x, $y = ConvertTo-Screen $field.X $field.Y
    Send-Click $x $y; Start-Sleep 5
    # If letters are doubled or swapped, this tells where: what has arrived at the phone's kernel, and how often Android did not wait
    # any longer for its on-screen keyboard. It does so after 2.5 seconds, and then the letters overtake each other.
    $log = '/data/local/tmp/keys.log'
    [void](Invoke-Phone "nohup setsid timeout 20 getevent -lt > $log 2>/dev/null < /dev/null &"); Start-Sleep 1
    Send-Text $Word; Start-Sleep 2
    '::group::keys that the phone has received' | Out-Host; Invoke-Phone "grep EV_KEY $log | head -40; rm $log" | Out-Host
    "given up waiting for the on-screen keyboard: $(Invoke-Phone "logcat -d | grep -c 'Timeout waiting for IME'") times" | Out-Host; '::endgroup::' | Out-Host
}

Write-Title 'install and start'
$folder = Install-App
$script:Adb = "$folder\scrcpy\adb.exe"
$env:PDB_ALLOW_EMULATOR = '1'
$app = Start-Process "$folder\PixelDesktopBridge.exe" -PassThru
try {
    Write-Title 'prepare the phone'
    Wait-Text Situation '^Prepare ' 400 # Until then the phone is still starting, which takes an emulator without a graphics card minutes.
    Save-Screen prepare
    Wait-Settled
    Invoke-Element MainAction
    Invoke-Element 'Prepare and restart' -Name
    Wait-Text Situation 'is restarting' 30
    Wait-Text Situation 'is ready$' 400
    Assert-That 'the developer option for floating windows is on' ((Invoke-Phone 'settings get global enable_freeform_support') -eq '1')
    Save-Screen ready
    Wait-Settled

    Test-Part 'the hardware test, with this script as the person' {
        Invoke-Element Diagnostics
        Invoke-Element TestStart
        Complete-HardwareTest
        foreach ($id in [char[]]'ABCDEFGHIJ') {
            $result = Get-Text "Result $id"
            # The connection of an emulator is no USB cable, its bootloader is none, and nobody has touched this computer's keyboard.
            $expected = if ("$id" -in 'A', 'D', 'I') { 'not tested' } else { 'passed' }
            Assert-That "$id is '$result', expected '$expected'" ($result -eq $expected)
        }
        Assert-That 'the sound for the computer is not quiet' ((Invoke-Phone 'dumpsys audio | grep -m 1 -A 9 "^- STREAM_MUSIC:"') -match 'remote_submix\): 15')
        '::group::the phone''s screen from the moment before the connection was cut until after the desktop was closed'; Get-PanelLog; '::endgroup::'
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

    Test-Part 'shortcuts, pressed while the desktop has the keyboard' {
        Open-Desktop
        [void](Invoke-Phone "am start --display $((Get-Desktop).Id) -a android.settings.SETTINGS")
        $first = Get-Desktop; "desktop: $($first.Width)x$($first.Height), $($first.Density) dpi"
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F9
        Assert-Soon 'Ctrl+Shift+F9 switches the phone''s screen off' { (Get-PanelPower) -eq 'Off' }
        Start-Sleep 3; Send-Keys Ctrl+Shift+F9
        Assert-Soon 'and on again' { (Get-PanelPower) -eq 'On' }
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F11
        Assert-Soon 'Ctrl+Shift+F11 makes the desktop fill the screen' { Test-Fullscreen }
        Assert-Soon 'and Android follows the new size' { $now = Get-Desktop; "$($now.Width)x$($now.Height)" -eq '1920x1080' }
        Assert-Picture 'the picture fills it as well'
        Start-Sleep 5; Save-Screen fullscreen
        Send-Keys Ctrl+Shift+F11
        Assert-Soon 'and back' { -not (Test-Fullscreen) }

        # Somebody who maximizes the window does not want to see the taskbar of Windows.
        $window = $Automation::FromHandle((Show-Desktop))
        $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized')
        Assert-Soon 'maximizing makes the desktop fill the screen as well' { Test-Fullscreen }
        Assert-Soon 'and Android follows' { $now = Get-Desktop; "$($now.Width)x$($now.Height)" -eq '1920x1080' }
        Save-Screen maximized
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F11
        Assert-Soon 'and back' { -not (Test-Fullscreen) }
        Start-Sleep 3; Assert-That 'where it stays' (-not (Test-Fullscreen))
        # A size that arrives late from the phone would undo the next change.
        Assert-Soon 'and Android has its former size' { $now = Get-Desktop; $now.Width -eq $first.Width -and $now.Height -eq $first.Height } 30

        # For three seconds after a picture of a new size has arrived, the client keeps a change of the window to that size to itself. So the window
        # gets the other size right after such a picture, and comes back.
        $small = "$($first.Width)x$($first.Height)"
        foreach ($case in @{ What = 'a window'; Size = $small; Other = '1920x1080' }, @{ What = 'the full screen'; Size = '1920x1080'; Other = $small }) {
            Send-Keys Ctrl+Shift+F11
            Assert-Soon "from $($case.What) to $($case.Other)" { $now = Get-Desktop; "$($now.Width)x$($now.Height)" -eq $case.Other } 30
            Start-Sleep 5; $pictures = Get-LogCount "Texture: $($case.Size)$"; $repairs = Get-LogCount 'although its window has another size'
            Send-Keys Ctrl+Shift+F11
            $begin = Get-Date; while ((Get-LogCount "Texture: $($case.Size)$") -eq $pictures -and ((Get-Date) - $begin).TotalSeconds -lt 15) { Start-Sleep -Milliseconds 50 }
            $picture = Get-Date; "the picture came after $([int]($picture - $begin).TotalMilliseconds) ms"
            Send-Keys Ctrl+Shift+F11; Start-Sleep -Milliseconds 700; Send-Keys Ctrl+Shift+F11
            "there and back within $([int]((Get-Date) - $picture).TotalMilliseconds) ms"; Start-Sleep 4
            Assert-Soon "the desktop keeps to $($case.What) that changes quickly" { $now = Get-Desktop; "$($now.Width)x$($now.Height)" -eq $case.Size } 30
            "told the phone again: $((Get-LogCount 'although its window has another size') - $repairs) times"
            if ($case.Size -eq $small) { Send-Keys Ctrl+Shift+F11; Assert-Soon 'the full screen again' { (Get-Desktop).Width -eq 1920 } 30; Start-Sleep 4 }
        }
        Start-Sleep 4; Send-Keys Ctrl+Shift+F11
        Assert-Soon 'and a window at the end' { -not (Test-Fullscreen) -and (Get-Desktop).Width -eq $first.Width } 30

        # In a small window the desktop stays one, with smaller things on it, and grows again with the window.
        $size = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
        $before = $window.Current.BoundingRectangle
        $size.Resize(900, 560)
        "the window after 0 to 6 s: $((0..12 | ForEach-Object { $now = $window.Current.BoundingRectangle; "$($now.Width)x$($now.Height)"; Start-Sleep -Milliseconds 500 } | Get-Unique) -join ', ')"
        Assert-Soon 'a small window makes everything smaller' { $now = Get-Desktop; $now.Width -lt 910 -and $now.Density -eq [Math]::Floor($now.Height * 160 / 600) } 30
        Start-Sleep 5; Save-Screen small; $now = Get-Desktop; "desktop: $($now.Width)x$($now.Height), $($now.Density) dpi"
        Assert-That 'the taskbar is there' ((Invoke-Phone "dumpsys window windows | grep -A 1 ' Taskbar}'") -match "mDisplayId=$($now.Id)\b")
        $size.Resize($before.Width, $before.Height)
        Assert-Soon 'and a large one everything as large as before' { (Get-Desktop).Density -eq $first.Density } 30
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F10
        Assert-Soon 'Ctrl+Shift+F10 shows the application' { [Input32]::GetForegroundWindow() -eq (Get-AppWindow).Current.NativeWindowHandle }
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12
        Invoke-Element Dashboard
        Wait-Text Situation 'is ready$' 60
        Assert-Soon 'Ctrl+Shift+F12 has closed the desktop' { -not (Get-Desktop) }
    }

    Test-Part 'an app that opens without a window, and the phone''s power button' {
        Invoke-Element Dashboard
        Wait-Text Situation 'is ready$' 60
        $settings = Get-PhoneSettings; "before: $settings"
        Start-PowerButton
        Open-Desktop
        $desktop = Get-Desktop
        "during: $(Get-PhoneSettings)"
        [void](Invoke-Phone "am force-stop com.android.settings; am start --display $($desktop.Id) --windowingMode 1 -a android.settings.SETTINGS")
        Assert-Soon 'an app that opens in fullscreen gets a window' { (Get-PhoneWindow settings $desktop.Id | Select-Object -First 1).Mode -eq 'FREEFORM' } 60
        Start-Sleep 4; Save-Screen window
        $moved = Move-PhoneWindow settings 70 50
        Assert-That "which can be moved ($($moved.From) -> $($moved.To))" $moved.HasMoved

        [void](Invoke-Phone "dumpsys activity service SystemUIService WMShell desktopmode moveTaskOutOfDesk $((Get-PhoneWindow settings $desktop.Id | Select-Object -First 1).Task)")
        Start-Sleep 5; "chosen by a person: $((Get-PhoneWindow settings $desktop.Id | Select-Object -First 1).Mode)"
        Invoke-Element Desktop; Invoke-Element PutIntoWindows
        Assert-Soon 'the button puts apps into windows' { (Get-PhoneWindow settings $desktop.Id | Select-Object -First 1).Mode -eq 'FREEFORM' } 30

        Push-PowerButton
        Assert-Soon 'the power button switches the phone''s screen off' { (Get-PanelPower) -eq 'Off' }
        Start-Sleep 6; [void](Show-Desktop); Save-Screen power-button
        Assert-That 'the desktop still has its taskbar' ((Test-Taskbar) -and (Test-Picture))
        Assert-That 'and the phone is not asleep' ((Invoke-Phone 'dumpsys power | grep -m 1 mWakefulness=') -match 'Awake')
        $moved = Move-PhoneWindow settings -40 30
        Assert-That "windows can be moved in the dark ($($moved.From) -> $($moved.To))" $moved.HasMoved
        Push-PowerButton
        Assert-Soon 'the power button switches it on again' { (Get-PanelPower) -eq 'On' }
        Assert-That 'the desktop is the same' ((Get-Desktop).Id -eq $desktop.Id)

        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12
        Invoke-Element Dashboard
        Wait-Text Situation 'is ready$' 60
        Assert-Soon 'the phone has its own settings again' { (Get-PhoneSettings) -eq $settings } 15
        Assert-That 'nobody listens to its power button any more' (-not (Invoke-Phone "pgrep -f '^dd bs=24'"))
        Push-PowerButton
        Assert-Soon 'which puts the phone to sleep, as usual' { (Get-PanelPower) -ne 'On' }
        Push-PowerButton
        Assert-Soon 'and wakes it' { (Get-PanelPower) -eq 'On' }
        [void](Invoke-Phone 'wm dismiss-keyguard')
    }

    Test-Part 'another resolution for the open desktop' {
        Open-Desktop
        $first = Get-Desktop
        [void](Invoke-Phone "am start --display $($first.Id) -a android.settings.SETTINGS")
        Invoke-Element Settings; Start-Sleep 1
        Set-Choice Resolution '1280 × 720'
        Assert-Soon 'the desktop has 1280 x 720 pixels' { $now = Get-Desktop; "$($now.Width)x$($now.Height)" -eq '1280x720' } 60
        Assert-Soon 'the app that was open is on it' { Get-PhoneWindow settings (Get-Desktop).Id } 30
        Assert-Picture 'with a picture'
        Invoke-Element Desktop; [void](Show-Desktop); Save-Screen resolution
        $page = Get-AllText; '::group::page Desktop'; $page; '::endgroup::'
        # This computer cannot play sound. The application has to cope with that and to say so.
        Assert-That 'the page says that Windows has no sound output' ("$page" -match 'no working sound output')
        Invoke-Element Settings; Start-Sleep 1
        Set-Choice Resolution 'Match the window (sharpest)'
        Set-Choice Scale '150 %'
        Assert-Soon 'the desktop matches its window again' { $now = Get-Desktop; $now -and "$($now.Width)x$($now.Height)" -ne '1280x720' } 60
        Assert-Soon 'and everything is larger' { (Get-Desktop).Density -eq 240 } 30
        # Only an open desktop can change its scale. One that is still opening starts again.
        Assert-Soon 'the app is on this one as well' { Get-PhoneWindow settings (Get-Desktop).Id } 60
        Assert-Picture 'with a picture'; Start-Sleep 10
        $large = Get-Desktop
        Set-Choice Scale Automatic
        Assert-Soon 'the scale follows Windows again' { (Get-Desktop).Density -eq $first.Density } 30
        $same = Get-Desktop; Assert-That 'which took no new desktop' ($same.Id -eq $large.Id)
        Set-Choice 'Pictures per second' '30 per second'
        [void](Wait-Element ApplySettings); Save-Screen settings
        Invoke-Element ApplySettings
        Assert-Soon 'another frame rate takes a new desktop, after a click on Apply now' { $now = Get-Desktop; $now -and $now.Id -ne $same.Id } 60
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12; Start-Sleep 5
    }

    Test-Part 'a wallpaper of its own for the desktop' {
        Invoke-Element Dashboard
        Wait-Text Situation 'is ready$' 60
        Add-PhonePicture red.png Red
        $phone = Get-PhoneWallpaper; "the phone's: $phone"
        Open-Desktop -New # without the windows of the last one, which would cover it
        Assert-Soon 'the desktop shows the picture that comes with the application' { Test-Color 0.5 0.3 { param($c) $c.B -gt $c.R + 25 } } 30
        $desktop = Get-Desktop
        Save-Screen wallpaper-original

        Invoke-Element Wallpaper; Invoke-Element ShowPictures
        $picture = Wait-Phone 'showing the pictures of the phone' { Find-Control 'red.png' ([System.Windows.Automation.ControlType]::ListItem) } 60
        [void](Show-App); $picture.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView(); Start-Sleep 3
        Save-Screen wallpaper-page
        $place = $picture.Current.BoundingRectangle; Send-Click ($place.X + $place.Width / 2) ($place.Y + $place.Height / 2)
        $isRed = { param($c) $c.R -gt 180 -and $c.G -lt 60 -and $c.B -lt 60 }
        Assert-Soon 'a picture of the phone becomes the wallpaper of the desktop' { Test-Color 0.5 0.3 $isRed } 40
        Save-Screen wallpaper-chosen
        Assert-That 'while the desktop stays the same' ((Get-Desktop).Id -eq $desktop.Id)
        Assert-That 'the phone keeps its own wallpaper' ((Get-PhoneWallpaper) -eq $phone)

        # Once more after a restart, and the other way round: the original one again.
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12; Start-Sleep 6
        Stop-Process -Id $app.Id -Force; Start-Sleep 3
        $script:app = Start-Process "$folder\PixelDesktopBridge.exe" -PassThru
        Wait-Text Situation 'is ready$' 60
        Open-Desktop -New
        Assert-Soon 'it is still there after the application was started again' { Test-Color 0.5 0.3 $isRed } 40
        Invoke-Element Wallpaper; Invoke-Element ResetWallpaper
        Assert-Soon 'and can be reset' { Test-Color 0.5 0.3 { param($c) $c.B -gt $c.R + 25 } } 40
        Assert-That 'the phone still has its own' ((Get-PhoneWallpaper) -eq $phone)
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12; Start-Sleep 5
    }

    # The way of a person: arrange a desktop, stop it, take everything away, and expect it back. Letters as in docs/HARDWARE_TESTS.md.
    Test-Part 'a desktop that comes back' {
        $file = '/data/user_de/0/com.android.shell/files/pixeldesktopbridge/default/session.json'
        Invoke-Element Dashboard
        Wait-Text Situation 'is ready$|^The desktop was closed$' 60
        Grant-Contacts
        Open-Desktop -New
        Assert-Picture 'a new desktop'
        $desktop = Get-Desktop
        Assert-That 'which is empty' (-not (Get-Layout $desktop.Id))

        # A and B: three apps, each at a place of its own.
        $files = '-a android.intent.action.VIEW -t vnd.android.document/root -d content://com.android.providers.downloads.documents/root/downloads'
        foreach ($intent in '-a android.settings.SETTINGS', $files, '-a android.intent.action.MAIN -c android.intent.category.APP_CONTACTS') {
            Invoke-Phone "am start --display $($desktop.Id) $intent"; Start-Sleep 7
        }
        "opened: $(Format-Layout (Get-Layout $desktop.Id))"
        $moved = Move-PhoneWindow contacts -90 60; Assert-That "a window is moved ($($moved.From) -> $($moved.To))" $moved.HasMoved
        # D and C: the one that is now on top is maximized, the next one minimized. The first keeps its place.
        $isMaximized = { (Get-Layout $desktop.Id | Where-Object App -like '*contacts*').Place -match "^0,\d+,$($desktop.Width)," }
        Push-TitleButton contacts 89; Start-Sleep 5
        if (-not (& $isMaximized)) { 'the first click did nothing, clicking again'; Save-Screen session-maximize; Push-TitleButton contacts 89 }
        Assert-Soon 'one is maximized' $isMaximized
        Invoke-Phone "am start --display $($desktop.Id) $files"; Start-Sleep 5
        "opened: $(Format-Layout (Get-Layout $desktop.Id))"
        if (-not (Get-Layout $desktop.Id | Where-Object App -like '*documentsui*')) {
            Invoke-Phone "logcat -d | grep -E 'documentsui' | grep -E 'START u0|launch blocked|Abort|LaunchParams|desktopmode' | cut -c1-400 | tail -20"
        }
        Push-TitleButton documentsui 146
        $isMinimized = { [bool](Get-Layout $desktop.Id | Where-Object { $_.App -like '*documentsui*' -and $_.IsMinimized }) }
        Start-Sleep 5
        if (-not (& $isMinimized)) { 'the first click did nothing, clicking again'; Save-Screen session-minimize; Push-TitleButton documentsui 146 }
        Assert-Soon 'and one minimized' $isMinimized
        # E
        Invoke-Element Wallpaper; Invoke-Element ShowPictures
        $picture = Wait-Phone 'showing the pictures of the phone' { Find-Control 'red.png' ([System.Windows.Automation.ControlType]::ListItem) } 60
        [void](Show-App); $picture.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView(); Start-Sleep 3
        $place = $picture.Current.BoundingRectangle; Send-Click ($place.X + $place.Width / 2) ($place.Y + $place.Height / 2)
        Start-Sleep 12; [void](Show-Desktop); Save-Screen session-before
        $before = Format-Layout (Get-Layout $desktop.Id); "arranged: $before"
        Assert-That 'the phone has saved it while it is open' ((Invoke-Phone "cat $file") -match '"minimized"|"Minimized"')

        # F and G. The end of the ADB server is what comes closest to a pulled cable here.
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12
        Invoke-Element Dashboard
        Wait-Text Situation '^The desktop was closed$|is ready$' 60
        $saved = Invoke-Phone "cat $file"; "saved on the phone: $saved"
        $script:wallpaper = ("$saved" | ConvertFrom-Json).wallpaper
        Assert-That 'only the shell of the phone can read the file' ((Invoke-Phone "stat -c '%a %U' $file") -eq '600 shell')
        [void](& $Adb kill-server); Start-Sleep 3

        # H to J.
        Wait-Text Situation 'is ready$' 90
        Assert-That 'the application offers it' ((Get-Text SituationText) -match 'saved on the phone')
        Save-Screen session-offer
        Resume-Desktop $before 'it comes back'

        # K: nothing of it is on this computer. The settings go as well, with the wallpaper that was chosen.
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12; Start-Sleep 6
        Stop-Process -Id $app.Id -Force; Start-Sleep 3
        Move-Item "$env:LOCALAPPDATA\PixelDesktopBridge" "$env:TEMP\settings-before"
        $script:app = Start-Process "$folder\PixelDesktopBridge.exe" -PassThru
        Wait-Text Situation 'is ready$' 90
        Resume-Desktop $before 'an application that knows nothing brings it back from the phone'

        # L
        foreach ($round in 1..[Math]::Max(1, [int]$env:PDB_RESTARTS)) {
            [void](Show-Desktop); Send-Keys Ctrl+Shift+F12; Start-Sleep 6
            # As with the power menu: Android stores what it knows about its windows. "adb reboot" would be like pulling out the battery.
            Invoke-Phone 'svc power reboot'
            Assert-Soon 'the phone goes down' { "$(& $Adb get-state 2>&1)" -ne 'device' } 120
            Start-Sleep 5
            Wait-Text Situation 'is ready$' 400
            Wait-Settled
            Resume-Desktop $before "it comes back after the phone was restarted$(if ($round -gt 1) { ", round $round" })"
        }

        # Without the window that covers all of it, the picture can be seen beside the others.
        Push-TitleButton contacts 146; Start-Sleep 4
        $x, $y = Find-FreePlace; "beside the windows: $x, $y"
        Assert-Soon 'and shows the wallpaper that was chosen' { Test-Color $x $y { param($c) $c.R -gt 180 -and $c.G -lt 60 -and $c.B -lt 60 } } 20
        Save-Screen session-wallpaper

        # A new one leaves the saved one alone until there is something on it.
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12
        Invoke-Element Dashboard
        Wait-Text Situation '^The desktop was closed$|is ready$' 60
        Invoke-Element StartNew
        Wait-Text Situation 'The desktop is open' 120; Start-Sleep 8
        Assert-That 'a new session is empty' (-not (Get-Layout (Get-Desktop).Id))
        Assert-That 'and the saved one still there' ((Invoke-Phone "cat $file") -match 'contacts')
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12; Start-Sleep 6
        Invoke-Element Diagnostics; Invoke-Element ForgetDesktop; Start-Sleep 2; Invoke-Element PrimaryButton # "Delete"
        Assert-Soon 'the saved desktop can be deleted' { -not (Invoke-Phone "ls $file 2>/dev/null") }
    }

    # Types the PIN into the window with the phone's lock screen.
    function Unlock-FromHere {
        Invoke-Element MainAction
        $lockScreen = Wait-Phone 'showing the lock screen' { Get-Process scrcpy -ErrorAction SilentlyContinue | Where-Object MainWindowTitle -eq 'Phone screen' } 60
        Start-Sleep 5; Send-Keys Alt; [void][Input32]::SetForegroundWindow($lockScreen.MainWindowHandle); Start-Sleep 1; Save-Screen lock-screen
        $left, $top, $width, $height = [Input32]::ClientArea($lockScreen.MainWindowHandle)
        Send-Drag ($left + $width / 2) ($top + $height * 0.8) ($left + $width / 2) ($top + $height * 0.2) 10
        Start-Sleep 3; Save-Screen pin
        Send-Text '2468'; Send-Keys Enter
    }

    Test-Part 'a locked phone' {
        Invoke-Element Dashboard
        Wait-Text Situation 'is ready$' 60
        [void](Invoke-Phone 'locksettings set-pin 2468'); [void](Invoke-Phone 'input keyevent 223'); Start-Sleep 3
        Invoke-Element MainAction
        Wait-Text Situation '^Unlock ' 60
        Save-Screen locked
        $countCrashes = { [int](Invoke-Phone 'dumpsys dropbox --print system_app_crash | grep -c "^Process: com.android.systemui"') }
        $crashes = & $countCrashes
        Unlock-FromHere
        try { Wait-Text Situation 'The desktop is open' 60 }
        catch {
            # If Android's own interface has crashed in the meantime, the phone is locked again. Then a person has to unlock it again, and nothing else excuses this.
            if ((& $countCrashes) -le $crashes -or (Get-Text Situation) -notmatch '^Unlock ') { throw }
            'Android''s own interface has crashed and locked the phone again:'
            Invoke-Phone 'dumpsys dropbox --print system_app_crash | grep -A12 "^Process: com.android.systemui" | tail -14'
            Save-Screen locked-again
            Unlock-FromHere
            Wait-Text Situation 'The desktop is open' 60
        }
        Assert-Soon 'the window with the lock screen has closed by itself' { -not (Get-Process scrcpy | Where-Object MainWindowTitle -eq 'Phone screen') }
        [void](Invoke-Phone 'locksettings clear --old 2468')
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12; Start-Sleep 5
    }

    Test-Part 'what the application needs, and whether that grows' {
        Invoke-Element Dashboard
        Wait-Text Situation 'is ready$' 60
        [void](Measure-App 'without a desktop')
        foreach ($round in 1..6) {
            $begin = Get-Date
            [void](Open-Desktop); "round ${round}: open after $([Math]::Round(((Get-Date) - $begin).TotalSeconds, 1)) s"
            if ($round -eq 1) { [void](Measure-App 'with a desktop' 30) }
            [void](Show-Desktop); Send-Keys Ctrl+Shift+F12
            [void](Wait-Text Situation '^The desktop was closed$|is ready$' 60)
            if ($round -eq 2) { $early = Measure-App 'after 2 desktops' }
        }
        $late = Measure-App 'after 6 desktops'
        Assert-That "memory does not grow with every desktop ($($early.Memory) -> $($late.Memory) MB)" ($late.Memory - $early.Memory -lt 40)
        Assert-That "neither do handles ($($early.Handles) -> $($late.Handles))" ($late.Handles - $early.Handles -lt 100)
        Assert-That "nor threads ($($early.Threads) -> $($late.Threads))" ($late.Threads - $early.Threads -lt 10)
    }

    Test-Part 'the application crashes while the desktop is open and the phone''s screen is off' {
        Invoke-Element Dashboard
        # As if the cable had been pulled in an earlier session at the moment a program was copied.
        [void](Invoke-Phone 'touch -d 2020-01-01T00:00:00 /data/local/tmp/pixeldesktopbridge-0000000000000000.jar')
        $settings = Get-PhoneSettings; "before: $settings"
        Open-Desktop
        Assert-Picture 'it shows a picture'
        Send-Keys Ctrl+Shift+F9
        Assert-Soon 'the phone''s screen is off' { (Get-PanelPower) -eq 'Off' }
        "during: $(Get-PhoneSettings)"
        Stop-Process -Id $app.Id -Force # Without a chance to do anything, as in a crash.
        Assert-Soon 'the window of the desktop is gone as well' { -not (Get-Process scrcpy -ErrorAction SilentlyContinue) }
        Assert-Soon 'the phone has switched its screen on by itself' { (Get-PanelPower) -eq 'On' } 45
        Assert-Soon 'the desktop is gone' { -not (Get-Desktop) } 30
        Assert-Soon 'the phone has its own settings again' { (Get-PhoneSettings) -eq $settings } 45
        "after:  $(Get-PhoneSettings)"
        "left on the phone: $((Invoke-Phone 'ls -la /data/local/tmp') -match 'pixeldesktopbridge|scrcpy')"
        Assert-Soon 'nothing of the session is left on the phone' { -not (Invoke-Phone 'ls /data/local/tmp' | Where-Object { $_ -match 'pixeldesktopbridge|scrcpy' }) } 30
        $script:app = Start-Process "$folder\PixelDesktopBridge.exe" -PassThru
        Wait-Text Situation 'is ready$' 60
        Open-Desktop
        Assert-Picture 'started again, it opens a desktop with a picture'
        [void](Show-Desktop); Send-Keys Ctrl+Shift+F12; Start-Sleep 5
    }

    Test-Part 'closing the application while the desktop is open and the phone''s screen is off' {
        Open-Desktop
        Assert-Picture 'it shows a picture'
        Send-Keys Ctrl+Shift+F9
        Assert-Soon 'the phone''s screen is off' { (Get-PanelPower) -eq 'Off' }
        [void]$app.CloseMainWindow()
        [void](Wait-Element 'Close both' -Name); Save-Screen closing
        Invoke-Element 'Close both' -Name
        Assert-That 'the application has closed' $app.WaitForExit(30000)
        "exit code $($app.ExitCode)"
        Assert-Soon 'the phone''s screen is on' { $power = Get-PanelPower; Write-Host "power mode: $power"; $power -eq 'On' } 10
        Assert-That 'the desktop is gone' (-not (Get-Desktop))
        "left on the phone: $((Invoke-Phone 'ls -la /data/local/tmp') -match 'pixeldesktopbridge|scrcpy')"
        Assert-That 'nothing of the session is left on the phone' (-not (Invoke-Phone 'ls /data/local/tmp' | Where-Object { $_ -match 'pixeldesktopbridge|scrcpy' }))
        Assert-That 'no scrcpy is left on this computer' (-not (Get-Process scrcpy -ErrorAction SilentlyContinue))
    }
}
catch { Write-Failure $_ }
finally {
    '::group::apps that did not answer in time, as Android has recorded it'
    Invoke-Phone 'for kind in system_server_crash system_server_anr system_app_crash SYSTEM_TOMBSTONE system_app_anr data_app_anr system_server_watchdog; do dumpsys dropbox --print $kind | grep -E "^20..-|^Process:|^Subject:|^Load:|^ +[0-9.]+% (TOTAL|[0-9]+/)" | cut -c1-200 | tail -60; done; uptime'
    'why apps have crashed:'; Invoke-Phone 'dumpsys dropbox --print system_app_crash | grep -E "^Process:|^[a-z]+[.][A-Za-z.]+(Exception|Error)|^Caused by|^[[:space:]]+at " | cut -c1-180 | awk "/^Process/ { n = 0 } n++ < 12" | tail -80'
    '::endgroup::'
    Show-AppLog 400
}

Write-Title 'result'
if ($failures.Count) { $failures; throw "$($failures.Count) checks have failed" }
'everything is as expected'
