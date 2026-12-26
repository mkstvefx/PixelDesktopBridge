# Asks the phone, or the emulator in its place, what Android itself knows. Dot-source this file after Screen.ps1 and Input.ps1.

$script:Adb = 'adb'
function Invoke-Phone([string]$Command) { & $Adb shell $Command 2>&1 | ForEach-Object { "$_".TrimEnd("`r") } }

# Every app window: display, task, windowing mode and place.
function Get-PhoneWindow([string]$App = '', [int]$Display = -1) {
    $on = $task = $mode = $null; $edges = @(0, 0, 0, 0); $seen = @{}
    foreach ($line in Invoke-Phone 'dumpsys activity containers') {
        if ($line -match 'Display (\d+) name=') { $on = [int]$Matches[1] }
        if ($line -match 'Task=(\d+)') {
            $task = $Matches[1]
            if ($line -match ' mode=(\w+)') { $mode = $Matches[1] }
            if ($line -match ' bounds=\[(-?\d+),(-?\d+)\]\[(-?\d+),(-?\d+)\]') { $edges = 1..4 | ForEach-Object { [int]$Matches[$_] } }
        }
        if ($line -match 'ActivityRecord\{\S+ u\d+ (\S+)' -and -not $seen[$task]) {
            $seen[$task] = $true
            $window = [pscustomobject]@{ App = $Matches[1]; Display = $on; Task = [int]$task; Mode = $mode; Left = $edges[0]; Top = $edges[1]; Right = $edges[2]; Bottom = $edges[3] }
            if ($window.App -like "*$App*" -and ($Display -lt 0 -or $window.Display -eq $Display)) { $window }
        }
    }
}

# The windows of the desktop from the topmost to the lowest, and whether each is minimized: Android keeps those below a root of their own.
# Read here from Android itself and not by the application, whose own reading is what this checks.
function Get-Layout([int]$Display) {
    $on = -1; $root = $null; $rootIndent = 0; $task = $null
    foreach ($line in Invoke-Phone 'dumpsys activity containers') {
        if ($line -match 'Display (\d+) name=') { $on = [int]$Matches[1]; $root = $task = $null; continue }
        if ($on -ne $Display) { continue }
        if ($line -match '^(\W*)Task=(\d+)(?:\(([^)]*)\))? type=(\S+) .* bounds=\[(-?\d+),(-?\d+)\]\[(-?\d+),(-?\d+)\]') {
            $found = $Matches
            if ($root -and $found[1].Length -le $rootIndent) { $root = $null }
            if ($found[3] -match '^(Minimized)?Desk') { $root = $found[3]; $rootIndent = $found[1].Length; $task = $null; continue }
            $task = $found
        }
        elseif ($task -and $line -match 'ActivityRecord\{\S+ u\d+ ([^/ ]+)/(\S+)') {
            if ($task[4] -eq 'standard' -and $Matches[2] -notmatch 'DesktopWallpaperActivity$') {
                [pscustomobject]@{ App = $Matches[1]; Task = [int]$task[2]; IsMinimized = "$root" -like 'Minimized*'; Place = "$($task[5]),$($task[6]),$($task[7]),$($task[8])" }
            }
            $task = $null
        }
    }
}

# One line for each window, to compare a desktop with an earlier one. Minimized windows have no order.
function Format-Layout($Windows) {
    $open = @($Windows | Where-Object { -not $_.IsMinimized } | ForEach-Object { "$($_.App) at $($_.Place)" })
    $minimized = @($Windows | Where-Object IsMinimized | ForEach-Object { "$($_.App) minimized" } | Sort-Object)
    ($open + $minimized) -join '; '
}

# Clicks a button in the title bar of the topmost window: 146 units from its right edge is minimize, 89 is maximize.
function Push-TitleButton([string]$App, [int]$FromRight) {
    $desktop = Get-Desktop; $scale = $desktop.Density / 160
    $window = Get-PhoneWindow $App $desktop.Id | Select-Object -First 1
    $x, $y = ConvertTo-Screen ($window.Right - $FromRight * $scale) ($window.Top + 22 * $scale)
    Send-Click $x $y
}

