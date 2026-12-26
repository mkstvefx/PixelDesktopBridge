using System.Globalization;
using PixelDesktopBridge.Core.Adb;

namespace PixelDesktopBridge.Core.Phone;

/// <summary>
/// Every command that is run on the phone, apart from those of the guardian and of scrcpy. They consist of constants and
/// numbers only, and nothing that comes from outside gets into them.
/// </summary>
public sealed class PhoneShell(AdbClient adb)
{
    internal const string DeskTasksCommand = "dumpsys activity service SystemUIService WMShell | grep -E '^ *(Desk Roots:|children=)'";

    public async Task<PhoneDetails> GetDetailsAsync(string serial, CancellationToken cancellationToken = default)
    {
        ShellResult result = await adb.ShellAsync(serial, PhoneDetails.Command, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        PhoneDetails details = PhoneDetails.Parse(result.Output);
        return details.ApiLevel > 0
            ? details
            : throw new AdbException(AdbFailure.Protocol, "The phone did not report its Android version.");
    }

    public async Task<PhoneStatus> GetStatusAsync(string serial, CancellationToken cancellationToken = default)
    {
        ShellResult result = await adb.ShellAsync(serial, PhoneStatus.Command, cancellationToken: cancellationToken).ConfigureAwait(false);
        return PhoneStatus.Parse(result.Output);
    }

    /// <summary>
    /// Whether Android's launcher has put its taskbar on a display. It can be there and still be hidden, for example by an app in
    /// fullscreen.
    /// </summary>
    public async Task<bool> HasTaskbarAsync(string serial, int displayId, CancellationToken cancellationToken = default)
    {
        ShellResult result = await adb.ShellAsync(serial, "dumpsys window windows | grep -E '^ *(Window #|mDisplayId=)'", cancellationToken: cancellationToken).ConfigureAwait(false);
        bool isTaskbar = false;
        foreach (string line in PhoneText.Lines(result.Output))
        {
            string text = line.Trim();
            if (text.StartsWith("Window #", StringComparison.Ordinal))
            {
                isTaskbar = text.EndsWith(" Taskbar}:", StringComparison.Ordinal);
            }
            else if (isTaskbar && text.Split(' ')[0] == Invariant($"mDisplayId={displayId}"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Ends the Pixel's launcher, which draws the taskbar. Android starts it again at once, and it puts a taskbar on every desktop. The
    /// windows of other apps stay as they are.
    /// </summary>
    public Task RestartLauncherAsync(string serial, CancellationToken cancellationToken = default) =>
        adb.ShellAsync(serial, "am force-stop com.google.android.apps.nexuslauncher", cancellationToken: cancellationToken);

    /// <summary>
    /// Sets the volume of the sound that goes to a computer to its maximum, unless it has been set before. Android has a volume of
    /// its own for every output, and starts this one so low that it can hardly be heard. The volume of the phone's speaker stays as
    /// it is. Call this before the sound is taken over: Android ignores it for an output that is in use.
    /// </summary>
    /// <returns>Whether the volume was set.</returns>
    public async Task<bool> PrepareComputerVolumeAsync(string serial, CancellationToken cancellationToken = default)
    {
        ShellResult result = await adb.ShellAsync(serial, "dumpsys audio | sed -n '/^- STREAM_MUSIC:/,/^ *Devices:/p'", cancellationToken: cancellationToken).ConfigureAwait(false);
        int? maximum = null;
        bool isKnown = false;
        foreach (string line in PhoneText.Lines(result.Output))
        {
            string text = line.Trim();
            if (text.StartsWith("Max: ", StringComparison.Ordinal) && int.TryParse(text.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out int value))
            {
                maximum = value;
            }
            else if (text.StartsWith("Current: ", StringComparison.Ordinal))
            {
                if (text.Contains("(remote_submix)", StringComparison.Ordinal))
                {
                    return false;
                }

                isKnown = true;
            }
        }

        if (maximum is not > 0 || !isKnown)
        {
            return false;
        }

        // 3 is the volume of media, 32768 the output that hands the sound to another device.
        await RunAsync(serial, Invariant($"cmd audio set-device-volume 3 {maximum} 32768"), cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Switches the developer option "Enable freeform windows" on or off. It takes effect with the next start of the phone. Call
    /// this only after the person has agreed; unlike everything a session changes, it stays.
    /// </summary>
    public Task SetFreeformSettingAsync(string serial, bool enabled, CancellationToken cancellationToken = default) =>
        RunAsync(serial, enabled ? "settings put global enable_freeform_support 1" : "settings delete global enable_freeform_support", cancellationToken);

    /// <summary>
    /// Switches Android's developer option "Enable desktop experience features" on or off. It takes effect with the next start of the phone.
    /// Call this only after the person has agreed.
    /// </summary>
    public Task SetDesktopOptionAsync(string serial, bool enabled, CancellationToken cancellationToken = default) =>
        RunAsync(serial, enabled ? $"settings put global {PhoneDetails.DesktopOption} 1" : $"settings delete global {PhoneDetails.DesktopOption}", cancellationToken);

    /// <summary>Restarts the phone. Call this only after the person has agreed.</summary>
    public async Task RestartAsync(string serial, CancellationToken cancellationToken = default)
    {
        try
        {
            await adb.ShellAsync(serial, "svc power reboot", cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (AdbException e) when (e.Failure is AdbFailure.DeviceGone or AdbFailure.Timeout)
        {
            // Usually the phone is gone before it can answer.
        }
    }

    /// <summary>Wakes the phone. The lock screen, if there is one, stays.</summary>
    public Task WakeAsync(string serial, CancellationToken cancellationToken = default) => RunAsync(serial, "input keyevent 224", cancellationToken);

    /// <summary>Opens the lock screen if it is not protected. If it is, Android asks for the PIN, pattern or password.</summary>
    public Task AskToUnlockAsync(string serial, CancellationToken cancellationToken = default) =>
        RunAsync(serial, "wm dismiss-keyguard", cancellationToken);

    /// <summary>
    /// Asks Android's window shell to put an app that is already running onto a desk. The answer says nothing about success, so
    /// look at the windows afterwards.
    /// </summary>
    public Task MoveToDeskAsync(string serial, int taskId, int deskId, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"dumpsys activity service SystemUIService WMShell desktopmode moveTaskToDesk {taskId} {deskId}"), cancellationToken);

    /// <summary>Gives a floating window another place and size.</summary>
    public Task ResizeAsync(string serial, int taskId, int left, int top, int right, int bottom, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"am task resize {taskId} {left} {top} {right} {bottom}"), cancellationToken);

    /// <summary>Android's own shortcut for minimizing the active window: Meta and minus, held long enough to be noticed.</summary>
    public Task PressMinimizeAsync(string serial, int displayId, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"input keyboard -d {displayId} keycombination -t 300 117 69"), cancellationToken);

    /// <summary>Shows the home screen on the phone itself.</summary>
    public Task GoHomeAsync(string serial, CancellationToken cancellationToken = default) =>
        RunAsync(serial, "input keyboard -d 0 keyevent 3", cancellationToken);

    /// <summary>
    /// The windows that Android's window shell knows on its desktops. It draws and minimizes only those. Null if this Android does not tell.
    /// </summary>
    public async Task<IReadOnlySet<int>?> GetDeskTasksAsync(string serial, CancellationToken cancellationToken = default)
    {
        ShellResult result = await adb.ShellAsync(serial, DeskTasksCommand, cancellationToken: cancellationToken).ConfigureAwait(false);
        bool isTold = false;
        var tasks = new HashSet<int>();
        foreach (string line in PhoneText.Lines(result.Output))
        {
            string text = line.Trim();
            if (text == "Desk Roots:")
            {
                isTold = true;
            }
            else if (text.StartsWith("children=[", StringComparison.Ordinal))
            {
                foreach (string number in text["children=[".Length..].TrimEnd(']').Split(',', StringSplitOptions.TrimEntries))
                {
                    if (int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int task))
                    {
                        tasks.Add(task);
                    }
                }
            }
        }

        return isTold ? tasks : null;
    }

    /// <summary>Clicks on a display with the mouse.</summary>
    public Task ClickAsync(string serial, int displayId, int x, int y, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"input mouse -d {displayId} tap {x} {y}"), cancellationToken);

    /// <summary>Changes how large everything is shown on a display while it is in use.</summary>
    public Task SetDensityAsync(string serial, int displayId, int density, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"wm density {density} -d {displayId}"), cancellationToken);

    /// <summary>Opens Android's page for the layout of hardware keyboards.</summary>
    public Task ShowKeyboardSettingsAsync(string serial, int displayId, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"am start --display {displayId} -a android.settings.HARD_KEYBOARD_SETTINGS"), cancellationToken);

    /// <summary>Opens Android's settings on a display.</summary>
    public Task OpenSettingsAsync(string serial, int displayId, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"am start --display {displayId} -a android.settings.SETTINGS"), cancellationToken);

    /// <summary>Opens the folder for downloads on a display.</summary>
    public Task OpenFilesAsync(string serial, int displayId, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"am start --display {displayId} -a android.intent.action.VIEW -t vnd.android.document/root -d content://com.android.providers.downloads.documents/root/downloads"), cancellationToken);

