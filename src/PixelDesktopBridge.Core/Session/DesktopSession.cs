using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Wallpapers;
using PixelDesktopBridge.Core.Workspaces;

namespace PixelDesktopBridge.Core.Session;

/// <summary>What a session works with.</summary>
public sealed record SessionServices(
    AdbClient Adb,
    DeviceMonitor Monitor,
    PhoneShell Shell,
    ClientInstallation Installation,
    ILoggerFactory Loggers)
{
    public SessionTimings Timings { get; init; } = SessionTimings.Default;

    /// <summary>The wallpaper of the desktop. Without one it shows Android's.</summary>
    public WallpaperStore? Wallpaper { get; init; }

    /// <summary>Where the phone keeps the workspace. Without it nothing is saved.</summary>
    public WorkspaceStorage? Workspaces { get; init; }

    /// <summary>
    /// Whether this computer has something that plays sound. Without it the client gives up a moment after the desktop is there, and another one has to
    /// open it again, which Android's own interface does not always survive.
    /// </summary>
    public Func<bool> CanPlaySound { get; init; } = () => true;
}

/// <summary>
/// One stay on the phone's desktop, from pressing Start until the phone is back to normal. Survives a lost connection: the phone
/// restores itself at once, and when it is back the desktop opens again with the same windows.
/// </summary>
public sealed partial class DesktopSession : IAsyncDisposable
{
    /// <summary>Attempts in a row that may fail before the session gives up.</summary>
    private const int MaxFailures = 3;

    private readonly SessionServices _services;
    private readonly SessionTimings _timings;
    private readonly string _serial;
    private readonly ILogger<DesktopSession> _logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _phoneScreenLock = new(1, 1);
    private readonly Lock _lock = new();
    private readonly Task _run;

    // Guarded by _lock.
    private SessionState _state = new();
    private SessionOptions _options;
    private TaskCompletionSource _optionsChanged = NewSignal();
    private WindowPlacement? _placement;
    private bool _isFullscreen;

    /// <summary>What the density was corrected for the last time.</summary>
    private (int Display, int Width, int Height, int Density) _corrected;
    private bool _wantsPanelOff;

    /// <summary>Counts how often the panel was switched, so that an answer from before does not count any more.</summary>
    private int _panelSwitches;
    private Guardian? _guardian;
    private ClientProcess? _client;

    // Used by the session's own flow only.
    /// <summary>What to bring back when the desktop opens, and otherwise the last look at it.</summary>
    private SavedWorkspace? _workspace;

    /// <summary>Apps that have had a window with a title bar during this session.</summary>
    private readonly HashSet<int> _hasHadWindow = [];

    // Guarded by _saving.
    private readonly SemaphoreSlim _saving = new(1, 1);
    private SavedWorkspace? _saved;
    private IReadOnlyList<SavedWindow> _notRestored = [];

    /// <summary>The wallpaper that the phone keeps with the workspace, and since when it is the one of the desktop.</summary>
    private (string? Checksum, DateTimeOffset? ChangedAt)? _keptWallpaper;

    /// <summary>Whether it is settled which wallpaper this desktop has, that on this computer or that of the saved workspace.</summary>
    private volatile bool _hasWallpaper;

    /// <summary>Until everything is back, what is on the desktop is not what the person wants to keep.</summary>
    private bool _isComplete;

    /// <summary>Whether the desktop was opened once more because the taskbar was missing.</summary>
    private bool _hasReplacedForTaskbar;
    private volatile bool _lacksDesktopDisplays;

    /// <summary>How often Android is asked to put the same window onto the desktop.</summary>
    private const int Moves = 3;
    private int? _bootCount;

    // Guarded by _phoneScreenLock.
    private ClientProcess? _phoneScreen;
    private bool _phoneScreenIsForUnlocking;

    private DesktopSession(SessionServices services, AdbDevice device, SessionOptions options)
    {
        _services = services;
        _timings = services.Timings;
        _serial = device.Serial;
        _options = options;
        _wantsPanelOff = options.StartsWithPanelOff;
        _workspace = options.Workspace;
        _placement = options.Client.Placement;
        _isFullscreen = options.Client.Fullscreen;
        _logger = services.Loggers.CreateLogger<DesktopSession>();
        _run = Task.Run(RunAsync);
    }

    /// <summary>Raised on a background thread after <see cref="State"/> has changed.</summary>
    public event EventHandler? Changed;

    public SessionState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    /// <summary>Completes when the session has ended and the phone is back to normal. Never fails.</summary>
    public Task Completion => _run;

    /// <summary>What the phone has confirmed to have saved of this desktop, or null if that has not happened yet.</summary>
    public SavedWorkspace? Saved => Volatile.Read(ref _saved);

    /// <summary>Where the desktop window is or was, for opening the next one in the same place.</summary>
    public WindowPlacement? Placement
    {
        get
        {
            ObserveWindow();
            lock (_lock)
            {
                return _placement;
            }
        }
    }

    public bool IsFullscreen
    {
        get
        {
            ObserveWindow();
            lock (_lock)
            {
                return _isFullscreen;
            }
        }
    }

    public static DesktopSession Start(SessionServices services, AdbDevice device, SessionOptions options)
    {
        if (device.Connection == AdbConnectionType.Network)
        {
            throw new ArgumentException("Sessions run over USB only.", nameof(device));
        }

        return new DesktopSession(services, device, options);
    }

    /// <summary>Closes the desktop and restores the phone. Completes when both is done.</summary>
    public async Task StopAsync()
    {
        SetPhase(SessionPhase.Stopping);
        await SaveAtEndAsync().ConfigureAwait(false);
        await _stop.CancelAsync().ConfigureAwait(false);
        await _run.ConfigureAwait(false);
    }