# The display of the desktop, as Android lists it.
function Get-Desktop {
    foreach ($line in Invoke-Phone 'cmd display get-displays') {
        if ($line -match 'id (\d+).*PixelDesktopBridge.*?real (\d+) x (\d+).*?density (\d+)') {
            return [pscustomobject]@{ Id = [int]$Matches[1]; Width = [int]$Matches[2]; Height = [int]$Matches[3]; Density = [int]$Matches[4] }
        }
    }
}

# What the hardware of the phone's own screen was told last: On, Off or Doze. The first display is the built-in one.
function Get-PanelPower { (Invoke-Phone "dumpsys SurfaceFlinger --displays | grep -m 1 -o 'powerMode=[A-Za-z]*'") -replace '.*=' }

# Keeps writing that down on the phone itself, while no computer can ask.
function Start-PanelLog([int]$Seconds) {
    $loop = "for i in `$(seq 1 $Seconds); do echo `$(date +%T) `$(dumpsys SurfaceFlinger --displays | grep -m 1 -o powerMode=[A-Za-z]*); sleep 1; done"
    [void](Invoke-Phone "nohup setsid sh -c '$loop' > /data/local/tmp/panel.log 2>&1 < /dev/null &")
}
function Get-PanelLog { Invoke-Phone 'cat /data/local/tmp/panel.log' }

