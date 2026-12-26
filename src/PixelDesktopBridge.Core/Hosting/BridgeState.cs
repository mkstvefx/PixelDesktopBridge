using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Workspaces;

namespace PixelDesktopBridge.Core.Hosting;

/// <summary>Where things stand, and with that what the person can do next.</summary>
public enum BridgeStage
{
    /// <summary>The ADB server has not answered yet.</summary>
    Starting,

    /// <summary>There is no working ADB server on this computer.</summary>
    NoAdb,

    NoPhone,

    /// <summary>The phone asks whether it may be used from this computer.</summary>
    Unauthorized,

    /// <summary>The phone is starting, or has not answered yet.</summary>
    Connecting,

    /// <summary>A desktop is not possible with this phone, or not over this connection.</summary>
    Unsupported,

    /// <summary>Floating windows have to be switched on once, which takes a restart of the phone.</summary>
    NeedsPreparation,

    /// <summary>
    /// The phone keeps its Desktop Mode back until a developer option is switched on. This application can do that, with a restart of the phone.
    /// </summary>
    NeedsDesktopOption,

    /// <summary>Everything is switched on, but the phone has not been restarted since.</summary>
    NeedsRestart,

    /// <summary>The phone restarts because this application has asked it to.</summary>
    Restarting,

    Ready,

    InSession,
}

/// <summary>A phone as this application knows it.</summary>
public sealed record ConnectedPhone(AdbDevice Device)
{
    /// <summary>Null until the phone has answered.</summary>
    public PhoneDetails? Details { get; init; }

    /// <summary>The desktop that is saved on it, if there is one.</summary>
    public SavedWorkspace? Workspace { get; init; }

    /// <summary>False for a phone that is expected back: it restarts, or its cable was pulled during a session.</summary>
    public bool IsConnected { get; init; } = true;

    public string Name =>
        Details is { Model.Length: > 0 } details ? details.Model
        : Device.Model.Length > 0 ? Device.Model
        : "Android phone";

    public IReadOnlyList<CompatibilityCheck> Checks => Details is null ? [] : Compatibility.Evaluate(Device, Details);
}

/// <summary>Everything the application shows, at one moment.</summary>
public sealed record BridgeState
{
    public BridgeStage Stage { get; init; } = BridgeStage.Starting;

    public IReadOnlyList<ConnectedPhone> Phones { get; init; } = [];

    /// <summary>The phone that everything else is about.</summary>
    public ConnectedPhone? Phone { get; init; }

    /// <summary>The session that runs, or the last one with this phone since it was connected.</summary>
    public SessionState? Session { get; init; }

    public string? AdbProblem { get; init; }

    /// <summary>The open desktop still uses settings from before the last change.</summary>
    public bool HasSettingsToApply { get; init; }
}
