# Drives PixelDesktopBridge like a person would, through the interface that Windows offers to screen readers.
# Dot-source this file.

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$script:Automation = [System.Windows.Automation.AutomationElement]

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
        if ($element -and -not $element.Current.IsOffscreen) { return $element }
        Start-Sleep -Milliseconds 200
    }
    throw "'$Id' did not appear within $Seconds s"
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

# All texts of the window from top to bottom, for the log.
function Get-AllText {
    $isText = [System.Windows.Automation.PropertyCondition]::new($Automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    (Get-AppWindow).FindAll([System.Windows.Automation.TreeScope]::Descendants, $isText) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }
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
