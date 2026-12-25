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
        .. details.Adapter is null ? (CompatibilityCheck[])[] : [CheckWindows(details), CheckPanel(details), CheckKeyboard(details)],
        CheckPower(device, details),
    ];

    /// <summary>How far this phone is known to work.</summary>
    public static CompatibilityLevel Judge(PhoneDetails details) =>
        details.Adapter is null ? CompatibilityLevel.Unsupported : KnownPhones.Find(details)?.Level ?? CompatibilityLevel.NotTested;

    /// <summary>The same in words.</summary>
    public static string Name(CompatibilityLevel level) => level switch
    {
        CompatibilityLevel.Verified => "Verified compatible",
        CompatibilityLevel.Partial => "Partially compatible",
        CompatibilityLevel.NotTested => "Not yet tested",
        _ => "Unsupported",
    };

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

    /// <summary>The version alone never decides: Google has brought Desktop Mode to some phones in the middle of a version.</summary>
    private static CompatibilityCheck CheckAndroid(PhoneDetails details) => new(
        "android",
        "Android version",
        CheckOutcome.Passed,
        $"Android {details.AndroidRelease} (API {details.FullApiLevel}){(details.BuildId.Length > 0 ? $", build {details.BuildId}" : "")}.");

    private static CompatibilityCheck CheckModel(PhoneDetails details)
    {
        const string Id = "model";
        const string Title = "Phone model";
        if (details.IsEmulator)
        {
            return new(Id, Title, CheckOutcome.Warning, "Android emulator, used for testing.");
        }

        string name = details.IsPixel ? details.Model : $"{details.Manufacturer} {details.Model}, which is not a Pixel";
        string code = details.DeviceCode.Length > 0 ? $" ({details.DeviceCode})" : "";
        CompatibilityLevel level = Judge(details);
        string result = level switch
        {
            CompatibilityLevel.Unsupported => "See Desktop Mode below.",
            CompatibilityLevel.NotTested => "Nobody has reported a result for it yet. The checks below say what it reports about itself.",
            _ => KnownPhones.Find(details)!.Result,
        };
        return new(Id, Title, level == CompatibilityLevel.Verified ? CheckOutcome.Passed : CheckOutcome.Warning, $"{name}{code}. {Name(level)}. {result}");
    }

    private static CompatibilityCheck CheckDesktopMode(PhoneDetails details)
    {
        const string Id = "desktop";
        const string Title = "Desktop Mode";
        if (details.Adapter is null)
        {
            string reason = details.SupportsDesktopMode == false || !details.KnowsDesks
                ? $"Google has built no Desktop Mode into Android {details.AndroidRelease} for this phone. As far as is known, Pixels have it from the Pixel 8 on, with a late update "
                    + "of Android 16 or with Android 17. If the phone offers a system update, install it."
                : "This phone cannot open apps on a second display, which Desktop Mode needs.";
            return new(Id, Title, CheckOutcome.Failed, reason);
        }

        return details switch
        {
            { Refusal: DesktopRefusal.NoDisplays } => new(
                Id,
                Title,
                CheckOutcome.Failed,
                $"Android {details.AndroidRelease} has it on this phone, but only for a monitor that is connected to the phone. Android 17 can open it on this computer. "
                    + "Install the system update on the phone."),
            { Refusal: DesktopRefusal.WithOption } => new(Id, Title, CheckOutcome.Warning, "The phone has it, but did not open a desktop the last time."),
            { Preparation: PhonePreparation.NeedsDesktopOption } =>
                new(Id, Title, CheckOutcome.Warning, "The phone has it as a preview, which a developer option has to switch on."),
            { SupportsDesktopMode: null } => new(Id, Title, CheckOutcome.Warning, "The phone does not say whether it has Desktop Mode. Starting it will show."),
            { Adapter.HasDeveloperOption: true } => new(Id, Title, CheckOutcome.Passed, "Built into this phone. Starting it will show whether a developer option is needed."),
            _ => new(Id, Title, CheckOutcome.Passed, "Built into this phone."),
        };
    }

    private static CompatibilityCheck CheckWindows(PhoneDetails details)
    {
        const string Id = WindowsCheck;
        const string Title = "Floating windows";
        return details switch
        {
            { WindowShellSupportsFreeform: true } => new(Id, Title, CheckOutcome.Passed, "Available, with title bars."),
            { Preparation: PhonePreparation.NeedsRestart } => new(Id, Title, CheckOutcome.Failed, "Switched on, but the phone has to be restarted once."),
            _ => new(Id, Title, CheckOutcome.Failed, "Not switched on yet. The phone has to be prepared once."),
        };
    }

    private static CompatibilityCheck CheckPanel(PhoneDetails details)
    {
        const string Id = "panel";
        const string Title = "Phone screen";
        return details.CanSwitchPanel
            ? new(Id, Title, CheckOutcome.Passed, "Can be switched off while the desktop is open.")
            : new(Id, Title, CheckOutcome.Warning, "This Android has no command that switches only the screen off. It stays on.");
    }

    private static CompatibilityCheck CheckKeyboard(PhoneDetails details)
    {
        const string Id = "keyboard";
        const string Title = "Keyboard and mouse";
        return details.AcceptsKeyboards
            ? new(Id, Title, CheckOutcome.Passed, "The computer's keyboard can appear as a keyboard of the phone.")
            : new(Id, Title, CheckOutcome.Warning, "The phone does not say that it accepts the computer's keyboard. Typing may not work.");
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
