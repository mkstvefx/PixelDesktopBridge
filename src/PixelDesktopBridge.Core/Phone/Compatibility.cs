using PixelDesktopBridge.Core.Adb;

namespace PixelDesktopBridge.Core.Phone;

public enum CheckOutcome
{
    Passed,

    /// <summary>Works, with a limitation or without having been tested.</summary>
    Warning,

    /// <summary>A session cannot start.</summary>
    Failed,
}

/// <summary>One line of the compatibility report.</summary>
public sealed record CompatibilityCheck(string Id, string Title, CheckOutcome Outcome, string Explanation);

/// <summary>Compares a phone with what a session needs. States only what is known, and says so where something is not.</summary>
public static class Compatibility
{
    /// <summary>The first Android version whose Desktop Mode accepts the kind of display that is used here.</summary>
    public const int MinimumApiLevel = 37;

    /// <summary>The phone this application is made for.</summary>
    public const string PrimaryDevice = "komodo";

    /// <summary>The check that a failed one of can be put right by preparing the phone.</summary>
    public const string WindowsCheck = "windows";

    /// <summary>USB 2.0 carries 480 Mbit/s, many times the video stream. Slower links are USB 1.</summary>
    private const int MinimumUsbSpeed = 480;

    public static IReadOnlyList<CompatibilityCheck> Evaluate(AdbDevice device, PhoneDetails details) =>
    [
        CheckConnection(device),
        CheckAndroid(details),
        CheckModel(details),
        CheckDesktopMode(details),
        CheckWindows(details),
        CheckPower(device, details),
    ];

    private static CompatibilityCheck CheckConnection(AdbDevice device)
    {
        const string Id = "connection";
        const string Title = "USB connection";
        return device.Connection switch
        {
            AdbConnectionType.Network => new(Id, Title, CheckOutcome.Failed, "The phone is connected over the network. Connect it with a USB cable."),
            AdbConnectionType.Emulator => new(Id, Title, CheckOutcome.Warning, "This is an emulator, not a phone."),
            _ when device.NegotiatedSpeedMbps is { } slow && slow < MinimumUsbSpeed =>
                new(Id, Title, CheckOutcome.Warning, $"The connection only runs at {slow} Mbit/s. Try another cable or port."),
            _ when device.NegotiatedSpeedMbps is { } speed => new(Id, Title, CheckOutcome.Passed, $"Connected at {FormatSpeed(speed)}."),
            _ => new(Id, Title, CheckOutcome.Passed, "Connected."),
        };
    }

    private static CompatibilityCheck CheckAndroid(PhoneDetails details)
    {
        string version = $"Android {details.AndroidRelease} (API {details.FullApiLevel})";
        return details.ApiLevel >= MinimumApiLevel
            ? new("android", "Android version", CheckOutcome.Passed, $"{version}.")
            : new("android", "Android version", CheckOutcome.Failed, $"{version}. Desktop Mode over USB needs Android 17 or later.");
    }

    private static CompatibilityCheck CheckModel(PhoneDetails details)
    {
        const string Id = "model";
        const string Title = "Phone model";
        if (details.IsEmulator)
        {
            return new(Id, Title, CheckOutcome.Warning, "Android emulator, used for testing.");
        }

        if (details.IsPixel && details.DeviceCode == PrimaryDevice)
        {
            return new(Id, Title, CheckOutcome.Passed, $"{details.Model}, the phone PixelDesktopBridge is made for.");
        }

        return details.IsPixel
            ? new(Id, Title, CheckOutcome.Warning, $"{details.Model} has not been tested. It may work.")
            : new(Id, Title, CheckOutcome.Warning, $"{details.Manufacturer} {details.Model} is not a Pixel and has not been tested.");
    }

    private static CompatibilityCheck CheckDesktopMode(PhoneDetails details)
    {
        const string Id = "desktop";
        const string Title = "Desktop Mode";
        return details.SupportsDesktopMode switch
        {
            true => new(Id, Title, CheckOutcome.Passed, "Built into this phone."),
            false => new(Id, Title, CheckOutcome.Failed, "This phone's Android was built without Desktop Mode."),
            null => new(Id, Title, CheckOutcome.Warning, "The phone does not say whether it has Desktop Mode. Starting it will show."),
        };
    }

    private static CompatibilityCheck CheckWindows(PhoneDetails details)
    {
        const string Id = WindowsCheck;
        const string Title = "Floating windows";
        return details.Preparation switch
        {
            PhonePreparation.Ready => new(Id, Title, CheckOutcome.Passed, "Available, with title bars."),
            PhonePreparation.NeedsRestart => new(Id, Title, CheckOutcome.Failed, "Switched on, but the phone has to be restarted once."),
            _ => new(Id, Title, CheckOutcome.Failed, "Not switched on yet. The phone has to be prepared once."),
        };
    }

    private static CompatibilityCheck CheckPower(AdbDevice device, PhoneDetails details)
    {
        const string Id = "power";
        const string Title = "Power";
        return details.IsUsbPowered || device.Connection == AdbConnectionType.Emulator
            ? new(Id, Title, CheckOutcome.Passed, $"Charging, battery at {details.BatteryLevel} %.")
            : new(Id, Title, CheckOutcome.Warning, $"The phone is not charging from this computer, battery at {details.BatteryLevel} %.");
    }

    private static string FormatSpeed(int mbps) => mbps >= 1000 ? $"{mbps / 1000.0:0.#} Gbit/s" : $"{mbps} Mbit/s";
}
