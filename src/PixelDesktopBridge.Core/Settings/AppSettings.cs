using System.Text.Json.Serialization;
using PixelDesktopBridge.Core.Client;

namespace PixelDesktopBridge.Core.Settings;

/// <summary>Size of Android's desktop.</summary>
public enum DesktopResolution
{
    /// <summary>The desktop always has the size of its window. The picture is never scaled.</summary>
    MatchWindow,

    Hd720,
    FullHd1080,
    QuadHd1440,
    UltraHd2160,
}

/// <summary>How much data the picture may take. USB has plenty; the limit is what the phone and this computer can process.</summary>
public enum VideoQuality
{
    Economical,
    Balanced,
    Best,
}

/// <summary>Everything the person can choose. Kept on this computer only.</summary>
public sealed record AppSettings
{
    /// <summary>Value of <see cref="ScalePercent"/> that stands for "as large as on this computer".</summary>
    public const int AutomaticScale = 0;

    /// <summary>The scales Android's desktop is usable with.</summary>
    public static IReadOnlyList<int> Scales { get; } = [75, 100, 125, 150, 175, 200, 225, 250, 300];

    /// <summary>Value of <see cref="FrameRate"/> that stands for "as many as this computer's monitor shows".</summary>
    public const int AutomaticFrameRate = 0;

    /// <summary>Pictures per second. The screen of a Pixel shows 120 at most, and Android gives the desktop no more either.</summary>
    public static IReadOnlyList<int> FrameRates { get; } = [30, 60, 120];

    public DesktopResolution Resolution { get; init; } = DesktopResolution.MatchWindow;

    public int ScalePercent { get; init; } = AutomaticScale;

    /// <summary>When the person last chose one of the two. A desktop saved on the phone before that takes the new choice.</summary>
    public DateTimeOffset? DesktopSizeChosenAt { get; init; }

    public int FrameRate { get; init; } = AutomaticFrameRate;

    /// <summary>
    /// What <see cref="FrameRate"/> was called up to version 1.0.1, when 60 was the default as well as the maximum. Only read.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FramesPerSecond { get; init; }

    public VideoQuality Quality { get; init; } = VideoQuality.Balanced;

    public VideoCodec Codec { get; init; } = VideoCodec.H264;

    public bool UseHardwareDecoding { get; init; } = true;

    public AudioTarget Audio { get; init; } = AudioTarget.Computer;

    /// <summary>With <see cref="AudioTarget.Computer"/>: headphones and speakers of the phone come first, unless a call uses them.</summary>
    public bool SmartSound { get; init; } = true;

    public bool SyncClipboard { get; init; } = true;

    public KeyboardMode KeyboardMode { get; init; } = KeyboardMode.Hardware;

    public PointerMode PointerMode { get; init; } = PointerMode.Seamless;

    public ClientKey ClientKey { get; init; } = ClientKey.RightCtrl;

    public bool ShowsOnScreenKeyboard { get; init; }

    /// <summary>Open the desktop as soon as a phone that is ready is connected.</summary>
    public bool StartsAutomatically { get; init; }

    public bool StartsWithPanelOff { get; init; }

    public bool StartsFullscreen { get; init; }

    /// <summary>A desktop window that is maximized covers the taskbar of Windows as well.</summary>
    public bool MaximizesToFullscreen { get; init; } = true;

    public bool LocksPhoneAtEnd { get; init; }

    /// <summary>
    /// The phone's power button switches only its screen off and on while a desktop is open. Without this it puts the phone to sleep,
    /// and Android hides the taskbar. The button then does not lock the phone, which the settings and the documentation say.
    /// </summary>
    public bool PowerButtonKeepsDesktop { get; init; } = true;

    /// <summary>Ask GitHub once a day whether there is a newer version.</summary>
    public bool LooksForUpdates { get; init; } = true;

    /// <summary>Shortcuts that work everywhere in Windows while a desktop is open.</summary>
    public HotkeySettings Hotkeys { get; init; } = new();

    /// <summary>Where the desktop window was last.</summary>
    public WindowPlacement? Placement { get; init; }

    /// <summary>Replaces values that only an edited or damaged file can contain.</summary>
    internal AppSettings Normalize()
    {
        var defaults = new AppSettings();
        return this with
        {
            Resolution = Valid(Resolution, defaults.Resolution),
            ScalePercent = Scales.Contains(ScalePercent) ? ScalePercent : AutomaticScale,
            FrameRate = FramesPerSecond == 30 ? 30 : FrameRates.Contains(FrameRate) ? FrameRate : defaults.FrameRate,
            FramesPerSecond = null,
            Quality = Valid(Quality, defaults.Quality),
            Codec = Valid(Codec, defaults.Codec),
            Audio = Valid(Audio, defaults.Audio),
            KeyboardMode = Valid(KeyboardMode, defaults.KeyboardMode),
            PointerMode = Valid(PointerMode, defaults.PointerMode),
            ClientKey = Valid(ClientKey, defaults.ClientKey),
            Hotkeys = Hotkeys ?? defaults.Hotkeys,
            Placement = Placement is { Width: > 0, Height: > 0 } ? Placement : null,
        };
    }

    private static T Valid<T>(T value, T fallback)
        where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;
}
