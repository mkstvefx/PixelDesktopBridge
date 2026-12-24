using System.Globalization;
using PixelDesktopBridge.Core.Adb;

namespace PixelDesktopBridge.Core.Phone;

/// <summary>
/// Every command that is run on the phone, apart from those of the guardian and of scrcpy. They consist of constants and
/// numbers only.
/// </summary>
public sealed class PhoneShell(AdbClient adb)
{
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
    /// Switches the developer option "Enable freeform windows" on or off. It takes effect with the next start of the phone. Call
    /// this only after the person has agreed; unlike everything a session changes, it stays.
    /// </summary>
    public Task SetFreeformSettingAsync(string serial, bool enabled, CancellationToken cancellationToken = default) =>
        RunAsync(serial, enabled ? "settings put global enable_freeform_support 1" : "settings delete global enable_freeform_support", cancellationToken);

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

    /// <summary>Changes how large everything is shown on a display while it is in use.</summary>
    public Task SetDensityAsync(string serial, int displayId, int density, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"wm density {density} -d {displayId}"), cancellationToken);

    /// <summary>Opens Android's page for the layout of hardware keyboards.</summary>
    public Task ShowKeyboardSettingsAsync(string serial, int displayId, CancellationToken cancellationToken = default) =>
        RunAsync(serial, Invariant($"am start --display {displayId} -a android.settings.HARD_KEYBOARD_SETTINGS"), cancellationToken);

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