# The middle of an element on any display, found by its text or its class. Null if there is none.
function Find-OnPhone([string]$Text, [string]$Class) {
    $file = '/data/local/tmp/ui.xml'
    [void](Invoke-Phone "uiautomator dump --windows $file")
    foreach ($node in ((Invoke-Phone "cat $file; rm $file") -join '') -split '(?=<node )') {
        $isIt = if ($Text) { $node -match " text=`"$([regex]::Escape($Text))`"" } else { $node -match " class=`"$([regex]::Escape($Class))`"" }
        if ($isIt -and $node -match 'bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"') {
            return [pscustomobject]@{ X = ([int]$Matches[1] + [int]$Matches[3]) / 2; Y = ([int]$Matches[2] + [int]$Matches[4]) / 2 }
        }
    }
}

# The button of the phone itself. Only root may press it, while the application has to work with the usual shell user. So a process
# waits for requests that belongs to root and not to adbd, which is started again in between.
function Start-PowerButton {
    [void](& $Adb root); Start-Sleep 4; [void](& $Adb wait-for-device)
    & $Adb push "$PSScriptRoot/../android/button.sh" /data/local/tmp/button.sh | Out-Host
    [void](Invoke-Phone 'setsid nohup sh /data/local/tmp/button.sh > /dev/null 2>&1 < /dev/null &'); Start-Sleep 1
    [void](& $Adb unroot); Start-Sleep 4; [void](& $Adb wait-for-device)
}
function Push-PowerButton { [void](Invoke-Phone 'touch /data/local/tmp/press') }

function Wait-Phone([string]$What, [scriptblock]$Condition, [int]$Seconds = 40) {
    $begin = Get-Date
    do {
        $found = & $Condition
        if ($found) { return $found }
        Start-Sleep -Milliseconds 700
    } while (((Get-Date) - $begin).TotalSeconds -lt $Seconds)
    throw "$What did not happen within $Seconds s"
}

# Waits until Android has started its apps in the background. Until then, an emulator with four cores has the work of twenty, and its
# apps do not answer. This only waits: whatever comes afterwards has to pass all the same.
function Wait-Settled([double]$Load = 3, [int]$Seconds = 420) {
    $begin = Get-Date
    do {
        $now = "$(Invoke-Phone 'cat /proc/loadavg')".Split(' ')[0]
        $value = if ($now -match '^[0-9.]+$') { [double]::Parse($now, [cultureinfo]::InvariantCulture) } else { 99 }
        if ($value -lt $Load) { break }
        Start-Sleep 5
    } while (((Get-Date) - $begin).TotalSeconds -lt $Seconds)
    Write-Host "the phone's load is $now after $([int]((Get-Date) - $begin).TotalSeconds) s"
}

# Brings the window with Android's desktop to the front.
function Show-Desktop {
    $window = Wait-Phone 'opening the window of the desktop' {
        Get-Process scrcpy -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1 -ExpandProperty MainWindowHandle
    }
    foreach ($i in 1..5) {
        if ([Input32]::GetForegroundWindow() -eq $window) { return $window }
        # Windows lets a program do this only right after somebody has pressed a key.
        Send-Keys Alt; [void][Input32]::SetForegroundWindow($window); Start-Sleep -Milliseconds 400
    }
    throw 'the desktop does not come to the front'
}

# Where a point of Android's desktop is on this computer's screen.
function ConvertTo-Screen([double]$X, [double]$Y) {
    $left, $top, $width, $height = [Input32]::ClientArea((Show-Desktop))
    $desktop = Get-Desktop
    [int]($left + $X * $width / $desktop.Width), [int]($top + $Y * $height / $desktop.Height)
}

# Whether the window of the desktop shows anything. Until the first picture arrives it is black.
function Test-Picture {
    $left, $top, $width, $height = [Input32]::ClientArea((Show-Desktop))
    $shot = [System.Drawing.Bitmap]::new($width, $height); $graphics = [System.Drawing.Graphics]::FromImage($shot)
    $graphics.CopyFromScreen($left, $top, 0, 0, $shot.Size)
    # The taskbar at the bottom is bright.
    $bright = 1..9 | Where-Object { $shot.GetPixel([int]($width * $_ / 10), $height - 6).GetBrightness() -gt 0.5 }
    $graphics.Dispose(); $shot.Dispose()
    @($bright).Count -ge 5
}

# Whether the picture has a certain colour somewhere. The place is a share of the window's size.
function Test-Color([double]$X, [double]$Y, [scriptblock]$Condition) {
    $left, $top, $width, $height = [Input32]::ClientArea((Show-Desktop))
    $shot = [System.Drawing.Bitmap]::new(1, 1); $graphics = [System.Drawing.Graphics]::FromImage($shot)
    $graphics.CopyFromScreen([int]($left + $X * $width), [int]($top + $Y * $height), 0, 0, $shot.Size)
    $color = $shot.GetPixel(0, 0); $graphics.Dispose(); $shot.Dispose()
    $script:lastColor = "$($color.R) $($color.G) $($color.B)"
    [bool](& $Condition $color)
}

# A place on the desktop where no window is, nor its shadow, as fractions of the desktop's size. Leaves out the status bar and the taskbar.
function Find-FreePlace {
    $desktop = Get-Desktop
    $places = @(Get-Layout $desktop.Id | Where-Object { -not $_.IsMinimized } | ForEach-Object { , [int[]]($_.Place -split ',') })
    foreach ($x in 0.01, 0.99, 0.04, 0.96, 0.1, 0.9, 0.3, 0.5, 0.7) {
        foreach ($y in 0.5, 0.15, 0.85) {
            $left = $x * $desktop.Width; $top = $y * $desktop.Height
            if (-not ($places | Where-Object { $left -gt $_[0] - 12 -and $left -lt $_[2] + 12 -and $top -gt $_[1] - 12 -and $top -lt $_[3] + 12 })) { return $x, $y }
        }
    }
    throw 'The windows cover all of the desktop.'
}

# Puts a picture of one colour into the phone's gallery, as if it had been taken with the camera.
function Add-PhonePicture([string]$Name, [string]$Color) {
    $bitmap = [System.Drawing.Bitmap]::new(2400, 1600); $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.Clear([System.Drawing.Color]::FromName($Color)); $graphics.Dispose()
    $bitmap.Save("$env:TEMP\$Name", [System.Drawing.Imaging.ImageFormat]::Png); $bitmap.Dispose()
    [void](Invoke-Phone 'mkdir -p /sdcard/DCIM/Camera'); [void](& $Adb push "$env:TEMP\$Name" "/sdcard/DCIM/Camera/$Name" 2>&1)
    [void](Invoke-Phone 'content call --uri content://media --method scan_volume --arg external_primary'); Start-Sleep 2
}

# Everything that changes with the wallpaper of the phone.
function Get-PhoneWallpaper { (Invoke-Phone 'dumpsys wallpaper | grep -E "mId=|: id=|mWallpaperComponent|mCropHint|name=" | sort -u') -join ' ' }

# If the taskbar is missing: what Android and its launcher, which draws it, say about that.
function Test-Taskbar {
    $desktop = Get-Desktop
    [bool]($desktop -and ((Invoke-Phone 'dumpsys window windows') -join "`n") -match "Window #\d+ Window\{[^\n]* Taskbar\}:\r?\n\s*mDisplayId=$($desktop.Id)\s")
}

# The same from another side: the desktop as the phone itself sees it, without any video, and through a second client.
function Write-OtherViews([string]$Name) {
    $desktop = Get-Desktop
    "the phone's clock: $(Invoke-Phone 'date +%T; uptime'); this computer's: $(Get-Date -Format HH:mm:ss)" | Out-Host
    $displays = Invoke-Phone 'dumpsys SurfaceFlinger --displays; dumpsys SurfaceFlinger --display-id' | Where-Object { $_ -match '^\s*(Virtual )?Display \d+' }
    $displays | Out-Host
    $id = $displays | Where-Object { $_ -match 'virtual|PixelDesktopBridge' } | ForEach-Object { if ($_ -match 'Display (\d+)') { $Matches[1] } } | Select-Object -First 1
    if ($id) {
        Invoke-Phone "screencap -p -d $id /data/local/tmp/view.png" | Out-Host
        & $Adb pull /data/local/tmp/view.png "$env:TEMP\view.png" 2>&1 | Out-Host; [void](Invoke-Phone 'rm -f /data/local/tmp/view.png')
        if ((Test-Path "$env:TEMP\view.png") -and (Get-Item "$env:TEMP\view.png").Length) {
            $view = [System.Drawing.Bitmap]::new("$env:TEMP\view.png"); Write-Image $view "$Name-phone" 900 | Out-Host; $view.Dispose(); Remove-Item "$env:TEMP\view.png"
        }
    }
    "the picture has a taskbar: $(Test-Picture)" | Out-Host
    $x, $y = ConvertTo-Screen ($desktop.Width / 2) ($desktop.Height / 2); Move-Pointer $x $y; Start-Sleep 1
    $x, $y = ConvertTo-Screen ($desktop.Width / 3) ($desktop.Height / 3); Move-Pointer $x $y; Start-Sleep 4
    "after the pointer has moved: $(Test-Picture)" | Out-Host
    Save-Screen "$Name-pointer" | Out-Host
    $scrcpy = Join-Path (Split-Path $Adb) 'scrcpy.exe'
    $env:SCRCPY_SERVER_PATH = Join-Path (Split-Path $Adb) 'pixeldesktopbridge-server'
    $second = Start-Process $scrcpy "--display-id=$($desktop.Id)", '--no-control', '--no-audio', '--no-cleanup', '--window-title=second', '--always-on-top', '--window-x=700', '--window-y=100', '--window-width=1100' -PassThru -WindowStyle Hidden -RedirectStandardOutput second.txt -RedirectStandardError second-errors.txt
    Start-Sleep 12; Save-Screen "$Name-second" | Out-Host
    Stop-Process -Id $second.Id -Force -ErrorAction SilentlyContinue; Get-Content second.txt, second-errors.txt | Out-Host; Start-Sleep 2
    "after a second client: $(Test-Picture)" | Out-Host
    [void](Invoke-Phone "am start --display $($desktop.Id) -a android.settings.SETTINGS"); Start-Sleep 10
    "after an app has opened: $(Test-Picture)" | Out-Host
    Save-Screen "$Name-app" | Out-Host
    [void](Invoke-Phone 'am force-stop com.android.settings')
}

function Write-Taskbar {
    '::group::why is there no taskbar?' | Out-Host
    Invoke-Phone "dumpsys window windows | grep -A3 -E 'Window #.*(Taskbar|Launcher)' | cut -c1-200 | head -40" | Out-Host
    Invoke-Phone "dumpsys window windows | grep -A32 -E 'Window #.* Taskbar}:' | cut -c1-240" | Out-Host
    Invoke-Phone "dumpsys activity service TouchInteractionService | grep -iE 'flag_|touchable|alpha|stash|visib' | cut -c1-260 | sort -u | head -120" | Out-Host
    Invoke-Phone "logcat -d | grep -iE 'taskbar|TouchInteractionService|SystemDecorations|FATAL|ANR in' | cut -c1-260 | tail -100" | Out-Host
    Invoke-Phone "dumpsys activity service TouchInteractionService | grep -iE 'taskbar|unlocked|display' | cut -c1-200 | head -60" | Out-Host
    Invoke-Phone "ps -A -o PID,ETIME,S,NAME | grep -E 'nexuslauncher|systemui'; cat /proc/loadavg; dumpsys activity processes | grep nexuslauncher | cut -c1-200 | head -8" | Out-Host
    Invoke-Phone "logcat -d -b main,system,crash,events | grep -E 'nexuslauncher|am_(kill|proc_died|crash|anr|low_memory)|lowmemorykiller' | cut -c1-240 | tail -100" | Out-Host
    '::endgroup::' | Out-Host
}

# On a computer this slow, Android sometimes says that an app isn't responding, in front of everything else. Clicks "Wait", as a
# person would.
function Close-NotResponding {
    $desktop = Get-Desktop
    if (-not $desktop -or -not (Invoke-Phone "dumpsys window windows | grep -A4 'Application Not Responding' | grep -E 'mDisplayId=$($desktop.Id)( |`$)'")) { return }
    $button = Find-OnPhone -Text 'Wait'
    if ($button) {
        Write-Host 'Android says that an app is not responding, clicking Wait'
        $x, $y = ConvertTo-Screen $button.X $button.Y; Send-Click $x $y; Start-Sleep 5
    }
}

# Takes a window by its title bar and moves it, with the mouse of this computer.
function Move-PhoneWindow([string]$App, [int]$ByX, [int]$ByY, [int]$Tries = 10) {
    $desktop = Get-Desktop
    $before = Get-PhoneWindow $App $desktop.Id | Select-Object -First 1
    $gripX = $before.Left + ($before.Right - $before.Left) * 0.4; $gripY = $before.Top + 21 * $desktop.Density / 160
    # An app that was just opened has a place before it has a picture, which on a slow computer takes a while. Until then there is
    # nothing to take hold of.
    foreach ($try in 1..$Tries) {
        Close-NotResponding
        $x, $y = ConvertTo-Screen $gripX $gripY
        $toX, $toY = ConvertTo-Screen ($gripX + $ByX) ($gripY + $ByY)
        Send-Drag $x $y $toX $toY
        Start-Sleep 3
        $after = Get-PhoneWindow $App $desktop.Id | Select-Object -First 1
        if ($after.Left -ne $before.Left -or $after.Top -ne $before.Top) { break }
        Write-Host "no window there yet, try $try"
    }
    if ($after.Left -eq $before.Left -and $after.Top -eq $before.Top) {
        '::group::what Android says about this window' | Out-Host
        Invoke-Phone 'dumpsys activity containers' | Where-Object { $_ -match 'Display \d+ name|Task=|ActivityRecord' } | ForEach-Object { $_.Substring(0, [Math]::Min(230, $_.Length)) } | Out-Host
        Invoke-Phone "dumpsys activity activities | grep -A60 -E 'Hist .*$App' | grep -E 'Hist|state=|mVisible|nowVisible|mLastReported.*isible|Drawn' | head -20" | Out-Host
        Invoke-Phone "dumpsys window windows | grep -A40 -E 'Window #.*$App' | grep -E 'Window #|isOnScreen|isVisible|mHasSurface|mDrawState|Frames' | cut -c1-200 | head -20" | Out-Host
        Invoke-Phone "logcat -d | grep -E '$App|DesktopTasksController|Transition|START u0' | cut -c1-300 | tail -150" | Out-Host
        '::endgroup::' | Out-Host
    }
    [pscustomobject]@{ App = $before.App; From = "$($before.Left),$($before.Top)"; To = "$($after.Left),$($after.Top)"; HasMoved = $before.Left -ne $after.Left -or $before.Top -ne $after.Top }
}
