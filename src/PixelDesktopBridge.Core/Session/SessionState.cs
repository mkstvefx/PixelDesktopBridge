using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Workspaces;

namespace PixelDesktopBridge.Core.Session;

public enum SessionPhase
{
    /// <summary>The phone is being made ready.</summary>
    Preparing,

    /// <summary>The phone is locked. Android creates a desktop only after it has been unlocked.</summary>
    WaitingForUnlock,

    /// <summary>The window opens and Android builds the desktop.</summary>
    Starting,

    Running,

    /// <summary>The connection was lost. The phone has restored itself; the session goes on when it is back.</summary>
    Reconnecting,

    Stopping,

    Ended,
}

public enum SessionFailure
{
    /// <summary>Files that belong to the application are not there.</summary>
    Installation,

    /// <summary>The phone was not back in time after the connection was lost.</summary>
    PhoneGone,

    /// <summary>The phone answered with something that makes a session impossible.</summary>
    PhoneRefused,

    /// <summary>The window with the desktop could not be opened, or closed with an error.</summary>
    Client,

    /// <summary>Android did not make the display a desktop.</summary>
    NoDesktop,

    /// <summary>This Android opens its desktop only on monitors that are connected to the phone.</summary>
    NoDesktopDisplays,
}

/// <param name="Kind">For decisions in code.</param>
/// <param name="Message">For people.</param>
/// <param name="Details">Lines from the client or the phone that may explain it.</param>
public sealed record SessionError(SessionFailure Kind, string Message, IReadOnlyList<string> Details);

/// <summary>Everything there is to know about a session at one moment.</summary>
public sealed record SessionState
{
    public SessionPhase Phase { get; init; } = SessionPhase.Preparing;

    /// <summary>Why the session has ended, if it did not end on request.</summary>
    public SessionError? Error { get; init; }

    /// <summary>The desktop's display on the phone while there is one.</summary>
    public PhoneDisplay? Desktop { get; init; }

    /// <summary>App windows on the desktop, topmost first.</summary>
    public IReadOnlyList<AppWindow> Windows { get; init; } = [];

    /// <summary>True if the phone has confirmed that its own screen is off.</summary>
    public bool IsPanelOff { get; init; }

    /// <summary>True if this computer could not play the sound, so that it stays on the phone.</summary>
    public bool IsSoundOnPhoneOnly { get; init; }

    /// <summary>True if the desktop has no taskbar, because Android's launcher has not drawn it or has taken it away.</summary>
    public bool IsTaskbarMissing { get; init; }

    /// <summary>What became of the apps of the saved workspace, as far as that is known. Empty if there was nothing to restore.</summary>
    public IReadOnlyList<RestoredApp> Restored { get; init; } = [];

    /// <summary>How many apps are to be restored while that is going on.</summary>
    public int? Restoring { get; init; }

    /// <summary>When the phone last confirmed that it has saved the workspace.</summary>
    public DateTimeOffset? WorkspaceSavedAt { get; init; }

    /// <summary>True if the last change could not be saved on the phone.</summary>
    public bool IsWorkspaceUnsaved { get; init; }

    /// <summary>True if the phone does not show the desktop's own wallpaper. Then Android's is seen.</summary>
    public bool IsWallpaperMissing { get; init; }

    public bool IsPhoneLocked { get; init; }

    public bool IsPhoneAsleep { get; init; }

    /// <summary>Pictures drawn in the last second. Android sends one only when something changes.</summary>
    public int? FramesPerSecond { get; init; }

    public string? Renderer { get; init; }

    /// <summary>Hardware video decoder in use, or null if the processor does the work.</summary>
    public string? Decoder { get; init; }

    /// <summary>When the desktop became visible, not counting reconnections.</summary>
    public DateTimeOffset? RunningSince { get; init; }

    /// <summary>How often the connection was lost and found again.</summary>
    public int Reconnections { get; init; }

    /// <summary>Why the connection was lost the last time.</summary>
    public SessionError? LastInterruption { get; init; }

    public bool IsActive => Phase != SessionPhase.Ended;
}
