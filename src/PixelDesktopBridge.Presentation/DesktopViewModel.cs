using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Session;

namespace PixelDesktopBridge.Presentation;

/// <summary>The controls for the open desktop.</summary>
public sealed partial class DesktopViewModel : ObservableObject
{
    private readonly AppViewModel _app;
    private readonly SwitchSetting _powerButton;

    internal DesktopViewModel(AppViewModel app, SettingsViewModel settings)
    {
        _app = app;
        _powerButton = settings.PowerButtonKeepsDesktop;
        Resolution = settings.Resolution;
        Scale = settings.Scale;

        // These two are used by the open desktop at once, on whichever page they are chosen.
        Resolution.Chosen += OnChosen;
        Scale.Chosen += OnChosen;
    }

    /// <summary>The same setting as on the settings page.</summary>
    public ChoiceSetting Resolution { get; }

    public ChoiceSetting Scale { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TogglePhoneScreenCommand), nameof(ToggleFullscreenCommand), nameof(ShowDesktopCommand), nameof(PutAppsIntoWindowsCommand))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhoneScreenAction))]
    public partial bool IsPhoneScreenOff { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UnlockCommand))]
    public partial bool IsPhoneLocked { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(WakeCommand))]
    public partial bool IsPhoneAsleep { get; private set; }

    /// <summary>Whether this computer cannot play the sound, for example because it has no output for it.</summary>
    [ObservableProperty]
    public partial bool IsSoundOnPhoneOnly { get; private set; }

    /// <summary>Whether the desktop has no taskbar, because Android's launcher has not drawn it or has taken it away.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReopenCommand))]
    public partial bool IsTaskbarMissing { get; private set; }

    /// <summary>Technical data of the picture.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Fact> Facts { get; private set; } = [];

    public string PhoneScreenAction => IsPhoneScreenOff ? "Turn phone screen on" : "Turn phone screen off";

    internal void Update(BridgeState state)
    {
        SessionState? session = state.Stage == BridgeStage.InSession ? state.Session : null;
        IsRunning = session?.Phase == SessionPhase.Running;
        IsPhoneScreenOff = session?.IsPanelOff ?? false;
        IsPhoneLocked = session?.IsPhoneLocked ?? false;
        IsPhoneAsleep = session?.IsPhoneAsleep ?? false;
        IsSoundOnPhoneOnly = session?.IsSoundOnPhoneOnly ?? false;
        IsTaskbarMissing = session?.IsTaskbarMissing ?? false;
        List<Fact> facts = session is null || !IsRunning
            ? []
            :
            [
                new("Size", session.Desktop is { } desktop ? DashboardViewModel.DescribeSize(desktop) : "–"),
                new("Pictures per second", session.FramesPerSecond?.ToString(CultureInfo.CurrentCulture) ?? "Nothing is moving"),
                new("Decoded by", session.Decoder is { } decoder ? $"Graphics card ({decoder})" : "Processor"),
                new("Drawn with", session.Renderer ?? "–"),
                new("Interruptions", session.Reconnections.ToString(CultureInfo.CurrentCulture)),
            ];
        if (!facts.SequenceEqual(Facts))
        {
            Facts = facts;
        }
    }

    // Without a session this does nothing. While a window is still opening, it opens again.
    private void OnChosen() => _app.ApplySettingsCommand.Execute(null);

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private Task TogglePhoneScreenAsync() => _app.TryAsync(async () =>
    {
        bool on = IsPhoneScreenOff;
        if (_app.Session is { } session && !await session.SetPanelAsync(on))
        {
            _app.Notice = $"The phone did not turn its screen {(on ? "on" : "off")}.";
        }
    });

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void ToggleFullscreen() => _app.Session?.ToggleFullscreen();

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void ShowDesktop() => _app.Session?.ActivateWindow();

    /// <summary>For apps that fill the desktop and cannot be moved.</summary>
    [RelayCommand(CanExecute = nameof(IsRunning))]
    private Task PutAppsIntoWindowsAsync() => _app.TryAsync(async () =>
    {
        if (_app.Session is { } session && !await session.PutAppsIntoWindowsAsync())
        {
            _app.Notice = "Android did not give every app a window.";
        }
    });

    /// <summary>Opens the desktop once more, which usually brings the taskbar back.</summary>
    [RelayCommand(CanExecute = nameof(IsTaskbarMissing))]
    private void Reopen() => _app.Session?.Reopen();

    /// <summary>Shows the phone's lock screen in a window of its own.</summary>
    [RelayCommand(CanExecute = nameof(IsPhoneLocked))]
    private Task UnlockAsync() => _app.TryAsync(() => _app.Session?.ShowPhoneScreenAsync() ?? Task.CompletedTask);

    /// <summary>From now on the phone's power button switches only its screen off.</summary>
    [RelayCommand]
    private void KeepDesktop()
    {
        _powerButton.IsOn = true;
        OnChosen();
        WakeCommand.Execute(null);
    }

    [RelayCommand(CanExecute = nameof(IsPhoneAsleep))]
    private Task WakeAsync() => _app.TryAsync(() => _app.Session?.WakePhoneAsync() ?? Task.CompletedTask);
}
