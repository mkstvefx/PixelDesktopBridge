using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Updates;

namespace PixelDesktopBridge.Presentation;

/// <summary>Offers a newer version: "Update now" or "Later". Nothing is downloaded or installed before the person has said so.</summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    private readonly AppViewModel _app;
    private readonly Engine _engine;
    private readonly IPlatform _platform;
    private readonly string _version;
    private AppUpdate? _update;

    internal UpdateViewModel(AppViewModel app, Engine engine, IPlatform platform, string version)
    {
        _app = app;
        _engine = engine;
        _platform = platform;
        _version = version;
        LooksForUpdates = new SwitchSetting(engine.Settings, s => s.LooksForUpdates, (s, v) => s with { LooksForUpdates = v })
        {
            Title = "Look for new versions",
            Explanation = "Asks GitHub once a day while PixelDesktopBridge is open. Nothing is installed before you agree.",
        };
    }

    public SwitchSetting LooksForUpdates { get; }

    /// <summary>A newer version waits for an answer.</summary>
    [ObservableProperty]
    public partial bool IsOffered { get; private set; }

    [ObservableProperty]
    public partial string Offer { get; private set; } = "";

    /// <summary>The answer was "Update now". There is nothing to click until the application closes, or something has gone wrong.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand), nameof(PostponeCommand), nameof(CheckCommand))]
    public partial bool IsInstalling { get; private set; }

    /// <summary>In percent.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    /// <summary>What came out of the last look for a new version.</summary>
    [ObservableProperty]
    public partial string? Result { get; private set; }

    private bool IsIdle => !IsInstalling;

    /// <summary>Looks now and then once a day, for as long as that is wanted.</summary>
    internal async Task WatchAsync(CancellationToken closing)
    {
        try
        {
            using var timer = new PeriodicTimer(Interval);
            do
            {
                if (_engine.Settings.Current.LooksForUpdates && !IsOffered)
                {
                    await Task.Run(_engine.Updates.Clean, closing);

                    // Somebody without a connection to the internet does not want to hear about it every time.
                    await LookAsync(closing);
                }
            }
            while (await timer.WaitForNextTickAsync(closing));
        }
        catch (OperationCanceledException)
        {
            // The application is closing.
        }
    }

    /// <summary>"Check now" in the settings.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task CheckAsync()
    {
        Result = "Asking GitHub";
        try
        {
            await LookAsync(_app.Closing);
        }
        catch (OperationCanceledException)
        {
            // The application is closing.
        }
    }

    private async Task LookAsync(CancellationToken closing)
    {
        try
        {
            _update = await _engine.Updates.FindAsync(_version, closing);
            Offer = _update is null ? "" : $"PixelDesktopBridge {_update.Version} is available. You have {_version}.";
            Result = _update is null ? "This is the newest version." : $"Version {_update.Version} is available.";
            IsOffered = _update is not null;
        }
        catch (UpdateException e)
        {
            Result = e.Message;
        }
    }

    /// <summary>"Update now": downloads the installer, closes the application, installs, and opens it again.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task InstallAsync()
    {
        if (_update is not { } update)
        {
            return;
        }

        if (!_platform.CanInstallUpdates)
        {
            // Somebody has unpacked or built it. Setup would install a second copy somewhere else.
            _platform.Open(update.Page);
            return;
        }

        if (_app.CanStop && !await _platform.AskAsync(new Question(
            "The desktop is open",
            "It is closed for the update. The apps on the phone keep running, and PixelDesktopBridge opens again when it is done.",
            "Update now",
            "Later")))
        {
            Postpone();
            return;
        }

        _app.Notice = null;
        Progress = 0;
        IsInstalling = true;
        try
        {
            string installer = await _engine.Updates.DownloadAsync(update, new Progress<double>(share => Progress = 100 * share), _app.Closing);
            _platform.InstallUpdate(installer);
        }
        catch (UpdateException e)
        {
            IsInstalling = false;
            _app.Notice = $"{e.Message} You can try it again, or download it from {update.Page}.";
        }
        catch (OperationCanceledException)
        {
            // The application is closing.
        }
    }

    /// <summary>"Later": asks again when the application is opened the next time, or tomorrow.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Postpone() => IsOffered = false;

    /// <summary>What is new.</summary>
    [RelayCommand]
    private void ShowNews()
    {
        if (_update is { } update)
        {
            _platform.Open(update.Page);
        }
    }
}
