using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Workspaces;

namespace PixelDesktopBridge.Core.Session;

/// <summary>What the person wants from a session.</summary>
public sealed record SessionOptions
{
    public required ClientOptions Client { get; init; }

    /// <summary>Switch the phone's own screen off as soon as the desktop is visible on the computer.</summary>
    public bool StartsWithPanelOff { get; init; }

    /// <summary>The phone's power button switches only its screen off and on, so that the desktop goes on.</summary>
    public bool PowerButtonKeepsDesktop { get; init; }

    /// <summary>Lock the phone when the session ends for whatever reason.</summary>
    public bool LocksPhoneAtEnd { get; init; }

    /// <summary>Show Android's keyboard on the desktop although there is a real one.</summary>
    public bool ShowsOnScreenKeyboard { get; init; }

    /// <summary>What the person has chosen for the size of the desktop, for the saved workspace.</summary>
    public string? Resolution { get; init; }

    /// <summary>The same for the scale.</summary>
    public int? ScalePercent { get; init; }

    /// <summary>The apps and windows to begin with. Null for an empty desktop.</summary>
    public SavedWorkspace? Workspace { get; init; }

    /// <summary>
    /// Somebody asked for an empty desktop. After a restart of the phone Android itself puts windows of earlier desktops onto a new one, which are
    /// then minimized.
    /// </summary>
    public bool StartsEmpty { get; init; }

    /// <summary>A desktop window that is maximized covers the taskbar of Windows as well.</summary>
    public bool MaximizesToFullscreen { get; init; }
}

/// <summary>How long the steps of a session may take, and how often the phone is asked.</summary>
public sealed record SessionTimings
{
    public static SessionTimings Default { get; } = new();

    /// <summary>From starting the client until Android has created the display.</summary>
    public TimeSpan Display { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>From then on until Android has made it a desktop.</summary>
    public TimeSpan Desktop { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>How long to wait for the phone after the connection was lost. Enough for a restart of the phone.</summary>
    public TimeSpan Reconnect { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>A session that ran for this long worked. Only failures before count as failed attempts.</summary>
    public TimeSpan Stable { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>How long the client's window may take to close.</summary>
    public TimeSpan Close { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long Android may take to put an app onto the desktop before it is asked again.</summary>
    public TimeSpan Move { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>How long Android's launcher may take to put its taskbar onto the desktop, or to put it back.</summary>
    public TimeSpan Taskbar { get; init; } = TimeSpan.FromSeconds(12);

    /// <summary>Between two looks at the phone during a session.</summary>
    public TimeSpan Watch { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Between two looks at whether a taskbar that was there is still there.</summary>
    public TimeSpan TaskbarAgain { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>How long the desktop may take to follow its window. The client's own memory for sizes ends after 3 seconds.</summary>
    public TimeSpan Follow { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Between two looks at the desktop window: how large it is, and whether it has been maximized.</summary>
    public TimeSpan Maximize { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Between two looks at the phone while waiting for something to happen.</summary>
    public TimeSpan Wait { get; init; } = TimeSpan.FromSeconds(1);
}
