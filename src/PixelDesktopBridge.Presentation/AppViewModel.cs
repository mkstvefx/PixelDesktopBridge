using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Settings;

namespace PixelDesktopBridge.Presentation;

/// <summary>
/// What all pages share: the situation, the large button and messages. Lives on the thread of the user interface; news from the
/// engine arrive there through <see cref="IPlatform.Post"/>.
/// </summary>
public sealed partial class AppViewModel : ObservableObject, IAsyncDisposable
{
    private static readonly TimeSpan UsbInterval = TimeSpan.FromSeconds(2);

    private readonly Engine _engine;
    private readonly IPlatform _platform;
    private readonly CancellationTokenSource _closing = new();
    private int _isUpdatePosted;
    private bool _seesPhoneOnUsb;
    private HotkeySettings? _hotkeysInUse;
    private bool _isDisposed;

    public AppViewModel(Engine engine, IPlatform platform, string version)
    {
        _engine = engine;
        _platform = platform;
        Closing = _closing.Token;
        Situation = Situation.Describe(State);
        Settings = new SettingsViewModel(this, engine, platform, version);
        Dashboard = new DashboardViewModel();
        Desktop = new DesktopViewModel(this, Settings);
        Wallpaper = new WallpaperViewModel(this, engine);
        Diagnostics = new DiagnosticsViewModel(this, engine, platform, version);
        Updates = new UpdateViewModel(this, engine, platform, version);
        engine.Bridge.Changed += OnEngineChanged;
        engine.Settings.Changed += OnEngineChanged;
        platform.HotkeyPressed += OnHotkeyPressed;
        CheckHotkeys();
        Update();
    }

    public DashboardViewModel Dashboard { get; }

    public DesktopViewModel Desktop { get; }

    public SettingsViewModel Settings { get; }

    public WallpaperViewModel Wallpaper { get; }

    public DiagnosticsViewModel Diagnostics { get; }

