using System.Globalization;
using PixelDesktopBridge.Core.Session;

namespace PixelDesktopBridge.Core.Phone;

/// <summary>What does not change while the phone stays connected.</summary>
public sealed record PhoneDetails
{
    private const string FreeformFeature = "android.software.freeform_window_management";

    /// <summary>Prints "name=value" lines. Everything is read-only.</summary>
    internal const string Command =
        "for p in ro.product.manufacturer ro.product.model ro.product.device ro.build.version.release ro.build.version.sdk "
        + "ro.build.version.sdk_full ro.build.version.security_patch ro.build.display.id ro.boot.qemu sys.boot_completed; do echo \"$p=$(getprop $p)\"; done; "
        + "echo \"desktop=$(cmd overlay lookup android android:bool/config_isDesktopModeSupported 2>/dev/null)\"; "
        + "echo \"freeform_feature=$(pm has-feature " + FreeformFeature + ")\"; "
        + "echo \"freeform_setting=$(settings get global enable_freeform_support)\"; "
        + "dumpsys activity service SystemUIService WMShell 2>/dev/null | "
        + "sed -n -e 's/^ *ShellTaskOrganizer$/window_shell=1/p' -e 's/^.*FreeformTaskListener.*$/freeform_shell=1/p'; "
        + "echo \"boot_count=$(settings get global boot_count)\"; "
        + "echo \"uptime=$(cut -d. -f1 /proc/uptime)\"; "
        + "[ -f " + Guardian.StateFile + " ] && echo unfinished=1; "
        + "dumpsys battery | sed -n -e 's/^ *USB powered: /usb_powered=/p' -e 's/^ *level: /battery=/p'";

    public string Manufacturer { get; init; } = "";

    /// <summary>For example "Pixel 9 Pro XL".</summary>
    public string Model { get; init; } = "";

    /// <summary>Code name of the hardware, for example "komodo".</summary>
    public string DeviceCode { get; init; } = "";

    /// <summary>For example "17".</summary>
    public string AndroidRelease { get; init; } = "";

    public int ApiLevel { get; init; }

    /// <summary>API level including the quarterly release, for example "37.2".</summary>
    public string FullApiLevel { get; init; } = "";

    public string SecurityPatch { get; init; } = "";

    public string BuildId { get; init; } = "";

    public bool IsEmulator { get; init; }

    /// <summary>False while the phone is still starting up.</summary>
    public bool IsStarted { get; init; }

    /// <summary>Whether Google built Desktop Mode into this phone. Null if the phone does not say.</summary>
    public bool? SupportsDesktopMode { get; init; }

    /// <summary>The phone declares floating windows as a feature. Nothing has to be prepared then.</summary>
    public bool HasFreeformFeature { get; init; }

    /// <summary>The developer option "Enable freeform windows".</summary>
    public bool FreeformSettingEnabled { get; init; }

    /// <summary>
    /// Whether the part of Android that draws title bars has answered. On a phone that has just been started it may take a little
    /// longer than <see cref="IsStarted"/>.
    /// </summary>
    public bool WindowShellAnswers { get; init; }

    /// <summary>
    /// Whether that part runs with support for floating windows. It decides that once, while the phone starts, so changing the
    /// setting takes a restart.
    /// </summary>
    public bool WindowShellSupportsFreeform { get; init; }

    /// <summary>Number of times the phone was started. Tells whether it has been restarted since something was changed.</summary>
    public int BootCount { get; init; }

    /// <summary>How long ago the phone was started. Null if it does not say.</summary>
    public TimeSpan? Uptime { get; init; }

    /// <summary>
    /// Whether the phone may still say something else about its floating windows. The part that draws title bars answers while it is
    /// being set up, and until that is done it does not mention them.
    /// </summary>
    internal bool MayBeUnfinished => IsStarted
        && (!WindowShellAnswers || (Preparation == PhonePreparation.NeedsRestart && Uptime < TimeSpan.FromMinutes(5)));

    /// <summary>
    /// A session has changed something on the phone that is not undone yet. If none is running, the last one was interrupted together
    /// with the script that would have restored the phone.
    /// </summary>
    public bool HasUnfinishedSession { get; init; }

    public bool IsUsbPowered { get; init; }

    public int BatteryLevel { get; init; }

    public bool IsPixel => Manufacturer.Equals("Google", StringComparison.OrdinalIgnoreCase) && Model.StartsWith("Pixel", StringComparison.Ordinal);

    public PhonePreparation Preparation =>
        WindowShellSupportsFreeform ? PhonePreparation.Ready
        : HasFreeformFeature || FreeformSettingEnabled ? PhonePreparation.NeedsRestart
        : PhonePreparation.NeedsSetting;

    internal static PhoneDetails Parse(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in output.Split('\n'))
        {
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0)
            {
                values[line[..separator]] = line[(separator + 1)..].Trim();
            }
        }

        string Text(string name) => values.GetValueOrDefault(name, "");
        int Integer(string name) => int.TryParse(Text(name), NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : 0;
        string full = Text("ro.build.version.sdk_full");
        return new PhoneDetails
        {
            Manufacturer = Text("ro.product.manufacturer"),
            Model = Text("ro.product.model"),
            DeviceCode = Text("ro.product.device"),
            AndroidRelease = Text("ro.build.version.release"),
            ApiLevel = Integer("ro.build.version.sdk"),
            FullApiLevel = full.Length > 0 ? full : Text("ro.build.version.sdk"),
            SecurityPatch = Text("ro.build.version.security_patch"),
            BuildId = Text("ro.build.display.id"),
            IsEmulator = Text("ro.boot.qemu") == "1",
            IsStarted = Text("sys.boot_completed") == "1",
            SupportsDesktopMode = Text("desktop") switch { "true" => true, "false" => false, _ => null },
            HasFreeformFeature = Text("freeform_feature") == "true",
            FreeformSettingEnabled = Integer("freeform_setting") != 0,
            WindowShellAnswers = Integer("window_shell") > 0,
            WindowShellSupportsFreeform = Integer("freeform_shell") > 0,
            BootCount = Integer("boot_count"),
            Uptime = Integer("uptime") is > 0 and int seconds ? TimeSpan.FromSeconds(seconds) : null,
            HasUnfinishedSession = Text("unfinished") == "1",
            IsUsbPowered = Text("usb_powered") == "true",
            BatteryLevel = Integer("battery"),
        };
    }
}

/// <summary>Whether floating windows with title bars are available.</summary>
public enum PhonePreparation
{
    Ready,

    /// <summary>The developer option has to be switched on, followed by a restart. Both happen only once.</summary>
    NeedsSetting,

    /// <summary>Everything is set, but the phone has not been restarted since.</summary>
    NeedsRestart,
}
