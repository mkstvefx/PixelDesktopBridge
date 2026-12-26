using Microsoft.Extensions.Logging;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Diagnostics;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Settings;
using PixelDesktopBridge.Core.Workspaces;

namespace PixelDesktopBridge.Core.Hosting;

/// <summary>
/// The application without its windows: knows the connected phones and what each of them needs, prepares a phone, and starts and
/// ends sessions.
/// </summary>
public sealed partial class Bridge : IAsyncDisposable
{
    /// <summary>How often a phone is asked for its window shell before it is taken as it is.</summary>
    private const int WindowShellAttempts = 45;

    private readonly SessionServices _services;
    private readonly SettingsStore _settings;
    private readonly Redactor _redactor;
    private readonly Func<IReadOnlyList<Screen>> _getScreens;
    private readonly ILogger<Bridge> _logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();

    // Guarded by _lock.
    private readonly HashSet<string> _beingRead = new(StringComparer.Ordinal);

    /// <summary>Phones that somebody wanted to be asked while they were just answering. The answer may be from before the change.</summary>
    private readonly HashSet<string> _toBeReadAgain = new(StringComparer.Ordinal);
    private readonly HashSet<string> _justConnected = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Refusal> _refusals = new(StringComparer.Ordinal);
    private IReadOnlyList<ConnectedPhone> _phones = [];
    private BridgeState _state = new();
    private DeviceSnapshot? _snapshot;
    private string? _selected;
    private string? _beingRepaired;
    private Restart? _restart;
    private RunningSession? _session;
    private (string Serial, SessionState State)? _lastSession;

    /// <param name="services">The engine.</param>
    /// <param name="settings">Read whenever a session starts.</param>
    /// <param name="redactor">Learns the serial number of every phone before anything is logged about it.</param>
    /// <param name="getScreens">The monitors of this computer. Called on any thread.</param>
    public Bridge(SessionServices services, SettingsStore settings, Redactor redactor, Func<IReadOnlyList<Screen>> getScreens)
    {
        _services = services;
        _settings = settings;
        _redactor = redactor;
        _getScreens = getScreens;
        _logger = services.Loggers.CreateLogger<Bridge>();
    }

    /// <summary>Raised on a background thread after <see cref="State"/> has changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Also accept Android emulators. For development and tests only.</summary>
    public bool AcceptsEmulators { get; init; }

    /// <summary>How long a phone may take to restart, and how long to wait before asking a phone again that did not answer.</summary>
    public (TimeSpan Restart, TimeSpan Retry) Patience { get; init; } = (TimeSpan.FromMinutes(4), TimeSpan.FromSeconds(2));

    public BridgeState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    /// <summary>The session that runs, if there is one.</summary>
    public DesktopSession? Session
    {
        get
        {
            lock (_lock)
            {
                return _session?.Session;
            }
        }
    }

    /// <summary>Starts looking for phones.</summary>
    public void Start()
    {
        _services.Monitor.Changed += OnDevicesChanged;
        _settings.Changed += OnSettingsChanged;
        _services.Monitor.Start();
    }

    /// <summary>Chooses one of several phones.</summary>
    public void Select(string serial)
    {
        lock (_lock)
        {
            if (_session is not null || _phones.All(p => p.Device.Serial != serial))
            {
                return;
            }

            _selected = serial;
        }

        Publish();
    }

    /// <summary>Asks the phone again what it is, for example after the person has changed something on it.</summary>
    public void Refresh()
    {
        string? serial = null;
        lock (_lock)
        {
            if (_session is null && _state.Phone is { Device.IsOnline: true, IsConnected: true } phone)
            {
                if (_beingRead.Add(phone.Device.Serial))
                {
                    serial = phone.Device.Serial;
                }
                else
                {
                    _toBeReadAgain.Add(phone.Device.Serial);
                }
            }
        }

        if (serial is not null)
        {
            _ = ReadDetailsAsync(serial);
        }
    }