    public async Task<PhoneSecurity> GetSecurityAsync(string serial, CancellationToken cancellationToken = default)
    {
        ShellResult result = await adb.ShellAsync(serial, PhoneSecurity.Command, cancellationToken: cancellationToken).ConfigureAwait(false);
        return PhoneSecurity.Parse(result.Output);
    }

    /// <summary>
    /// How many elements on the phone's displays contain a word, in capitals or not. Only the number leaves the phone, not what is on
    /// the displays.
    /// </summary>
    /// <param name="serial">The phone.</param>
    /// <param name="word">Lower case letters, digits and hyphens.</param>
    /// <param name="cancellationToken">Stops waiting for the phone.</param>
    public async Task<int> CountOnScreenAsync(string serial, string word, CancellationToken cancellationToken = default)
    {
        if (word.Length == 0 || word.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
        {
            throw new ArgumentException("The word would have to be quoted.", nameof(word));
        }

        const string File = "/data/local/tmp/pixeldesktopbridge-ui.xml";
        ShellResult result = await adb.ShellAsync(
            serial,
            $"uiautomator dump --windows {File} > /dev/null 2>&1; grep -oi 'text=\"[^\"]*{word}' {File} | wc -l; rm -f {File}",
            TimeSpan.FromSeconds(30),
            cancellationToken).ConfigureAwait(false);
        return int.TryParse(result.Output.Trim(), CultureInfo.InvariantCulture, out int count) ? count : 0;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private async Task RunAsync(string serial, string command, CancellationToken cancellationToken)
    {
        ShellResult result = await adb.ShellAsync(serial, command, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new AdbException(AdbFailure.Rejected, $"The phone refused a command: {result.FirstMessage}");
        }
    }
}
