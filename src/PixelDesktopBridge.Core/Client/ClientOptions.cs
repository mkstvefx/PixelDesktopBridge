namespace PixelDesktopBridge.Core.Client;

/// <summary>How key presses reach Android.</summary>
public enum KeyboardMode
{
    /// <summary>
    /// The phone sees a real USB-like keyboard. Every key and shortcut works, and the phone applies the layout that is chosen
    /// for the keyboard in its own settings.
    /// </summary>
    Hardware,

    /// <summary>Text is typed for the phone with the layout of this computer. Only characters Android's virtual keyboard map has.</summary>
    Text,
}

/// <summary>How the mouse or trackpad reaches Android.</summary>
public enum PointerMode
{
    /// <summary>The pointer moves in and out of the window freely, positions are passed on exactly.</summary>
    Seamless,

    /// <summary>The window holds the pointer and Android draws its own, with Android's acceleration.</summary>
    Captured,
}

/// <summary>Where the phone's sound is played.</summary>
public enum AudioTarget
{
    /// <summary>On the computer, see also <see cref="ClientOptions.SmartSound"/>. Calls always stay on the phone.</summary>
    Computer,

    /// <summary>On both. Apps may refuse to be recorded this way and are then heard on the phone only.</summary>
    Both,

    Phone,
}

public enum VideoCodec
{
    H264,
    H265,
    Av1,
}

/// <summary>Modifier key that belongs to the client window instead of Android.</summary>
public enum ClientKey
{
    RightCtrl,
    RightAlt,
    LeftAlt,
    LeftWindows,
    RightWindows,
}

/// <summary>Position and size of the picture inside the client window, in physical pixels.</summary>
public sealed record WindowPlacement(int X, int Y, int Width, int Height);

/// <summary>Everything that is decided before the desktop window opens. Changing any of it takes a restart of the client.</summary>
public sealed record ClientOptions
{
    /// <summary>Below this height or width in its own units Android arranges the desktop like a phone, and squeezes the windows on it.</summary>
    private const int SmallestDesktop = 600;

    /// <summary>Android refuses less.</summary>
    private const int SmallestDensity = 72;

    /// <summary>Size of Android's desktop in pixels.</summary>
    public required int Width { get; init; }

    public required int Height { get; init; }

    /// <summary>Android's density in dots per inch where the desktop has room for it, see <see cref="LimitDensity"/>. 160 is 100 %.</summary>
    public required int Density { get; init; }

    /// <summary>Android's desktop takes the size of the window whenever that changes.</summary>
    public bool FollowsWindow { get; init; }

    public int FramesPerSecond { get; init; } = 60;

    public int MegabitsPerSecond { get; init; } = 20;

    public VideoCodec Codec { get; init; } = VideoCodec.H264;

    public bool UseHardwareDecoding { get; init; } = true;

    public AudioTarget Audio { get; init; } = AudioTarget.Computer;

    /// <summary>
    /// With <see cref="AudioTarget.Computer"/>: headphones and speakers that are connected to the phone play the sound instead, unless
    /// a call uses them. The part on the phone sees to that.
    /// </summary>
    public bool SmartSound { get; init; } = true;

    public bool SyncClipboard { get; init; } = true;

    public KeyboardMode KeyboardMode { get; init; } = KeyboardMode.Hardware;

    public PointerMode PointerMode { get; init; } = PointerMode.Seamless;

    public ClientKey ClientKey { get; init; } = ClientKey.RightCtrl;

    public bool Fullscreen { get; init; }

    /// <summary>Where to open the window. Null leaves it to the client.</summary>
    public WindowPlacement? Placement { get; init; }

    public string Title { get; init; } = "Pixel desktop";

    /// <summary>
    /// The density for a desktop of this size: the wanted one, or less if there is no room for it. Rounded down, because one unit
    /// less than the smallest desktop is not a desktop. The part of scrcpy on the phone calculates it in the same way.
    /// </summary>
    public static int LimitDensity(int density, int width, int height) =>
        Math.Min(density, Math.Max(Math.Min(width, height) * 160 / SmallestDesktop, SmallestDensity));
}