    public UpdateViewModel Updates { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DoMainActionCommand), nameof(StartNewCommand))]
    public partial Situation Situation { get; private set; }

    /// <summary>Why the last action did not work. Null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? Notice { get; set; }

    /// <summary>A session runs that can be ended, although the large button does something else.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopDesktopCommand))]
    public partial bool CanStop { get; private set; }

    /// <summary>The open desktop does not follow the settings yet.</summary>
    [ObservableProperty]
    public partial bool HasSettingsToApply { get; private set; }

    /// <summary>Shown when there is more than one phone.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> PhoneNames { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasSeveralPhones { get; private set; }

    public int SelectedPhone
    {
        get => State.Phone is { } phone ? State.Phones.ToList().FindIndex(p => p.Device.Serial == phone.Device.Serial) : -1;
        set
        {
            BridgeState state = State;
            if (value >= 0 && value < state.Phones.Count && value != SelectedPhone)
            {
                _engine.Bridge.Select(state.Phones[value].Device.Serial);
            }
        }
    }

    internal BridgeState State => _engine.Bridge.State;

    /// <summary>Ends together with the application.</summary>
    internal CancellationToken Closing { get; }

    internal DesktopSession? Session => _engine.Bridge.Session;

    private bool CanStartNew => Situation.CanStartNew;

    private bool HasMainAction => Situation.Action != MainAction.None;

    /// <summary>Starts looking for phones.</summary>
    public void Start()
    {
        _engine.Bridge.Start();
        _ = WatchUsbAsync();
        _ = Updates.WatchAsync(Closing);
    }

    /// <summary>The person has come back to the application and may have changed something on the phone.</summary>
    public void Refresh() => _engine.Bridge.Refresh();

    /// <summary>Restores the phone and stops everything.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _platform.HotkeyPressed -= OnHotkeyPressed;
        _platform.UseHotkeys(null);
        _engine.Bridge.Changed -= OnEngineChanged;
        _engine.Settings.Changed -= OnEngineChanged;
        Diagnostics.Dispose();
        await Diagnostics.HardwareTest.StopAsync();
        await _closing.CancelAsync();
        await Wallpaper.DisposeAsync();
        await _engine.DisposeAsync();
        _closing.Dispose();
    }

    /// <summary>Runs an action that talks to the phone, and says so if it did not work.</summary>
    internal async Task TryAsync(Func<Task> action)
    {
        Notice = null;
        try
        {
            await action();
        }
        catch (AdbException e)
        {
            Notice = e.Message;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Notice = e.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(HasMainAction))]
    private Task DoMainActionAsync() => Situation.Action switch
    {
        MainAction.Start => TryAsync(() => StartAsync(isNew: false)),
        MainAction.Stop => StopDesktopAsync(),
        MainAction.Prepare => TryAsync(PrepareAsync),
        MainAction.Unlock => TryAsync(() => Session?.ShowPhoneScreenAsync() ?? Task.CompletedTask),
        _ => Task.CompletedTask,
    };

    /// <summary>An empty desktop, although one is saved.</summary>
    [RelayCommand(CanExecute = nameof(CanStartNew))]
    private Task StartNewAsync() => TryAsync(() => StartAsync(isNew: true));

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopDesktopAsync() => TryAsync(_engine.Bridge.StopDesktopAsync);

    [RelayCommand]
    private Task ApplySettingsAsync() => TryAsync(() => _engine.Bridge.ApplySettingsAsync());

    private Task StartAsync(bool isNew)
    {
        _engine.Bridge.StartDesktop(isNew);
        return Task.CompletedTask;
    }

    private async Task PrepareAsync()
    {
        if (State.Phone is not { Details: { } details } phone)
        {
            return;
        }

        Question question = details.Preparation == PhonePreparation.NeedsDesktopOption
            ? new(
                $"Switch on Desktop Mode on {phone.Name}?",
                "PixelDesktopBridge switches on “Enable desktop experience features” in Android's developer options and restarts the phone. "
                + "Save your work on the phone first. You can switch it off again under Diagnostics.",
                "Prepare and restart",
                "Not now")
            : details.Preparation == PhonePreparation.NeedsSetting
            ? new(
                $"Prepare {phone.Name}?",
                "PixelDesktopBridge switches on “Enable freeform windows” in Android's developer options and restarts the phone. "
                + "Save your work on the phone first. You can switch it off again under Diagnostics.",
                "Prepare and restart",
                "Not now")
            : new($"Restart {phone.Name}?", "Save your work on the phone first.", "Restart phone", "Not now");
        if (await _platform.AskAsync(question))
        {
            await _engine.Bridge.PrepareAsync();
        }
    }

    private void OnEngineChanged(object? sender, EventArgs e) => PostUpdate();

    /// <summary>Several changes in a row lead to one update.</summary>
    private void PostUpdate()
    {
        if (Interlocked.Exchange(ref _isUpdatePosted, 1) == 0)
        {
            _platform.Post(() =>
            {
                Volatile.Write(ref _isUpdatePosted, 0);
                if (!_isDisposed)
                {
                    Update();
                }
            });
        }
    }

    private void Update()
    {
        BridgeState state = State;
        Situation = Situation.Describe(state, _seesPhoneOnUsb);
        CanStop = state is { Stage: BridgeStage.InSession, Session.Phase: not (SessionPhase.Stopping or SessionPhase.Ended) };
        HasSettingsToApply = state.HasSettingsToApply;
        List<string> names = [.. state.Phones.Select(p => p.Name)];
        if (!names.SequenceEqual(PhoneNames))
        {
            PhoneNames = names;
        }

        HasSeveralPhones = names.Count > 1;
        OnPropertyChanged(nameof(SelectedPhone));
        Dashboard.Update(state, _engine.Settings.Current);
        Desktop.Update(state);
        Settings.Update(state);
        Wallpaper.Update(state);
        Updates.LooksForUpdates.Update();
        Diagnostics.Update(state);
        UseHotkeys(state);
    }

    /// <summary>The shortcuts belong to other programs for as long as there is no desktop.</summary>
    private void UseHotkeys(BridgeState state)
    {
        HotkeySettings? wanted = state.Stage == BridgeStage.InSession ? _engine.Settings.Current.Hotkeys : null;
        if (wanted != _hotkeysInUse)
        {
            _hotkeysInUse = wanted;
            IReadOnlyList<HotkeyAction> taken = _platform.UseHotkeys(wanted);
            if (wanted is not null)
            {
                Settings.ShowTakenHotkeys(taken);
            }
        }
    }

    /// <summary>Finds out which shortcuts another program uses, without keeping any.</summary>
    internal void CheckHotkeys()
    {
        if (_hotkeysInUse is null)
        {
            Settings.ShowTakenHotkeys(_platform.UseHotkeys(_engine.Settings.Current.Hotkeys));
            _platform.UseHotkeys(null);
        }
    }

    private void OnHotkeyPressed(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.TogglePhoneScreen:
                Desktop.TogglePhoneScreenCommand.Execute(null);
                break;
            case HotkeyAction.ToggleFullscreen:
                Desktop.ToggleFullscreenCommand.Execute(null);
                break;
            case HotkeyAction.StopDesktop:
                StopDesktopCommand.Execute(null);
                break;
            default:
                _platform.ShowWindow();
                break;
        }
    }

    /// <summary>
    /// ADB does not mention a phone whose USB debugging is off. Windows does see it, and knowing that saves the person from trying
    /// other cables.
    /// </summary>
    private async Task WatchUsbAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(UsbInterval);
            do
            {
                bool sees = State.Stage == BridgeStage.NoPhone && await Task.Run(_platform.SeesPhoneOnUsb, _closing.Token);
                if (sees != _seesPhoneOnUsb)
                {
                    _seesPhoneOnUsb = sees;
                    PostUpdate();
                }
            }
            while (await timer.WaitForNextTickAsync(_closing.Token));
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // The application is closing.
        }
    }
}
