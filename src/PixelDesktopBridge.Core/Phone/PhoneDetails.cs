using System.Globalization;
using PixelDesktopBridge.Core.Session;

namespace PixelDesktopBridge.Core.Phone;

/// <summary>What does not change while the phone stays connected.</summary>
public sealed record PhoneDetails
{
    /// <summary>Behind Android's developer option "Enable desktop experience features".</summary>
    internal const string DesktopOption = "override_desktop_experience_features";

    private const string FreeformFeature = "android.software.freeform_window_management";

    /// <summary>Prints "name=value" lines. Everything is read-only.</summary>
    internal const string Command =
        "for p in ro.product.manufacturer ro.product.model ro.product.device ro.build.version.release ro.build.version.sdk "
        + "ro.build.version.sdk_full ro.build.version.security_patch ro.build.display.id ro.boot.qemu sys.boot_completed; do echo \"$p=$(getprop $p)\"; done; "
        + "echo \"desktop=$(cmd overlay lookup android android:bool/config_isDesktopModeSupported 2>/dev/null)\"; "
        + "echo \"freeform_feature=$(pm has-feature " + FreeformFeature + ")\"; "
        + "echo \"freeform_setting=$(settings get global enable_freeform_support)\"; "
        + "echo \"secondary=$(pm has-feature android.software.activities_on_secondary_displays)\"; "
        + "echo \"option=$(settings get global " + DesktopOption + ")\"; "
        + "echo \"desks=$(dumpsys activity service SystemUIService WMShell help 2>/dev/null | grep -ciw desk)\"; "
        + "echo \"panel=$(cmd display help 2>/dev/null | grep -c '^ *power-off')\"; "
        + "[ -w /dev/uhid ] && echo keyboards=1; "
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

    /// <summary>Whether Android's window shell has commands for desks, which is what it calls a desktop with its windows.</summary>
    public bool KnowsDesks { get; init; }

    /// <summary>Whether apps can be opened on a second display. Null if the phone does not say.</summary>
    public bool? HasSecondaryDisplays { get; init; }

    /// <summary>The developer option "Enable desktop experience features" of Android 16.</summary>
    public bool DesktopOptionEnabled { get; init; }

    /// <summary>Whether the phone's own screen can be switched off while Android goes on.</summary>
    public bool CanSwitchPanel { get; init; }

    /// <summary>Whether the computer's keyboard can appear as a keyboard of the phone.</summary>
    public bool AcceptsKeyboards { get; init; }

    /// <summary>Whether Android has refused to open a desktop since the phone was started. Not from the phone, but from the last session.</summary>
    public DesktopRefusal Refusal { get; init; }

    /// <summary>How a desktop comes about on this phone, or null if its Android has none.</summary>
    public DesktopAdapter? Adapter => DesktopAdapter.For(this);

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
    internal bool MayBeUnfinished => IsStarted && SupportsDesktopMode != false
        && (!WindowShellAnswers || (Preparation == PhonePreparation.NeedsRestart && Uptime < TimeSpan.FromMinutes(5)));

    /// <summary>
    /// A session has changed something on the phone that is not undone yet. If none is running, the last one was interrupted together
    /// with the script that would have restored the phone.
    /// </summary>
    public bool HasUnfinishedSession { get; init; }

    public bool IsUsbPowered { get; init; }

    public int BatteryLevel { get; init; }

    public bool IsPixel => Manufacturer.Equals("Google", StringComparison.OrdinalIgnoreCase) && Model.StartsWith("Pixel", StringComparison.Ordinal);

    /// <summary>What has to be done once. Means nothing if there is no <see cref="Adapter"/>.</summary>
    public PhonePreparation Preparation => Adapter?.Judge(this) ?? PhonePreparation.Ready;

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
            KnowsDesks = Integer("desks") > 0,
            HasSecondaryDisplays = Text("secondary") switch { "true" => true, "false" => false, _ => null },
            DesktopOptionEnabled = Text("option") == "1",
            CanSwitchPanel = Integer("panel") > 0,
            AcceptsKeyboards = Text("keyboards") == "1",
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

/// <summary>Whether everything is switched on that a desktop with floating windows needs.</summary>
public enum PhonePreparation
{
    Ready,

    /// <summary>The developer option has to be switched on, followed by a restart. Both happen only once.</summary>
    NeedsSetting,

    /// <summary>
    /// Android has a Desktop Mode, but keeps it back until the developer option "Enable desktop experience features" is on. That takes a restart
    /// as well.
    /// </summary>
    NeedsDesktopOption,

    /// <summary>Everything is set, but the phone has not been restarted since.</summary>
    NeedsRestart,
}