    /// <summary>
    /// Switches on what the phone needs for a desktop and restarts it. Call this only after the person has agreed. Everything else
    /// follows from <see cref="State"/>.
    /// </summary>
    public async Task PrepareAsync(CancellationToken cancellationToken = default)
    {
        ConnectedPhone phone;
        lock (_lock)
        {
            if (_state is not { Stage: BridgeStage.NeedsPreparation or BridgeStage.NeedsDesktopOption or BridgeStage.NeedsRestart, Phone: { Details: not null } selected })
            {
                return;
            }

            phone = selected;
        }

        string serial = phone.Device.Serial;
        if (phone.Details!.Preparation == PhonePreparation.NeedsSetting)
        {
            LogPreparing();
            await _services.Shell.SetFreeformSettingAsync(serial, enabled: true, cancellationToken).ConfigureAwait(false);
        }
        else if (phone.Details.Preparation == PhonePreparation.NeedsDesktopOption)
        {
            LogPreparingDesktop();
            await _services.Shell.SetDesktopOptionAsync(serial, enabled: true, cancellationToken).ConfigureAwait(false);
        }

        var restart = new Restart(serial, phone.Details.BootCount);
        lock (_lock)
        {
            _restart = restart;
        }

        Publish();
        _ = GiveUpAsync(restart);
        LogRestarting();
        await _services.Shell.RestartAsync(serial, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Takes back what <see cref="PrepareAsync"/> has switched on. Android follows with the next restart.</summary>
    public async Task UndoPreparationAsync(CancellationToken cancellationToken = default)
    {
        if (State.Phone is { } phone)
        {
            await _services.Shell.SetFreeformSettingAsync(phone.Device.Serial, enabled: false, cancellationToken).ConfigureAwait(false);
            if (phone.Details is { DesktopOptionEnabled: true })
            {
                await _services.Shell.SetDesktopOptionAsync(phone.Device.Serial, enabled: false, cancellationToken).ConfigureAwait(false);
            }

            LogUnprepared();
            Refresh();
        }
    }

    /// <summary>Opens the desktop if the phone is ready. Everything else follows from <see cref="State"/>.</summary>
    /// <param name="isNew">
    /// An empty desktop instead of the one that is saved on the phone. The saved one is replaced as soon as there is something on the new one.
    /// </param>
    public void StartDesktop(bool isNew = false)
    {
        SavedWorkspace? workspace;
        lock (_lock)
        {
            workspace = !isNew && _state is { Stage: BridgeStage.Ready, Phone.Workspace: { } saved } && _session is null ? saved : null;
        }

        if (workspace is not null)
        {
            TakeSizeFrom(workspace);
        }

        lock (_lock)
        {
            if (_state is not { Stage: BridgeStage.Ready, Phone: { } phone } || _session is not null || _stop.IsCancellationRequested)
            {
                return;
            }

            AppSettings settings = _settings.Current;
            SessionOptions options = DesktopGeometry.Arrange(settings, _getScreens(), workspace) with { Workspace = workspace, StartsEmpty = isNew };
            var session = DesktopSession.Start(_services, phone.Device, options);
            session.Changed += OnSessionChanged;
            _session = new RunningSession(session, phone.Device.Serial, settings, options, WatchAsync(session, phone.Device.Serial));
        }

        Publish();
    }

    /// <summary>Removes the saved desktop from the phone. Nothing happens to the apps.</summary>
    public async Task ForgetWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        if (State is { Stage: not BridgeStage.InSession, Phone: { IsConnected: true } phone } && _services.Workspaces is { } storage)
        {
            await storage.RemoveAllAsync(phone.Device.Serial, cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                _phones = [.. _phones.Select(p => p.Device.Serial == phone.Device.Serial ? p with { Workspace = null } : p)];
            }

            LogForgotten();
            Publish();
        }
    }

    /// <summary>Closes the desktop. Completes when the phone is back to normal.</summary>
    public async Task StopDesktopAsync()
    {
        RunningSession? running;
        lock (_lock)
        {
            running = _session;
        }

        if (running is not null)
        {
            await running.Session.StopAsync().ConfigureAwait(false);
            await running.Ending.ConfigureAwait(false);
        }
    }

    /// <summary>Makes the open desktop follow the settings. Its window opens anew if it has to; apps stay open.</summary>
    public async Task ApplySettingsAsync(CancellationToken cancellationToken = default)
    {
        DesktopSession session;
        SessionOptions options;
        lock (_lock)
        {
            if (_session is not { } running)
            {
                return;
            }

            session = running.Session;
            AppSettings settings = _settings.Current;
            options = DesktopGeometry.Arrange(
                settings with { Placement = session.Placement ?? settings.Placement, StartsFullscreen = session.IsFullscreen },
                _getScreens());
            if (WindowSettings(settings) == WindowSettings(running.Settings))
            {
                // The size of the window has changed since, which is no reason to open another one.
                options = options with { Client = running.Options.Client with { Density = options.Client.Density } };
            }

            _session = running with { Settings = settings, Options = options };
        }

        Publish();
        await session.ApplyAsync(options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ends the session, if there is one, and stops looking for phones.</summary>
    public async ValueTask DisposeAsync()
    {
        _services.Monitor.Changed -= OnDevicesChanged;
        _settings.Changed -= OnSettingsChanged;
        await _stop.CancelAsync().ConfigureAwait(false);
        await StopDesktopAsync().ConfigureAwait(false);
        _stop.Dispose();
    }

    /// <summary>The settings a desktop window has to be opened anew for.</summary>
    private static AppSettings WindowSettings(AppSettings settings) =>
        IgnoringWhatOnlyMattersLater(settings) with { ScalePercent = 0, LocksPhoneAtEnd = false, ShowsOnScreenKeyboard = false };

    /// <summary>Settings that say how the next desktop starts, or that have nothing to do with it.</summary>
    private static AppSettings IgnoringWhatOnlyMattersLater(AppSettings settings) => settings with
    {
        StartsAutomatically = false,
        StartsFullscreen = false,
        StartsWithPanelOff = false,
        Placement = null,
        Hotkeys = _noHotkeys,
    };

    private static readonly HotkeySettings _noHotkeys = new();

    /// <summary>The size and scale of a saved desktop belong to it, unless somebody has chosen others on this computer since.</summary>
    private void TakeSizeFrom(SavedWorkspace workspace)
    {
        if (Enum.TryParse(workspace.Resolution, out DesktopResolution resolution) && Enum.IsDefined(resolution) && workspace.ScalePercent is { } scale
            && (scale == AppSettings.AutomaticScale || AppSettings.Scales.Contains(scale)))
        {
            _settings.Update(s => s.DesktopSizeChosenAt > workspace.SavedAt ? s : s with { Resolution = resolution, ScalePercent = scale });
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Publish();

    private void OnSessionChanged(object? sender, EventArgs e) => Publish();

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        DeviceSnapshot snapshot = _services.Monitor.Current;
        List<string> toRead = [];
        lock (_lock)
        {
            _snapshot = snapshot;
            List<ConnectedPhone> phones = [];
            foreach (AdbDevice device in snapshot.Devices.Where(d => AcceptsEmulators || d.Connection != AdbConnectionType.Emulator))
            {
                _redactor.Hide(device.Serial, "<phone>");
                ConnectedPhone? known = _phones.FirstOrDefault(p => p.Device.Serial == device.Serial);
                bool wasThere = known is { IsConnected: true };
                if (!wasThere)
                {
                    _justConnected.Add(device.Serial);
                }

                if (device.IsOnline && !(wasThere && known!.Device.IsOnline) && _beingRead.Add(device.Serial))
                {
                    toRead.Add(device.Serial);
                }

                phones.Add(new ConnectedPhone(device) { Details = known?.Details, Workspace = known?.Workspace });
            }

            foreach (ConnectedPhone gone in _phones.Where(p => phones.All(q => q.Device.Serial != p.Device.Serial)))
            {
                _justConnected.Remove(gone.Device.Serial);
                if (gone.Device.Serial == _session?.Serial || gone.Device.Serial == _restart?.Serial)
                {
                    phones.Add(gone with { IsConnected = false });
                }
                else if (gone.Device.Serial == _lastSession?.Serial)
                {
                    _lastSession = null;
                }
            }

            _phones = phones;
        }

        Publish();
        foreach (string serial in toRead)
        {
            _ = ReadDetailsAsync(serial);
        }
    }

    /// <summary>Asks a phone what it is until it has answered. Whoever calls this has put the serial into _beingRead.</summary>
    private async Task ReadDetailsAsync(string serial)
    {
        bool hasComplained = false;
        int attempt = 0;
        try
        {
            while (true)
            {
                try
                {
                    PhoneDetails details = await _services.Shell.GetDetailsAsync(serial, _stop.Token).ConfigureAwait(false);
                    if (details.MayBeUnfinished && ++attempt < WindowShellAttempts)
                    {
                        // Not there yet. The phone would seem to lack floating windows and to need another restart.
                        details = details with { IsStarted = false };
                    }

                    if (details is { IsStarted: true, HasUnfinishedSession: true })
                    {
                        await RepairAsync(serial).ConfigureAwait(false);
                    }

                    SavedWorkspace? workspace = details.IsStarted && _services.Workspaces is { } storage
                        ? await storage.LoadAsync(serial, cancellationToken: _stop.Token).ConfigureAwait(false)
                        : null;
                    if (Take(serial, details, workspace))
                    {
                        return;
                    }
                }
                catch (AdbException e)
                {
                    if (!hasComplained)
                    {
                        hasComplained = true;
                        LogNoDetails(e.Message);
                    }

                    lock (_lock)
                    {
                        if (_phones.All(p => p.Device.Serial != serial || !p.Device.IsOnline || !p.IsConnected))
                        {
                            // When it comes back it is read again.
                            _beingRead.Remove(serial);
                            _toBeReadAgain.Remove(serial);
                            return;
                        }
                    }
                }

                await Task.Delay(Patience.Retry, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // The application is closing.
        }
    }

    /// <summary>
    /// Undoes what an interrupted session has left behind, for example a screen that never goes dark by itself. Usually the phone does
    /// that alone. It cannot if it was restarted, or if USB debugging was switched off, in the middle of a session.
    /// </summary>
    private async Task RepairAsync(string serial)
    {
        lock (_lock)
        {
            if (_session is not null)
            {
                return; // What is changed belongs to it.
            }

            // Until this is over no desktop can be opened.
            _beingRepaired = serial;
        }

        Publish();
        try
        {
            await using Guardian guardian = await Guardian
                .StartAsync(_services.Adb, serial, _services.Loggers.CreateLogger<Guardian>(), _stop.Token).ConfigureAwait(false);
            await guardian.EndAsync().ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                _beingRepaired = null;
            }
        }
    }

    /// <summary>Returns false if the phone has to be asked again.</summary>
    private bool Take(string serial, PhoneDetails details, SavedWorkspace? workspace)
    {
        bool isDone;
        lock (_lock)
        {
            details = Remember(serial, details);
            _phones = [.. _phones.Select(p => p.Device.Serial == serial ? p with { Details = details, Workspace = details.IsStarted ? workspace : p.Workspace } : p)];
            if (details.IsStarted && _restart?.Serial == serial && _restart.BootCount != details.BootCount)
            {
                _restart = null;
            }

            isDone = details.IsStarted && (!_toBeReadAgain.Remove(serial) || _session is not null);
            if (isDone)
            {
                _beingRead.Remove(serial);
            }
        }

        if (details.IsStarted)
        {
            LogDetails(details.Model, details.AndroidRelease, details.FullApiLevel, details.Preparation);
        }

        Publish();
        return isDone;
    }

    /// <summary>Adds what the last session has shown, as long as the phone has not been restarted since. Call this with the lock.</summary>
    private PhoneDetails Remember(string serial, PhoneDetails details)
    {
        if (!_refusals.TryGetValue(serial, out Refusal? refusal) || (details.IsStarted && refusal.BootCount != details.BootCount))
        {
            _refusals.Remove(serial);
            refusal = new Refusal(details.BootCount, DesktopRefusal.None);
        }

        return details with { Refusal = refusal.Kind };
    }

    private async Task GiveUpAsync(Restart restart)
    {
        try
        {
            await Task.Delay(Patience.Restart, _stop.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }

        lock (_lock)
        {
            if (_restart != restart)
            {
                return;
            }

            _restart = null;
            _phones = [.. _phones.Where(p => p.IsConnected || p.Device.Serial != restart.Serial)];
        }

        LogNotBack();
        Publish();
    }

    /// <summary>Tidies up when the session has ended, whatever the reason.</summary>
    private async Task WatchAsync(DesktopSession session, string serial)
    {
        await session.Completion.ConfigureAwait(false);
        WindowPlacement? placement = session.Placement;
        session.Changed -= OnSessionChanged;
        await session.DisposeAsync().ConfigureAwait(false);
        lock (_lock)
        {
            _session = null;
            _lastSession = (serial, session.State);
            if (session.Saved is { } saved)
            {
                _phones = [.. _phones.Select(p => p.Device.Serial == serial ? p with { Workspace = saved } : p)];
            }

            if (session.State.Error is { Kind: SessionFailure.NoDesktop or SessionFailure.NoDesktopDisplays } error && _phones.FirstOrDefault(p => p.Device.Serial == serial)?.Details is { } refused)
            {
                _refusals[serial] = new Refusal(
                    refused.BootCount,
                    error.Kind == SessionFailure.NoDesktopDisplays ? DesktopRefusal.NoDisplays
                    : refused.DesktopOptionEnabled ? DesktopRefusal.WithOption
                    : DesktopRefusal.WithoutOption);
                _phones = [.. _phones.Select(p => p.Device.Serial == serial ? p with { Details = Remember(serial, refused) } : p)];
            }

            _phones = [.. _phones.Where(p => p.IsConnected || p.Device.Serial == _restart?.Serial)];
        }

        if (placement is not null)
        {
            _settings.Update(s => s with { Placement = placement });
        }

        Publish();
        Refresh();
    }

    private void Publish()
    {
        bool startsNow;
        lock (_lock)
        {
            _state = Describe();

            // Decided once per connection: whoever has closed the desktop does not want to see it again at once.
            startsNow = _state is { Stage: BridgeStage.Ready, Phone: { } phone }
                && _justConnected.Remove(phone.Device.Serial) && _settings.Current.StartsAutomatically;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        if (startsNow)
        {
            LogStartsByItself();
            StartDesktop();
        }
    }

    private BridgeState Describe()
    {
        ConnectedPhone? phone = FindSelected();
        SessionState? session = _session?.Session.State ?? (_lastSession is { } last && last.Serial == phone?.Device.Serial ? last.State : null);
        return new BridgeState
        {
            Phones = _phones,
            Phone = phone,
            Session = session,
            AdbProblem = _snapshot?.Problem?.Message,
            Stage = _session is not null ? BridgeStage.InSession
                : _snapshot is null ? BridgeStage.Starting
                : phone is not null ? Judge(phone)
                : _snapshot.Problem is not null ? BridgeStage.NoAdb
                : BridgeStage.NoPhone,
            HasSettingsToApply = _session is { } running && IgnoringWhatOnlyMattersLater(running.Settings) != IgnoringWhatOnlyMattersLater(_settings.Current),
        };
    }

    /// <summary>The phone of the session, else the one the person has chosen, else the one that is closest to a desktop.</summary>
    private ConnectedPhone? FindSelected() =>
        _phones.FirstOrDefault(p => p.Device.Serial == (_session?.Serial ?? _restart?.Serial ?? _selected))
        ?? _phones.OrderByDescending(p => Judge(p)).FirstOrDefault();

    private BridgeStage Judge(ConnectedPhone phone)
    {
        if (phone.Device.Serial == _restart?.Serial)
        {
            return BridgeStage.Restarting;
        }

        if (phone.Device.State != AdbDeviceState.Online)
        {
            return phone.Device.State is AdbDeviceState.Unauthorized or AdbDeviceState.NoPermission ? BridgeStage.Unauthorized : BridgeStage.Connecting;
        }

        if (phone.Details is not { IsStarted: true } details || phone.Device.Serial == _beingRepaired)
        {
            return BridgeStage.Connecting;
        }

        // Floating windows are not a reason to give up, they can be switched on.
        return phone.Checks.Any(c => c.Outcome == CheckOutcome.Failed && c.Id != Compatibility.WindowsCheck) ? BridgeStage.Unsupported
            : details.Preparation switch
            {
                PhonePreparation.NeedsSetting => BridgeStage.NeedsPreparation,
                PhonePreparation.NeedsDesktopOption => BridgeStage.NeedsDesktopOption,
                PhonePreparation.NeedsRestart => BridgeStage.NeedsRestart,
                _ => BridgeStage.Ready,
            };
    }

    [LoggerMessage(LogLevel.Information, "{Model}, Android {Release} (API {Api}), floating windows: {Preparation}.")]
    private partial void LogDetails(string model, string release, string api, PhonePreparation preparation);

    [LoggerMessage(LogLevel.Information, "The phone did not answer yet: {Reason}")]
    private partial void LogNoDetails(string reason);

    [LoggerMessage(LogLevel.Information, "Switching floating windows on.")]
    private partial void LogPreparing();

    [LoggerMessage(LogLevel.Information, "Switching on the developer option for Android's Desktop Mode.")]
    private partial void LogPreparingDesktop();

    [LoggerMessage(LogLevel.Information, "What was prepared is switched off with the next restart of the phone.")]
    private partial void LogUnprepared();

    [LoggerMessage(LogLevel.Information, "The saved desktop was removed from the phone.")]
    private partial void LogForgotten();

    [LoggerMessage(LogLevel.Information, "Restarting the phone.")]
    private partial void LogRestarting();

    [LoggerMessage(LogLevel.Warning, "The phone was not back in time after its restart.")]
    private partial void LogNotBack();

    [LoggerMessage(LogLevel.Information, "Starting the desktop by itself, as set.")]
    private partial void LogStartsByItself();

    private sealed record Restart(string Serial, int BootCount);

    /// <summary>Android has not opened a desktop. Forgotten when the phone is restarted, because that can change it.</summary>
    private sealed record Refusal(int BootCount, DesktopRefusal Kind);

    private sealed record RunningSession(DesktopSession Session, string Serial, AppSettings Settings, SessionOptions Options, Task Ending);
}
