using PixelDesktopBridge.Core.Adb;

namespace PixelDesktopBridge.Core.Phone;

/// <summary>Reads facts and state from a phone, and changes the few things that outlast a session.</summary>
public sealed class PhoneInspector(AdbClient adb)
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

    private async Task RunAsync(string serial, string command, CancellationToken cancellationToken)
    {
        ShellResult result = await adb.ShellAsync(serial, command, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new AdbException(AdbFailure.Rejected, $"The phone refused a command: {result.FirstMessage}");
        }
    }
}
