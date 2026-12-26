# Drives PixelDesktopBridge like a person would, through the interface that Windows offers to screen readers.
# Dot-source this file.

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$script:Automation = [System.Windows.Automation.AutomationElement]

# Runs what packaging/build.ps1 has built, without asking anything. Returns the exit code.
function Invoke-Setup {
    $setup = Get-ChildItem artifacts/release/*-setup.exe | Select-Object -First 1
    Write-Host "$($setup.Name): $([Math]::Round($setup.Length / 1MB, 1)) MB"
    (Start-Process $setup.FullName -PassThru -Wait -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/CURRENTUSER', "/LOG=$PWD\setup.log").ExitCode
}

# Installs the application. Returns the folder.
function Install-App {
    $code = Invoke-Setup
    if ($code -ne 0) { Get-Content setup.log -Tail 40 | Write-Host; throw "setup ended with $code" }
    $folder = "$env:LOCALAPPDATA\Programs\PixelDesktopBridge"
    $files = Get-ChildItem $folder -Recurse -File
    Write-Host "installed: $($files.Count) files, $([Math]::Round(($files | Measure-Object Length -Sum).Sum / 1MB)) MB"
    $folder
}

function Get-AppWindow([int]$Seconds = 60) {
    $end = (Get-Date).AddSeconds($Seconds)
    $isOurs = [System.Windows.Automation.PropertyCondition]::new($Automation::NameProperty, 'PixelDesktopBridge')
    while ((Get-Date) -lt $end) {
        $window = $Automation::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $isOurs)
        if ($window) { return $window }
        Start-Sleep -Milliseconds 300
    }
    throw "PixelDesktopBridge did not show its window within $Seconds s"
}

# Finds something in the window by its automation id or, with -Name, by its name. Null if it is not there.
function Find-Element([string]$Id, [switch]$Name) {
    $property = if ($Name) { $Automation::NameProperty } else { $Automation::AutomationIdProperty }
    (Get-AppWindow).FindFirst([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.PropertyCondition]::new($property, $Id))
}

function Wait-Element([string]$Id, [switch]$Name, [int]$Seconds = 15) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) {
        $element = Find-Element $Id -Name:$Name
        if ($element) { return $element }
        Start-Sleep -Milliseconds 200
    }
    throw "'$Id' did not appear within $Seconds s"
}

function Show-App {
    $window = (Get-AppWindow).Current.NativeWindowHandle
    foreach ($i in 1..5) {
        if ([Input32]::GetForegroundWindow() -eq $window) { return }
        Send-Keys Alt; [void][Input32]::SetForegroundWindow($window); Start-Sleep -Milliseconds 400
    }
    throw 'the application does not come to the front'
}

function Set-AppSize([int]$Width, [int]$Height) {
    (Get-AppWindow).GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern).Resize($Width, $Height)
    $size = (Get-AppWindow).Current.BoundingRectangle; "window: $($size.Width)x$($size.Height)"
}

# Opens one page after the other and takes a picture of each.
function Save-Pages([string]$Name) {
    foreach ($page in 'Dashboard', 'Desktop', 'Wallpaper', 'Settings', 'Diagnostics') {
        Invoke-Element $page
        Start-Sleep 2
        Save-Screen "$Name-$($page.ToLowerInvariant())"
    }
}

# Waits for a text in the window that contains something.
function Wait-AnyText([string]$Part, [int]$Seconds = 60) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) {
        $text = Get-AllText | Where-Object { $_.Contains($Part) } | Select-Object -First 1
        if ($text) { return $text }
        Start-Sleep -Milliseconds 300
    }
    throw "'$Part' did not appear within $Seconds s"
}

# Text of an element, or nothing if it is not there.
function Get-Text([string]$Id) { (Find-Element $Id).Current.Name }

function Wait-Text([string]$Id, [string]$Pattern, [int]$Seconds = 60) {
    $begin = Get-Date
    do {
        $text = Get-Text $Id
        if ($text -match $Pattern) { return "${Id}: '$text' after $([int]((Get-Date) - $begin).TotalSeconds) s" }
        Start-Sleep -Milliseconds 300
    } while (((Get-Date) - $begin).TotalSeconds -lt $Seconds)
    throw "'$Id' says '$text' and not '$Pattern' after $Seconds s"
}

function Invoke-Element([string]$Id, [switch]$Name) {
    $element = Wait-Element $Id -Name:$Name
    $pattern = $null
    if ($element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $pattern.Invoke() }
    elseif ($element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) { $pattern.Select() }
    else { throw "'$Id' can be neither pressed nor selected" }
}

# Finds a control of a certain type by its name, in the window or in a list that has opened over it. Null if it is not there.
function Find-Control([string]$Title, [System.Windows.Automation.ControlType]$Type) {
    $isOurs = [System.Windows.Automation.PropertyCondition]::new($Automation::ProcessIdProperty, (Get-AppWindow).Current.ProcessId)
    $isOfType = [System.Windows.Automation.PropertyCondition]::new($Automation::ControlTypeProperty, $Type)
    foreach ($window in $Automation::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $isOurs)) {
        $found = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $isOfType) | Where-Object { $_.Current.Name.Trim() -eq $Title } | Select-Object -First 1
        if ($found) { return $found }
    }
}

# Turns one of the switches on the settings page on or off.
function Set-Switch([string]$Title, [bool]$On) {
    $switch = (Find-Control $Title ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if (($switch.Current.ToggleState -eq 'On') -ne $On) { $switch.Toggle() }
}

function Test-Switch([string]$Title) {
    (Find-Control $Title ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On'
}

# Chooses an entry of one of the lists on the settings page.
function Set-Choice([string]$Title, [string]$Entry) {
    # Missing for a moment after another choice was made.
    foreach ($attempt in 1..50) {
        $list = Find-Control $Title ([System.Windows.Automation.ControlType]::ComboBox)
        if ($list) { break }
        Start-Sleep -Milliseconds 200
    }
    if (-not $list) { throw "there is no list '$Title'" }
    $list.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    foreach ($attempt in 1..20) {
        Start-Sleep -Milliseconds 200
        $item = Find-Control $Entry ([System.Windows.Automation.ControlType]::ListItem)
        if ($item) { $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); return }
    }
    throw "'$Title' does not offer '$Entry'"
}

# Confirms Windows' own dialog for saving files and moves the file to a path. The dialog ignores another name that comes from
# outside, so it is saved under the suggested one, in the folder for documents. UI Automation cannot press the button; a classic
# message can. Needs Input.ps1.
function Save-ToFile([string]$Path, [int]$Seconds = 60) {
    $documents = [Environment]::GetFolderPath('MyDocuments')
    $end = (Get-Date).AddSeconds($Seconds)
    do {
        Start-Sleep -Milliseconds 500
        foreach ($dialog in [Input32]::Dialogs()) {
            $save = [Input32]::Control($dialog, 'Button', 1)
            if ($save -ne [IntPtr]::Zero) { Start-Sleep 1; [Input32]::ClickButton($save); Start-Sleep 1 }
        }
        $file = Get-ChildItem $documents -Filter 'PixelDesktopBridge*' | Select-Object -First 1
        if ($file) { Start-Sleep 1; Write-Host "saved as $($file.Name)"; Move-Item $file.FullName $Path -Force; return }
    } while ((Get-Date) -lt $end)
    foreach ($dialog in [Input32]::Dialogs()) { "dialog ${dialog}: $([Input32]::Controls($dialog) -join ', ')" | Out-Host }
    throw 'the file was not saved'
}

# All texts of the window from top to bottom, for the log.
function Get-AllText {
    $isText = [System.Windows.Automation.PropertyCondition]::new($Automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    (Get-AppWindow).FindAll([System.Windows.Automation.TreeScope]::Descendants, $isText) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }
}

# How many lines of the application's log match.
function Get-LogCount([string]$Pattern) {
    $log = Get-ChildItem "$env:LOCALAPPDATA\PixelDesktopBridge\logs" | Sort-Object LastWriteTime | Select-Object -Last 1
    @(Select-String -LiteralPath $log.FullName -Pattern $Pattern).Count
}

# What the application wrote down, whatever happened to it.
function Show-AppLog([int]$Lines = 80) {
    '::group::log of PixelDesktopBridge'
    Get-ChildItem "$env:LOCALAPPDATA\PixelDesktopBridge\logs" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1 | Get-Content -Tail $Lines
    '::endgroup::'
    $crashes = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime', 'Application Error'; StartTime = (Get-Date).AddMinutes(-30) } -ErrorAction SilentlyContinue |
        Where-Object Message -match 'PixelDesktopBridge'
    if ($crashes) { '::group::crashes'; $crashes | Select-Object -First 3 | ForEach-Object { $_.Message.Substring(0, [Math]::Min(2500, $_.Message.Length)) }; '::endgroup::' }
}

# Starts the application under the debugger of the Windows SDK, which sees more than any log when it does not even get to its
# window: the messages of the user interface framework, with the line of the markup that it stumbles over.
function Show-Start([string]$Program, [int]$Seconds = 60) {
    $cdb = "${env:ProgramFiles(x86)}\Windows Kits\10\Debuggers\x64\cdb.exe"
    if (-not (Test-Path $cdb)) { 'the debugger is not installed'; return }
    '::group::start under the debugger'
    $debugger = Start-Process $cdb -PassThru -NoNewWindow -RedirectStandardOutput cdb.txt -ArgumentList '-g', '-G', '-c', '".lastevent; kc 40; q"', "`"$Program`""
    if (-not $debugger.WaitForExit($Seconds * 1000)) { Stop-Process -Id $debugger.Id; "stopped after $Seconds s" }
    Get-Content cdb.txt | Where-Object { $_ -notmatch '^ModLoad|^\s*$|Symbol|^\*' } | Select-Object -Last 120
    '::endgroup::'
}
