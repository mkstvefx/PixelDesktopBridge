namespace PixelDesktopBridge.Core.Phone;

/// <summary>
/// How one generation of Android comes to its own Desktop Mode. What a phone reports about itself decides whether there is an
/// adapter for it at all; its version only decides which one. A phone without one has no native Desktop Mode, and nothing else is
/// offered in its place.
/// </summary>
public abstract class DesktopAdapter
{
    /// <summary>For the diagnostics.</summary>
    public abstract string Name { get; }

    /// <summary>Whether this Android may keep its desktop back until a developer option is switched on.</summary>
    public virtual bool HasDeveloperOption => false;

    /// <summary>The one for this phone, or null if its Android has no Desktop Mode.</summary>
    public static DesktopAdapter? For(PhoneDetails details)
    {
        // A display for a computer is a second display, and on a phone whose apps cannot be there is nothing to show.
        if (details.SupportsDesktopMode == false || details.HasSecondaryDisplays == false)
        {
            return null;
        }

        // Android up to version 15 does not even have the entry that says whether there is a Desktop Mode.
        if (details.SupportsDesktopMode is null && !details.KnowsDesks)
        {
            return null;
        }

        // Later versions are treated like the latest known one: the session looks at what Android has really made of the display.
        return details.ApiLevel >= FinishedDesktop.FirstApiLevel ? FinishedDesktop.Instance : PreviewDesktop.Instance;
    }

    /// <summary>What has to be done once, before the first desktop.</summary>
    public PhonePreparation Judge(PhoneDetails details) =>
        !details.WindowShellSupportsFreeform
            ? details.HasFreeformFeature || details.FreeformSettingEnabled ? PhonePreparation.NeedsRestart : PhonePreparation.NeedsSetting
            : !HasDeveloperOption || details.Refusal != DesktopRefusal.WithoutOption ? PhonePreparation.Ready
            : details.DesktopOptionEnabled ? PhonePreparation.NeedsRestart
            : PhonePreparation.NeedsDesktopOption;

    /// <summary>Android 17 and later: every display that asks for a desktop gets one.</summary>
    private sealed class FinishedDesktop : DesktopAdapter
    {
        public const int FirstApiLevel = 37;

        public static readonly FinishedDesktop Instance = new();

        public override string Name => "desktop on connected displays";
    }

    /// <summary>
    /// The quarterly updates of Android 16. They have the desktop, some only behind a developer option, and at least the second one opens it on
    /// nothing but real monitors. They do not say which it is, so a desktop is tried first.
    /// </summary>
    private sealed class PreviewDesktop : DesktopAdapter
    {
        public static readonly PreviewDesktop Instance = new();

        public override string Name => "desktop on connected displays, may need a developer option";

        public override bool HasDeveloperOption => true;
    }
}

/// <summary>Whether Android has refused to make a display a desktop since the phone was started.</summary>
public enum DesktopRefusal
{
    None,

    /// <summary>While the developer option for the desktop was off, so that switching it on may help.</summary>
    WithoutOption,

    /// <summary>Although it was on.</summary>
    WithOption,

    /// <summary>This Android has no displays for a desktop that a computer can ask for.</summary>
    NoDisplays,
}