    /// <summary>
    /// Switches the phone's own screen off or on. The choice also holds after a reconnection. Returns false if the phone did not
    /// follow.
    /// </summary>
    public async Task<bool> SetPanelAsync(bool on, CancellationToken cancellationToken = default)
    {
        Guardian? guardian;
        lock (_lock)
        {
            _wantsPanelOff = !on;
            guardian = _state.Phase == SessionPhase.Running ? _guardian : null;
        }

        // Before the desktop is visible the choice is only remembered.
        return guardian is null || await SwitchPanelAsync(guardian, on, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Uses other options from now on. The desktop window closes and opens again if it has to; apps stay open.</summary>
    public async Task ApplyAsync(SessionOptions options, CancellationToken cancellationToken = default)
    {
        SessionOptions before;
        Guardian? guardian;
        PhoneDisplay? desktop;
        lock (_lock)
        {
            before = _options;
            _options = options;
            guardian = _guardian;
            desktop = _state.Phase == SessionPhase.Running ? _state.Desktop : null;
        }

        if (guardian is not null && before.LocksPhoneAtEnd != options.LocksPhoneAtEnd)
        {
            await guardian.SetLockAtEndAsync(options.LocksPhoneAtEnd, cancellationToken).ConfigureAwait(false);
        }

        if (guardian is not null && before.ShowsOnScreenKeyboard != options.ShowsOnScreenKeyboard)
        {
            await SetOnScreenKeyboardAsync(guardian, options, cancellationToken).ConfigureAwait(false);
        }

        if (guardian is not null && before.Client.FramesPerSecond != options.Client.FramesPerSecond)
        {
            await SetPaceAsync(guardian, options, cancellationToken).ConfigureAwait(false);
        }

        if (guardian is not null && before.PowerButtonKeepsDesktop != options.PowerButtonKeepsDesktop)
        {
            await SetPowerButtonAsync(guardian, options, cancellationToken).ConfigureAwait(false);
        }

        if (options.Client.Density != before.Client.Density && desktop is not null
            && SameWindow(before.Client with { Density = options.Client.Density }, options.Client))
        {
            await _services.Shell.SetDensityAsync(_serial, desktop.Id, DensityFor(desktop), cancellationToken).ConfigureAwait(false);
        }
        else if (!SameWindow(before.Client, options.Client))
        {
            lock (_lock)
            {
                _optionsChanged.TrySetResult();
            }
        }
    }

    /// <summary>Closes the desktop window and opens it again with a new display. Apps stay open.</summary>
    public void Reopen()
    {
        lock (_lock)
        {
            _optionsChanged.TrySetResult();
        }
    }

    /// <summary>Wakes a phone that was put to sleep with its power button. Its screen stays off if it was.</summary>
    public async Task WakePhoneAsync(CancellationToken cancellationToken = default)
    {
        bool wantsPanelOff;
        lock (_lock)
        {
            wantsPanelOff = _wantsPanelOff;
        }

        await _services.Shell.WakeAsync(_serial, cancellationToken).ConfigureAwait(false);
        if (wantsPanelOff)
        {
            await SetPanelAsync(on: false, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Shows the phone's own screen in a small window, so that a locked phone can be unlocked with this computer's keyboard. What
    /// is typed goes from that window to the phone; this application never sees it.
    /// </summary>
    public async Task ShowPhoneScreenAsync(CancellationToken cancellationToken = default)
    {
        await _phoneScreenLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_phoneScreen is { Exited.IsCompleted: false } open)
            {
                ClientWindow.Activate(open.Window);
                return;
            }

            Guardian? guardian;
            SessionState state;
            lock (_lock)
            {
                guardian = _guardian;
                state = _state;
            }

            if (guardian is not null && state.IsPanelOff)
            {
                // Android stops drawing the phone's own display while its panel is off.
                await SwitchPanelAsync(guardian, on: true, cancellationToken).ConfigureAwait(false);
            }

            await _services.Shell.WakeAsync(_serial, cancellationToken).ConfigureAwait(false);
            _phoneScreenIsForUnlocking = state.IsPhoneLocked;
            _phoneScreen = ClientProcess.Start(
                _services.Installation,
                ClientArguments.ForPhoneScreen(_serial, "Phone screen"),
                _services.Adb.Port,
                _services.Loggers.CreateLogger<ClientProcess>());
            _ = CleanUpWhenClosedAsync(_phoneScreen);
            await _services.Shell.AskToUnlockAsync(_serial, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _phoneScreenLock.Release();
        }

        async Task CleanUpWhenClosedAsync(ClientProcess process)
        {
            await process.Exited.ConfigureAwait(false);
            await ClosePhoneScreenAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Opens Android's page for the layout of the keyboard on the desktop.</summary>
    public async Task ShowKeyboardSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (State.Desktop is { } desktop)
        {
            await _services.Shell.ShowKeyboardSettingsAsync(_serial, desktop.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Gives every app that fills the desktop a window that can be moved and resized. Returns false if one did not get any.</summary>
    public async Task<bool> PutAppsIntoWindowsAsync(CancellationToken cancellationToken = default)
    {
        if (State.Desktop is not { } desktop)
        {
            return false;
        }

        PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, cancellationToken).ConfigureAwait(false);
        if (status.FindWindows(desktop.Id) is not { DeskId: { } desk } windows)
        {
            return false;
        }

        bool areDone = true;
        foreach (AppWindow window in windows.Windows.Where(w => w.IsFullscreen).Reverse())
        {
            areDone &= await MoveToDeskAsync(window.TaskId, desktop.Id, desk, cancellationToken).ConfigureAwait(false);
        }

        return areDone;
    }

    /// <summary>Brings the desktop window to the front.</summary>
    public bool ActivateWindow() => ClientWindow.Activate(GetWindow());

    /// <summary>Switches the desktop window between fullscreen and a normal window.</summary>
    public bool ToggleFullscreen() => ClientWindow.ToggleFullscreen(GetWindow());

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _stop.Dispose();
        _saving.Dispose();
        _phoneScreenLock.Dispose();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Whether two sets of options lead to the same window. Where it is and whether it is fullscreen can change any time.</summary>
    private static bool SameWindow(ClientOptions a, ClientOptions b) =>
        a with { Placement = null, Fullscreen = false } == b with { Placement = null, Fullscreen = false };

    private async Task RunAsync()
    {
        SessionError? error = null;
        int failures = 0;
        try
        {
            if (_services.Installation.FindMissingFiles() is { Count: > 0 } missing)
            {
                throw new SessionException(SessionFailure.Installation, "Parts of PixelDesktopBridge are missing. Install it again.", missing);
            }

            while (true)
            {
                long start = Stopwatch.GetTimestamp();
                SessionError problem;
                try
                {
                    await RunOnceAsync(_stop.Token).ConfigureAwait(false);
                    return;
                }
                catch (AdbException e)
                {
                    problem = new SessionError(
                        e.Failure == AdbFailure.DeviceGone ? SessionFailure.PhoneGone : SessionFailure.PhoneRefused, e.Message, []);
                }
                catch (SessionException e) when (e.Error.Kind == SessionFailure.Client)
                {
                    problem = e.Error;
                }

                LogInterrupted(problem.Kind, problem.Message);
                failures = Stopwatch.GetElapsedTime(start) >= _timings.Stable ? 1 : failures + 1;
                if (failures >= MaxFailures)
                {
                    error = problem;
                    return;
                }

                SetPhase(SessionPhase.Reconnecting);
                Update(s => s with { Reconnections = s.Reconnections + 1, LastInterruption = problem });
                await Task.Delay(_timings.Wait, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // Stopped on request.
        }
        catch (SessionException e)
        {
            error = e.Error;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A bug. The phone has been restored on the way here; say what happened instead of leaving a dead window behind.
            LogUnexpected(e);
            error = new SessionError(SessionFailure.Client, "The session ended because of an unexpected error.", [e.Message]);
        }
        finally
        {
            if (error is not null)
            {
                LogFailed(error.Kind, string.Join(" ", error.Details.Prepend(error.Message)));
            }

            Update(s => s with { Phase = SessionPhase.Ended, Error = error });
        }
    }

    /// <summary>
    /// From a connected phone to a restored one. Returns when the person has closed the window; everything else that ends it is
    /// an exception.
    /// </summary>
    private async Task RunOnceAsync(CancellationToken stop)
    {
        await WaitForPhoneAsync(stop).ConfigureAwait(false);
        await using Guardian guardian = await Guardian
            .StartAsync(_services.Adb, _serial, _services.Loggers.CreateLogger<Guardian>(), stop).ConfigureAwait(false);
        guardian.Reported += OnGuardianReported;
        lock (_lock)
        {
            _guardian = guardian;
        }

        try
        {
            await PrepareAsync(guardian, stop).ConfigureAwait(false);
            await WaitForUnlockAsync(guardian, stop).ConfigureAwait(false);
            await ShowDesktopsAsync(guardian, stop).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                _guardian = null;
            }

            await ClosePhoneScreenAsync().ConfigureAwait(false);
            guardian.Reported -= OnGuardianReported;
            bool isRestored = await guardian.EndAsync().ConfigureAwait(false);
            LogRestored(isRestored);
        }
    }

    /// <summary>One desktop window after the other, until the person closes one.</summary>
    private async Task ShowDesktopsAsync(Guardian guardian, CancellationToken stop)
    {
        bool isSecondTry = false;
        bool goesOn = true;
        while (goesOn)
        {
            try
            {
                // Again with other options, if they have changed.
                goesOn = await ShowDesktopAsync(guardian, stop).ConfigureAwait(false);
                isSecondTry = false;
            }
            catch (SessionException e) when (e.Error.Kind == SessionFailure.NoDesktop && !isSecondTry)
            {
                // Seen once on a very slow phone, right after a restart: Android overlooked the display. A new one may do.
                isSecondTry = true;
                LogOverlooked(string.Join("; ", e.Error.Details));
            }
        }
    }

    private async Task WaitForPhoneAsync(CancellationToken stop)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(_timings.Reconnect);
        try
        {
            PhoneDetails? details = null;
            while (details is not { IsStarted: true })
            {
                await _services.Monitor.WaitForAsync(s => s.Devices.Any(d => d.Serial == _serial && d.IsOnline), deadline.Token).ConfigureAwait(false);
                details = await TryGetDetailsAsync(deadline.Token).ConfigureAwait(false);
                if (details is not { IsStarted: true })
                {
                    // It is restarting, or the cable is still being plugged in.
                    await Task.Delay(_timings.Wait, deadline.Token).ConfigureAwait(false);
                }
            }

            _bootCount = details.BootCount;
        }
        catch (OperationCanceledException e) when (!stop.IsCancellationRequested)
        {
            throw new SessionException(SessionFailure.PhoneGone, "The phone is no longer connected.", null, e);
        }
    }

    private async Task<PhoneDetails?> TryGetDetailsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _services.Shell.GetDetailsAsync(_serial, cancellationToken).ConfigureAwait(false);
        }
        catch (AdbException e)
        {
            LogNoStatus(e.Message);
            return null;
        }
    }

    private async Task PrepareAsync(Guardian guardian, CancellationToken stop)
    {
        SessionOptions options = GetOptions();
        await guardian.SetLockAtEndAsync(options.LocksPhoneAtEnd, stop).ConfigureAwait(false);

        // Awake while it charges from any source.
        await guardian.SetAsync("global", "stay_on_while_plugged_in", "7", stop).ConfigureAwait(false);

        // Otherwise Android would copy the phone's screen to the new display.
        await guardian.SetAsync("secure", "mirror_built_in_display", "0", stop).ConfigureAwait(false);
        await SetOnScreenKeyboardAsync(guardian, options, stop).ConfigureAwait(false);
        await SetPaceAsync(guardian, options, stop).ConfigureAwait(false);
        if (options.PowerButtonKeepsDesktop)
        {
            await SetPowerButtonAsync(guardian, options, stop).ConfigureAwait(false);
        }

        PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, stop).ConfigureAwait(false);
        if (status.IsAsleep)
        {
            await _services.Shell.WakeAsync(_serial, stop).ConfigureAwait(false);
        }
    }

    private static Task<bool> SetOnScreenKeyboardAsync(Guardian guardian, SessionOptions options, CancellationToken cancellationToken) =>
        guardian.SetAsync("secure", "show_ime_with_hard_keyboard", options.ShowsOnScreenKeyboard ? "1" : "0", cancellationToken);

    /// <summary>
    /// Android draws all displays at the pace of the phone's own screen, whether that is on or off. To save power it slows that one
    /// down when nobody touches it, and with it the desktop.
    /// </summary>
    private static async Task SetPaceAsync(Guardian guardian, SessionOptions options, CancellationToken cancellationToken)
    {
        string rate = options.Client.FramesPerSecond > 60 ? "120" : "60";
        await guardian.SetAsync("system", "peak_refresh_rate", rate, cancellationToken).ConfigureAwait(false);
        await guardian.SetAsync("system", "min_refresh_rate", rate, cancellationToken).ConfigureAwait(false);
    }

    private async Task SetPowerButtonAsync(Guardian guardian, SessionOptions options, CancellationToken cancellationToken)
    {
        if (!await guardian.SetPowerButtonAsync(options.PowerButtonKeepsDesktop, cancellationToken).ConfigureAwait(false))
        {
            LogPowerButtonRefused();
        }
    }

    /// <summary>
    /// Android creates no desktop on a display that is connected while the phone is locked. And if one is connected while the lock screen is just
    /// going away, Android's own interface can crash, which locks the phone again. So it has to be unlocked twice in a row.
    /// </summary>
    private async Task WaitForUnlockAsync(Guardian guardian, CancellationToken stop)
    {
        bool hasAsked = false;
        bool isSettled = true;
        while (true)
        {
            int switches = CountPanelSwitches();
            PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, stop).ConfigureAwait(false);
            Observe(status, null, switches);
            if (!status.IsLocked && isSettled)
            {
                break;
            }

            isSettled = !status.IsLocked;
            if (isSettled)
            {
                // Just unlocked: only wait and look again.
            }
            else if (!hasAsked)
            {
                // Removes a lock screen without protection, and brings up the PIN pad of one with protection.
                hasAsked = true;
                await _services.Shell.AskToUnlockAsync(_serial, stop).ConfigureAwait(false);
            }
            else
            {
                SetPhase(SessionPhase.WaitingForUnlock);
            }

            if (await Task.WhenAny(guardian.Ended, Task.Delay(_timings.Wait, stop)).ConfigureAwait(false) == guardian.Ended)
            {
                throw new AdbException(AdbFailure.DeviceGone, "The connection to the phone was lost.");
            }

            stop.ThrowIfCancellationRequested();
        }

        await ClosePhoneScreenAsync().ConfigureAwait(false);
    }

    /// <summary>One client from start to end. Returns true if another one with other options should follow.</summary>
    private async Task<bool> ShowDesktopAsync(Guardian guardian, CancellationToken stop)
    {
        ClientOptions options;
        Task optionsChanged;
        lock (_lock)
        {
            _optionsChanged = NewSignal();
            optionsChanged = _optionsChanged.Task;
            options = _options.Client with { Fullscreen = _isFullscreen };
            if (_state.IsSoundOnPhoneOnly)
            {
                options = options with { Audio = AudioTarget.Phone };
            }

            options = options with { Placement = _placement is null ? null : Fit(_placement, options) };
        }

        SetPhase(SessionPhase.Starting);
        if (options.Audio == AudioTarget.Computer)
        {
            await PrepareVolumeAsync(stop).ConfigureAwait(false);
        }

        if (options.Audio != AudioTarget.Phone && !_services.CanPlaySound())
        {
            LogNoSoundOutput();
            Update(s => s with { IsSoundOnPhoneOnly = true });
            options = options with { Audio = AudioTarget.Phone };
        }

        await using ClientProcess client = StartClient(options);
        client.Reported += OnClientReported;
        lock (_lock)
        {
            _client = client;
        }

        // Everything below ends as soon as the window or the connection to the phone is gone.
        using var alive = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Task ending = CancelWhenOverAsync(client, guardian, alive);
        Task papering = Task.CompletedTask;
        try
        {
            int display = await WaitAsync(client.Display, _timings.Display, "The phone did not create a display in time.", alive.Token).ConfigureAwait(false);
            int desk = await WaitForDesktopAsync(display, alive.Token).ConfigureAwait(false);
            papering = ShowWallpaperAsync(display, alive.Token);
            await WaitAsync(FirstPictureAsync(client), _timings.Display, "The phone did not send a picture in time.", alive.Token).ConfigureAwait(false);
            SetPhase(SessionPhase.Running);
            Update(s => s with { RunningSince = s.RunningSince ?? DateTimeOffset.Now });

            bool wantsPanelOff;
            lock (_lock)
            {
                wantsPanelOff = _wantsPanelOff;
            }

            if (wantsPanelOff)
            {
                await SwitchPanelAsync(guardian, on: false, alive.Token).ConfigureAwait(false);
            }

            await RestoreWorkspaceAsync(display, desk, alive.Token).ConfigureAwait(false);
            var sizes = new SizeWatch(_timings.Follow, TimeProvider.System);
            Task filling = FillScreenAsync(sizes, alive.Token);
            await WatchAsync(display, options.FollowsWindow ? sizes : null, optionsChanged, alive.Token).ConfigureAwait(false);
            await alive.CancelAsync().ConfigureAwait(false);
            await filling.ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            if (!client.Exited.IsCompleted)
            {
                throw new AdbException(AdbFailure.DeviceGone, "The connection to the phone was lost.");
            }

            ClientExit exit = await client.Exited.ConfigureAwait(false);
            switch (exit.End)
            {
                case ClientEnd.Closed:
                    SetPhase(SessionPhase.Stopping);
                    return false;
                case ClientEnd.Disconnected:
                    throw new AdbException(AdbFailure.DeviceGone, "The phone was disconnected.");
                case ClientEnd.Failed when exit.FailedToPlaySound && options.Audio != AudioTarget.Phone:
                    LogNoSound();
                    Update(s => s with { IsSoundOnPhoneOnly = true });
                    return true;
                default:
                    throw new SessionException(SessionFailure.Client, "The desktop window closed because of an error.", exit.Errors);
            }
        }
        finally
        {
            ObserveWindow();
            lock (_lock)
            {
                _client = null;
            }

            client.Reported -= OnClientReported;
            await client.CloseAsync(_timings.Close).ConfigureAwait(false);
            await ending.ConfigureAwait(false);
            await papering.ConfigureAwait(false);
            Update(s => s with { Desktop = null, Windows = [], FramesPerSecond = null, IsWallpaperMissing = false });
        }
    }

    /// <summary>
    /// A saved desktop brings its wallpaper along, unless somebody has chosen another one on this computer since. That matters when the phone
    /// is connected to another computer, or to one that was set up anew.
    /// </summary>
    private async Task TakeWallpaperAsync(WallpaperStore store, CancellationToken alive)
    {
        if (_hasWallpaper)
        {
            return;
        }

        try
        {
            if (GetOptions().Workspace is { } workspace && _services.Workspaces is { } storage && !(store.ChangedAt > workspace.SavedAt) && store.Checksum != workspace.Wallpaper)
            {
                if (workspace.Wallpaper is not { } checksum)
                {
                    store.Reset();
                }
                else if (await storage.LoadWallpaperAsync(_serial, checksum, cancellationToken: alive).ConfigureAwait(false) is { } picture)
                {
                    store.Choose(picture);
                }
            }

            _hasWallpaper = true;
        }
        catch (Exception e) when (e is AdbException or IOException or UnauthorizedAccessException)
        {
            LogNoWallpaper(e.Message);
        }
        catch (OperationCanceledException)
        {
            // The desktop is closing, and the next one tries again.
        }
    }

    /// <summary>Puts a copy of the wallpaper next to the workspace, if it is another one than the last time.</summary>
    private async Task<string?> KeepWallpaperAsync(WorkspaceStorage storage, CancellationToken cancellationToken)
    {
        if (_services.Wallpaper is not { } store || !_hasWallpaper)
        {
            return _workspace?.Wallpaper;
        }

        DateTimeOffset? changedAt = store.ChangedAt;
        if (_keptWallpaper is not { } kept || kept.ChangedAt != changedAt)
        {
            string? checksum = store.IsChosen
                ? await storage.SaveWallpaperAsync(_serial, store.Read(), cancellationToken: cancellationToken).ConfigureAwait(false)
                : null;
            _keptWallpaper = kept = (checksum, changedAt);
        }

        return kept.Checksum;
    }

    /// <summary>
    /// Shows the desktop's own wallpaper for as long as the desktop is there, and another one when somebody has chosen it. A desktop
    /// with the wrong wallpaper is better than none, so nothing here ends the session.
    /// </summary>
    private async Task ShowWallpaperAsync(int display, CancellationToken alive)
    {
        if (_services.Wallpaper is not { } store)
        {
            return;
        }

        await TakeWallpaperAsync(store, alive).ConfigureAwait(false);
        using var changes = new SemaphoreSlim(1);
        void OnChanged(object? sender, EventArgs e) => changes.Release();
        store.Changed += OnChanged;
        try
        {
            for (int failures = 0; failures < MaxFailures; failures++)
            {
                try
                {
                    await using DesktopWallpaper wallpaper = await DesktopWallpaper
                        .StartAsync(_services.Adb, _serial, _services.Installation.ServerPath, display, alive).ConfigureAwait(false);
                    changes.Release(); // This one has not shown any yet.
                    while (true)
                    {
                        Task change = changes.WaitAsync(alive);
                        if (await Task.WhenAny(change, wallpaper.Ended).ConfigureAwait(false) != change)
                        {
                            throw new AdbException(AdbFailure.DeviceGone, "The connection to the phone is over.");
                        }

                        await change.ConfigureAwait(false);
                        while (await changes.WaitAsync(0, alive).ConfigureAwait(false))
                        {
                            // Of several changes only the last one matters.
                        }

                        await wallpaper.ShowAsync(store.Read(), alive).ConfigureAwait(false);
                        Update(s => s with { IsWallpaperMissing = false });
                        LogWallpaper();
                    }
                }
                catch (Exception e) when (e is AdbException or IOException or UnauthorizedAccessException)
                {
                    LogNoWallpaper(e.Message);
                    await Task.Delay(_timings.Wait, alive).ConfigureAwait(false);
                }
            }

            Update(s => s with { IsWallpaperMissing = true });
        }
        catch (OperationCanceledException)
        {
            // The desktop is closing.
        }
        finally
        {
            store.Changed -= OnChanged;
        }
    }

    /// <summary>A desktop with quiet sound is better than none, so nothing here ends the session.</summary>
    private async Task PrepareVolumeAsync(CancellationToken stop)
    {
        try
        {
            if (await _services.Shell.PrepareComputerVolumeAsync(_serial, stop).ConfigureAwait(false))
            {
                LogVolumeSet();
            }
        }
        catch (AdbException e)
        {
            LogVolumeNotSet(e.Message);
        }
    }

    /// <summary>Gives the window the shape of the desktop, so that there are no black bars.</summary>
    internal static WindowPlacement Fit(WindowPlacement placement, ClientOptions options) =>
        options.FollowsWindow ? placement : placement with { Height = (int)Math.Round((double)placement.Width * options.Height / options.Width) };

    private ClientProcess StartClient(ClientOptions options)
    {
        try
        {
            return ClientProcess.Start(
                _services.Installation,
                ClientArguments.ForDesktop(_serial, options),
                _services.Adb.Port,
                _services.Loggers.CreateLogger<ClientProcess>());
        }
        catch (Win32Exception e)
        {
            throw new SessionException(SessionFailure.Client, "scrcpy, which shows the desktop, could not be started.", [e.Message], e);
        }
    }

    private static async Task CancelWhenOverAsync(ClientProcess client, Guardian guardian, CancellationTokenSource alive)
    {
        await Task.WhenAny(client.Exited, guardian.Ended).ConfigureAwait(false);
        await alive.CancelAsync().ConfigureAwait(false);
    }

    private static async Task<bool> FirstPictureAsync(ClientProcess client)
    {
        await client.FirstPicture.ConfigureAwait(false);
        return true;
    }

    private static async Task<T> WaitAsync<T>(Task<T> task, TimeSpan timeout, string complaint, CancellationToken alive)
    {
        try
        {
            return await task.WaitAsync(timeout, alive).ConfigureAwait(false);
        }
        catch (TimeoutException e)
        {
            throw new SessionException(SessionFailure.Client, complaint, null, e);
        }
        catch (OperationCanceledException) when (!alive.IsCancellationRequested)
        {
            // The client has ended a moment ago; its end is about to be noticed.
            await Task.Delay(Timeout.Infinite, alive).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Waits until Android's own window manager says that the display is a desktop with floating windows, and returns the number
    /// of the desk. Nothing else counts as a desktop.
    /// </summary>
    private async Task<int> WaitForDesktopAsync(int display, CancellationToken alive)
    {
        long since = Stopwatch.GetTimestamp();
        while (true)
        {
            int switches = CountPanelSwitches();
            PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, alive).ConfigureAwait(false);
            Observe(status, display, switches);
            DisplayWindows? windows = status.FindWindows(display);
            if (windows is { IsDesktop: true, DeskId: { } desk })
            {
                LogDesktop(display, desk);
                return desk;
            }

            if (_lacksDesktopDisplays)
            {
                throw new SessionException(
                    SessionFailure.NoDesktopDisplays,
                    "This Android opens its desktop only on a monitor that is connected to the phone. Android 17 can open it on this computer.",
                    []);
            }

            if (status.IsLocked)
            {
                // Locked again in between. Android goes on once the phone is unlocked.
                SetPhase(SessionPhase.WaitingForUnlock);
                since = Stopwatch.GetTimestamp();
            }
            else
            {
                SetPhase(SessionPhase.Starting);
                if (Stopwatch.GetElapsedTime(since) > _timings.Desktop)
                {
                    PhoneDisplay? seen = status.FindDisplay(display);
                    throw new SessionException(
                        SessionFailure.NoDesktop,
                        "Android did not turn the display into a desktop.",
                        [$"display: {(seen is null ? "missing" : $"{seen.Width}x{seen.Height}, can host apps: {seen.CanHostTasks}, may be a desktop: {seen.AllowsDesktop}")}",
                         $"windows: {windows?.DefaultWindowingMode ?? "unknown"}, desk: {windows?.DeskId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}"]);
                }
            }

            await Task.Delay(_timings.Wait / 2, alive).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Brings the apps of the saved workspace, or of the desktop before an interruption, back into their windows. Apps that still run
    /// on the phone's own screen are not started anew. A desktop without some of them is better than none, so only the end of the connection ends this.
    /// </summary>
    private async Task RestoreWorkspaceAsync(int display, int desk, CancellationToken alive)
    {
        _isComplete = false;
        if (_workspace is { Windows.Count: > 0 } workspace)
        {
            LogRestoring(workspace.Windows.Count);
            Update(s => s with { Restoring = workspace.Windows.Count, Restored = [] });
            try
            {
                var restorer = new WorkspaceRestorer(_services, _serial, _logger);
                _notRestored = await restorer
                    .RestoreAsync(workspace, display, app => Update(s => s with { Restored = [.. s.Restored, app] }), alive).ConfigureAwait(false);
            }
            catch (AdbException e) when (e.Failure != AdbFailure.DeviceGone)
            {
                LogNotRestored(e.Message);
                _notRestored = [.. workspace.Windows.Select(w => w with { IsActive = false, IsWaiting = true })];
                await MoveRunningAppsAsync(workspace, display, desk, alive).ConfigureAwait(false);
            }
            finally
            {
                Update(s => s with { Restoring = null });
            }

            // What was in fullscreen is there because somebody wanted it to be.
            PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, alive).ConfigureAwait(false);
            _hasHadWindow.UnionWith(status.FindWindows(display)?.Windows.Where(w => w.IsFullscreen).Select(w => w.TaskId) ?? []);
        }
        else if (GetOptions().StartsEmpty)
        {
            try
            {
                await new WorkspaceRestorer(_services, _serial, _logger).TidyAsync(display, alive).ConfigureAwait(false);
            }
            catch (AdbException e) when (e.Failure != AdbFailure.DeviceGone)
            {
                LogNotEmpty(e.Message);
            }
        }

        _isComplete = true;
    }

    /// <summary>The simple way, for a phone on which our own program does not work.</summary>
    private async Task MoveRunningAppsAsync(SavedWorkspace workspace, int display, int desk, CancellationToken alive)
    {
        PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, alive).ConfigureAwait(false);
        HashSet<int> elsewhere = [.. status.Windows.Where(d => d.DisplayId != display).SelectMany(d => d.Windows).Select(w => w.TaskId)];
        foreach (SavedWindow window in workspace.Windows.Reverse().Where(w => elsewhere.Contains(w.Task)))
        {
            await MoveToDeskAsync(window.Task, display, desk, alive).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Remembers what is on the desktop, and saves it on the phone if anything has changed. A desktop that has not had a window yet does not
    /// replace the one that was saved before.
    /// </summary>
    private async Task CheckpointAsync(PhoneStatus status, int display, CancellationToken cancellationToken)
    {
        if (!_isComplete || status.IsLocked || status.FindWindows(display) is not { IsDesktop: true } windows || status.FindDisplay(display) is not { Width: > 0, Height: > 0 } desktop)
        {
            return;
        }

        await _saving.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SavedWorkspace now = SavedWorkspace.Capture(windows, desktop);
            _notRestored = [.. _notRestored.Where(w => now.Windows.All(n => n.Package != w.Package))];
            SessionOptions options = GetOptions();
            now = now with
            {
                SavedAt = DateTimeOffset.Now,
                BootCount = _bootCount,
                Resolution = options.Resolution,
                ScalePercent = options.ScalePercent,
                Windows = [.. now.Windows.Concat(_notRestored).Take(SavedWorkspace.MostWindows)],
            };
            _workspace = now with { Wallpaper = _workspace?.Wallpaper };
            if (_services.Workspaces is not { } storage || (_saved is null && now.Windows.Count == 0))
            {
                return;
            }

            try
            {
                _workspace = now = now with { Wallpaper = await KeepWallpaperAsync(storage, cancellationToken).ConfigureAwait(false) };
                if (_saved?.IsSameAs(now) == true)
                {
                    return;
                }

                await storage.SaveAsync(_serial, now, cancellationToken: cancellationToken).ConfigureAwait(false);
                _saved = now;
                Update(s => s with { WorkspaceSavedAt = now.SavedAt, IsWorkspaceUnsaved = false });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or AdbException { Failure: not AdbFailure.DeviceGone })
            {
                LogNotSaved(e.Message);
                Update(s => s with { IsWorkspaceUnsaved = true });
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    /// <summary>One more look before the desktop is closed. A phone that does not answer does not keep anybody from closing it.</summary>
    private async Task SaveAtEndAsync()
    {
        if (State.Desktop is not { } desktop)
        {
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        deadline.CancelAfter(_timings.Close);
        try
        {
            PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, deadline.Token).ConfigureAwait(false);
            await CheckpointAsync(status, desktop.Id, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is AdbException or OperationCanceledException)
        {
            LogNotSaved(e.Message);
        }
    }

    /// <summary>
    /// Android skips such a request without a word while it is busy with another window. So this waits for each window, and asks again.
    /// </summary>
    private async Task<bool> MoveToDeskAsync(int taskId, int display, int desk, CancellationToken alive)
    {
        for (int i = 0; i < Moves; i++)
        {
            await _services.Shell.MoveToDeskAsync(_serial, taskId, desk, alive).ConfigureAwait(false);
            long since = Stopwatch.GetTimestamp();
            do
            {
                PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, alive).ConfigureAwait(false);
                if (status.FindWindows(display)?.Windows.Any(w => w.TaskId == taskId && w.DeskId == desk) == true)
                {
                    return true;
                }

                await Task.Delay(_timings.Wait / 4, alive).ConfigureAwait(false);
            }
            while (Stopwatch.GetElapsedTime(since) < _timings.Move);
        }

        return false;
    }

    /// <summary>
    /// Puts windows that Android has left next to the desk onto it. Only those that were there at the last look too: a window
    /// that is just opening may be on its way. An app that opens in fullscreen gets a window as well, but only once: from then on
    /// it is in fullscreen because somebody wants it to be.
    /// </summary>
    /// <returns>Whether to look again soon.</returns>
    private async Task<bool> FindLostWindowsAsync(DisplayWindows? windows, Dictionary<int, int> looks, CancellationToken alive)
    {
        _hasHadWindow.UnionWith(windows?.Windows.Where(w => w.IsFreeform).Select(w => w.TaskId) ?? []);
        AppWindow[] lost = [.. windows?.Windows.Where(w => w.IsLost || (w.IsFullscreen && !_hasHadWindow.Contains(w.TaskId))) ?? []];
        foreach (int found in looks.Keys.Except(lost.Select(w => w.TaskId)).ToArray())
        {
            looks.Remove(found);
        }

        foreach (AppWindow window in lost.Reverse())
        {
            int look = looks[window.TaskId] = looks.GetValueOrDefault(window.TaskId) + 1;
            if (look is > 1 and <= 1 + Moves && windows?.DeskId is { } desk)
            {
                if (window.IsFullscreen)
                {
                    LogFullscreenWindow(desk);
                }
                else
                {
                    LogLostWindow(desk);
                }

                await _services.Shell.MoveToDeskAsync(_serial, window.TaskId, desk, alive).ConfigureAwait(false);
            }
        }

        return looks.Values.Any(l => l <= Moves);
    }

    /// <summary>Keeps the state up to date. Returns when other options are to be used.</summary>
    private async Task WatchAsync(int display, SizeWatch? sizes, Task optionsChanged, CancellationToken alive)
    {
        var lost = new Dictionary<int, int>();
        long? missingSince = null; // the first look at which it was not there
        long? looked = null; // when it was there
        bool hasHadTaskbar = false;
        bool hasRestartedLauncher = false;
        TimeSpan patience = _hasReplacedForTaskbar ? _timings.Taskbar / 2 : _timings.Taskbar; // The launcher is no longer busy with starting.
        while (true)
        {
            TimeSpan pause = _timings.Watch;
            ObserveWindow(); // Once somebody has closed it there is nothing left to look at.
            try
            {
                int switches = CountPanelSwitches();
                long asked = Stopwatch.GetTimestamp();
                PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, alive).ConfigureAwait(false);
                Observe(status, display, switches);
                if (status.FindDisplay(display) is { } desktop && sizes?.HasMissedChange(desktop, asked) == true)
                {
                    LogMissedSize(desktop.Width, desktop.Height);
                    ClientWindow.RepeatSize(GetWindow());
                }

                DisplayWindows? windows = status.FindWindows(display);
                await CheckpointAsync(status, display, alive).ConfigureAwait(false);
                bool isMoving = await FindLostWindowsAsync(windows, lost, alive).ConfigureAwait(false);
                await CorrectDensityAsync(status.FindDisplay(display), alive).ConfigureAwait(false);
                pause = await IsStillUnlockingAsync(status).ConfigureAwait(false) || isMoving ? _timings.Wait : _timings.Watch;
                if (status.IsLocked)
                {
                    missingSince = null; // There is no taskbar while the phone is locked.
                    looked = null;
                }
                else
                {
                    // One that is there seldom goes away, and the phone has better things to do than to list all its windows.
                    if (looked is not { } last || Stopwatch.GetElapsedTime(last) >= _timings.TaskbarAgain)
                    {
                        looked = await _services.Shell.HasTaskbarAsync(_serial, display, alive).ConfigureAwait(false) ? Stopwatch.GetTimestamp() : null;
                    }

                    bool isThere = looked is not null;
                    hasHadTaskbar |= isThere;
                    missingSince = isThere ? null : missingSince ?? Stopwatch.GetTimestamp();
                    bool isMissing = missingSince is { } since && Stopwatch.GetElapsedTime(since) > patience;
                    bool isEmpty = windows is { Windows.Count: 0 };
                    if (isMissing && !_hasReplacedForTaskbar && (isEmpty || (hasRestartedLauncher && !hasHadTaskbar)))
                    {
                        // A new display gets a taskbar. If no app is open there is nothing to lose, and the launcher would be no help:
                        // since the second quarterly release of Android 17 it seldom gives an empty desktop another one.
                        alive.ThrowIfCancellationRequested(); // Somebody may be closing it at this moment.
                        _hasReplacedForTaskbar = true;
                        LogNoTaskbar();
                        return;
                    }

                    if (isMissing && !hasRestartedLauncher)
                    {
                        // Android's launcher sometimes removes the taskbar and does not bring it back. It does when it starts anew,
                        // and nobody is interrupted: the windows stay.
                        hasRestartedLauncher = true;
                        LogRestartingLauncher(hasHadTaskbar);
                        await _services.Shell.RestartLauncherAsync(_serial, alive).ConfigureAwait(false);
                        missingSince = Stopwatch.GetTimestamp();
                        patience = _timings.Taskbar * 2; // A busy phone needs a while to start the launcher.
                        isMissing = false;
                    }

                    // Somebody may be at work on a desktop that has had one, so that is for them to decide.
                    if (isMissing && !State.IsTaskbarMissing)
                    {
                        LogTaskbarMissing(hasHadTaskbar);
                    }

                    pause = isThere || isMissing ? pause : _timings.Wait;
                    Update(s => s with { IsTaskbarMissing = isMissing });
                }
            }
            catch (AdbException e) when (e.Failure is AdbFailure.Timeout or AdbFailure.Protocol)
            {
                // A busy phone. If the connection is broken the guardian will notice.
                LogNoStatus(e.Message);
            }

            if (await Task.WhenAny(optionsChanged, Task.Delay(pause, alive)).ConfigureAwait(false) == optionsChanged)
            {
                await RememberWindowsAsync(display, alive).ConfigureAwait(false);
                return;
            }

            alive.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// A density that was chosen during the session takes precedence over the one that scrcpy sets together with the size. The part on
    /// the phone lowers it when the window gets too small for it. This raises it again when there is room. A phone that insists on
    /// another density is asked once: every change makes Android draw everything anew.
    /// </summary>
    private async Task CorrectDensityAsync(PhoneDisplay? desktop, CancellationToken alive)
    {
        if (desktop is { Density: > 0, Width: > 0, Height: > 0 } && DensityFor(desktop) is int density && density != desktop.Density
            && _corrected != (desktop.Id, desktop.Width, desktop.Height, density))
        {
            _corrected = (desktop.Id, desktop.Width, desktop.Height, density);
            LogDensity(desktop.Width, desktop.Height, desktop.Density, density);
            await _services.Shell.SetDensityAsync(_serial, desktop.Id, density, alive).ConfigureAwait(false);
        }
    }

    private int DensityFor(PhoneDisplay desktop) => ClientOptions.LimitDensity(GetOptions().Client.Density, desktop.Width, desktop.Height);

    /// <summary>One more look before the display is replaced, for apps that were opened since the last one.</summary>
    private async Task RememberWindowsAsync(int display, CancellationToken alive)
    {
        try
        {
            PhoneStatus status = await _services.Shell.GetStatusAsync(_serial, alive).ConfigureAwait(false);
            await CheckpointAsync(status, display, alive).ConfigureAwait(false);
        }
        catch (AdbException e) when (e.Failure is AdbFailure.Timeout or AdbFailure.Protocol)
        {
            LogNoStatus(e.Message);
        }
    }

    private int CountPanelSwitches()
    {
        lock (_lock)
        {
            return _panelSwitches;
        }
    }

    private async Task<bool> SwitchPanelAsync(Guardian guardian, bool on, CancellationToken cancellationToken)
    {
        bool isDone = await guardian.SetPanelAsync(on, cancellationToken).ConfigureAwait(false);
        if (isDone)
        {
            Update(s =>
            {
                _panelSwitches++;
                return s with { IsPanelOff = !on };
            });
        }
        else
        {
            LogPanelRefused(on);
            lock (_lock)
            {
                _wantsPanelOff = false;
            }
        }

        return isDone;
    }

    /// <summary>Closes the window with the phone's own screen if it is open, and switches the panel off again if it was.</summary>
    private async Task ClosePhoneScreenAsync()
    {
        await _phoneScreenLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_phoneScreen is null)
            {
                return;
            }

            await _phoneScreen.CloseAsync(_timings.Close).ConfigureAwait(false);
            await _phoneScreen.DisposeAsync().ConfigureAwait(false);
            _phoneScreen = null;
        }
        finally
        {
            _phoneScreenLock.Release();
        }

        Guardian? guardian;
        lock (_lock)
        {
            guardian = _wantsPanelOff && _state.Phase == SessionPhase.Running ? _guardian : null;
        }

        if (guardian is not null)
        {
            try
            {
                await SwitchPanelAsync(guardian, on: false, CancellationToken.None).ConfigureAwait(false);
            }
            catch (AdbException e)
            {
                LogNoStatus(e.Message);
            }
        }
    }

    /// <summary>Closes the window with the phone's own screen once it has served its purpose. Returns whether it is still open.</summary>
    private async Task<bool> IsStillUnlockingAsync(PhoneStatus status)
    {
        await _phoneScreenLock.WaitAsync().ConfigureAwait(false);
        bool isOpen = _phoneScreen is not null && _phoneScreenIsForUnlocking;
        _phoneScreenLock.Release();
        if (isOpen && !status.IsLocked)
        {
            await ClosePhoneScreenAsync().ConfigureAwait(false);
            return false;
        }

        return isOpen;
    }

    private void OnGuardianReported(GuardianEvent report)
    {
        if (report == GuardianEvent.PanelOn)
        {
            lock (_lock)
            {
                _wantsPanelOff = false;
            }

            Update(s =>
            {
                _panelSwitches++;
                return s with { IsPanelOff = false };
            });
        }
        else if (report == GuardianEvent.PowerButton)
        {
            _ = FollowPowerButtonAsync();
        }
    }

    /// <summary>What the button does on any phone, except that the phone stays awake and the desktop with it.</summary>
    private async Task FollowPowerButtonAsync()
    {
        SessionState state = State;
        if (state.Phase != SessionPhase.Running || state.IsPhoneAsleep)
        {
            return; // Android itself has lit the screen of a phone that was asleep.
        }

        try
        {
            await SetPanelAsync(on: state.IsPanelOff, _stop.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is AdbException or OperationCanceledException or ObjectDisposedException)
        {
            LogNoStatus(e.Message);
        }
    }

    private void OnClientReported(ClientMessage message)
    {
        switch (message)
        {
            case ClientMessage.FrameRate rate:
                Update(s => s with { FramesPerSecond = rate.FramesPerSecond });
                break;
            case ClientMessage.NoDesktopDisplays:
                _lacksDesktopDisplays = true;
                break;
            case ClientMessage.Renderer renderer:
                Update(s => s with { Renderer = renderer.Name });
                break;
            case ClientMessage.Decoder decoder:
                Update(s => s with { Decoder = decoder.Name });
                break;
            default:
                break;
        }
    }

    /// <param name="status">What the phone has answered.</param>
    /// <param name="display">The desktop's display.</param>
    /// <param name="switches">
    /// How often the panel had been switched when the phone was asked. If that has changed, the answer may be from before, and the next press of a
    /// button would do the same thing once more instead of the opposite.
    /// </param>
    private void Observe(PhoneStatus status, int? display, int switches) => Update(s => s with
    {
        IsPhoneLocked = status.IsLocked,
        IsPhoneAsleep = status.IsAsleep,
        IsPanelOff = switches == _panelSwitches ? status.Panel?.CommittedState == DisplayPower.Off : s.IsPanelOff,
        Desktop = display is { } id ? status.FindDisplay(id) : null,
        Windows = display is { } number ? status.FindWindows(number)?.Windows ?? [] : [],
    });

    /// <summary>
    /// Windows keeps its taskbar next to a maximized window. Android's desktop has one of its own, so somebody who maximizes it
    /// gets all of the screen. Never throws.
    /// </summary>
    private async Task FillScreenAsync(SizeWatch sizes, CancellationToken alive)
    {
        bool wasMaximized = true;
        while (!alive.IsCancellationRequested)
        {
            nint window = GetWindow();
            sizes.See(ClientWindow.GetSize(window));
            if (ClientWindow.IsMaximized(window) is { } isMaximized)
            {
                if (isMaximized && !wasMaximized && GetOptions().MaximizesToFullscreen)
                {
                    // First back to its former size: that is where F11 leads to then.
                    ClientWindow.Restore(window);
                    await Task.Delay(_timings.Maximize, alive).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    ClientWindow.ToggleFullscreen(window);
                    isMaximized = false;
                }

                wasMaximized = isMaximized;
            }

            await Task.Delay(_timings.Maximize, alive).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Remembers where the desktop window is, for the next one.</summary>
    private void ObserveWindow()
    {
        nint window = GetWindow();
        if (window == 0)
        {
            return;
        }

        bool isFullscreen = ClientWindow.IsFullscreen(window);
        WindowPlacement? placement = ClientWindow.GetPlacement(window);
        lock (_lock)
        {
            _isFullscreen = isFullscreen;
            _placement = placement ?? _placement;
        }
    }

    private nint GetWindow()
    {
        ClientProcess? client;
        lock (_lock)
        {
            client = _client;
        }

        return client?.Window ?? 0;
    }

    private SessionOptions GetOptions()
    {
        lock (_lock)
        {
            return _options;
        }
    }

    private void SetPhase(SessionPhase phase)
    {
        SessionPhase before = State.Phase;
        Update(s => s.Phase == SessionPhase.Ended || (s.Phase == SessionPhase.Stopping && phase != SessionPhase.Ended) ? s : s with { Phase = phase });
        if (before != phase && State.Phase == phase)
        {
            LogPhase(phase);
        }
    }

    private void Update(Func<SessionState, SessionState> change)
    {
        lock (_lock)
        {
            SessionState next = change(_state);
            if (next == _state)
            {
                return;
            }

            _state = next;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    [LoggerMessage(LogLevel.Information, "The desktop shows its own wallpaper.")]
    private partial void LogWallpaper();

    [LoggerMessage(LogLevel.Warning, "The desktop's own wallpaper could not be shown: {Reason}")]
    private partial void LogNoWallpaper(string reason);

    [LoggerMessage(LogLevel.Warning, "The phone does not let its power button be used for its screen only. It works as usual.")]
    private partial void LogPowerButtonRefused();

    [LoggerMessage(LogLevel.Information, "The desktop has stayed at {Width}x{Height} although its window has another size. Telling the phone again.")]
    private partial void LogMissedSize(int width, int height);

    [LoggerMessage(LogLevel.Information, "An app has opened in fullscreen. It gets a window on desk {Desk}.")]
    private partial void LogFullscreenWindow(int desk);

    [LoggerMessage(LogLevel.Information, "Session: {Phase}")]
    private partial void LogPhase(SessionPhase phase);

    [LoggerMessage(LogLevel.Information, "Android has made display {Display} a desktop (desk {Desk}).")]
    private partial void LogDesktop(int display, int desk);

    [LoggerMessage(LogLevel.Warning, "Android did not turn the display into a desktop. Trying once more with a new display. {Details}")]
    private partial void LogOverlooked(string details);

    [LoggerMessage(LogLevel.Information, "Bringing {Count} apps back to the desktop.")]
    private partial void LogRestoring(int count);

    [LoggerMessage(LogLevel.Warning, "The phone could not restore the workspace: {Reason}")]
    private partial void LogNotRestored(string reason);

    [LoggerMessage(LogLevel.Warning, "Windows of an earlier desktop may be on the new one: {Reason}")]
    private partial void LogNotEmpty(string reason);

    [LoggerMessage(LogLevel.Warning, "The workspace could not be saved on the phone: {Reason}")]
    private partial void LogNotSaved(string reason);

    [LoggerMessage(LogLevel.Warning, "The desktop has no taskbar. It had one before: {HasHadOne}. Starting Android's launcher again.")]
    private partial void LogRestartingLauncher(bool hasHadOne);

    [LoggerMessage(LogLevel.Warning, "The desktop has no taskbar. Opening it once more.")]
    private partial void LogNoTaskbar();

    [LoggerMessage(LogLevel.Warning, "The desktop has no taskbar. It had one before: {HasHadOne}.")]
    private partial void LogTaskbarMissing(bool hasHadOne);

    [LoggerMessage(LogLevel.Information, "The desktop of {Width}x{Height} has a density of {Density}. Setting {Wanted}.")]
    private partial void LogDensity(int width, int height, int density, int wanted);

    [LoggerMessage(LogLevel.Information, "Android has left a window behind the desktop. Moving it to desk {Desk}.")]
    private partial void LogLostWindow(int desk);

    [LoggerMessage(LogLevel.Warning, "The session was interrupted ({Kind}): {Reason}")]
    private partial void LogInterrupted(SessionFailure kind, string reason);

    [LoggerMessage(LogLevel.Error, "The session has failed ({Kind}): {Reason}")]
    private partial void LogFailed(SessionFailure kind, string reason);

    [LoggerMessage(LogLevel.Error, "The session ended unexpectedly.")]
    private partial void LogUnexpected(Exception error);

    [LoggerMessage(LogLevel.Information, "Phone restored, confirmed by the phone: {Confirmed}")]
    private partial void LogRestored(bool confirmed);

    [LoggerMessage(LogLevel.Warning, "The phone's state could not be read: {Reason}")]
    private partial void LogNoStatus(string reason);

    [LoggerMessage(LogLevel.Warning, "This computer has no sound output, so the phone plays the sound.")]
    private partial void LogNoSoundOutput();

    [LoggerMessage(LogLevel.Warning, "Windows cannot play sound. The desktop opens again without it, and the phone plays the sound.")]
    private partial void LogNoSound();

    [LoggerMessage(LogLevel.Information, "The phone's volume for sound on the computer had never been set. It is at its maximum now.")]
    private partial void LogVolumeSet();

    [LoggerMessage(LogLevel.Warning, "The phone's volume for sound on the computer could not be set: {Reason}")]
    private partial void LogVolumeNotSet(string reason);

    [LoggerMessage(LogLevel.Warning, "The phone's screen did not follow the request (on: {On}).")]
    private partial void LogPanelRefused(bool on);
}
