using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Diagnostics;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Settings;
using PixelDesktopBridge.Core.Updates;
using PixelDesktopBridge.Core.Wallpapers;
using PixelDesktopBridge.Core.Workspaces;

namespace PixelDesktopBridge.Core.Hosting;

/// <summary>Where the engine finds its programs and keeps its files.</summary>
public sealed record EngineOptions
{
    /// <summary>Folder with adb, scrcpy and the server for the phone.</summary>
    public required string ProgramFolder { get; init; }

    /// <summary>Folder for settings and logs.</summary>
    public required string DataFolder { get; init; }

    /// <summary>The monitors of this computer, the one with the application's window first. Called on any thread.</summary>
    public required Func<IReadOnlyList<Screen>> GetScreens { get; init; }

    /// <summary>Whether this computer has something that plays sound. Called on any thread.</summary>
    public Func<bool> CanPlaySound { get; init; } = () => true;

    /// <summary>For development and tests only.</summary>
    public bool AcceptsEmulators { get; init; }

    internal int? AdbPort { get; init; }

    internal ClientInstallation? Installation { get; init; }

    /// <summary>Stands for the internet in tests.</summary>
    internal HttpMessageHandler? Web { get; init; }

    internal SessionTimings Timings { get; init; } = SessionTimings.Default;
}

/// <summary>Everything the application consists of apart from its windows, put together.</summary>
public sealed class Engine : IAsyncDisposable
{
    public Engine(EngineOptions options)
    {
        Redactor.Hide(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%");
        LogFolder = Path.Combine(options.DataFolder, "logs");
        Log = new LogBook(LogFolder, Redactor);
        Settings = new SettingsStore(Path.Combine(options.DataFolder, "settings.json"), Logger<SettingsStore>());
        Wallpaper = new WallpaperStore(Path.Combine(options.DataFolder, "wallpaper.jpg"), Logger<WallpaperStore>());
        Installation = options.Installation ?? ClientInstallation.InFolder(options.ProgramFolder);
        Adb = new AdbClient(options.AdbPort);
        Server = new AdbServer(Adb, Installation.AdbPath, Logger<AdbServer>());
        Monitor = new DeviceMonitor(Adb, Server, Logger<DeviceMonitor>());
        Shell = new PhoneShell(Adb);
        GetScreens = options.GetScreens;
        Updates = new UpdateSource(Path.Combine(options.DataFolder, "update"), Logger<UpdateSource>(), options.Web);
        Bridge = new Bridge(
            new SessionServices(Adb, Monitor, Shell, Installation, Log) { Timings = options.Timings, Wallpaper = Wallpaper, Workspaces = new WorkspaceStorage(Adb, Logger<WorkspaceStorage>()), CanPlaySound = options.CanPlaySound },
            Settings,
            Redactor,
            options.GetScreens)
        {
            AcceptsEmulators = options.AcceptsEmulators,
        };
    }

    public Redactor Redactor { get; } = new();

    public LogBook Log { get; }

    public string LogFolder { get; }

    public SettingsStore Settings { get; }

    /// <summary>The wallpaper of the desktop, which has nothing to do with that of the phone.</summary>
    public WallpaperStore Wallpaper { get; }

    public ClientInstallation Installation { get; }

    public AdbClient Adb { get; }

    public AdbServer Server { get; }

    public DeviceMonitor Monitor { get; }

    public PhoneShell Shell { get; }

    public Func<IReadOnlyList<Screen>> GetScreens { get; }

    public Bridge Bridge { get; }

    public UpdateSource Updates { get; }

    /// <summary>Restores the phone if a session runs, then stops everything that was started.</summary>
    public async ValueTask DisposeAsync()
    {
        await Bridge.DisposeAsync().ConfigureAwait(false);
        await Monitor.DisposeAsync().ConfigureAwait(false);
        await Server.DisposeAsync().ConfigureAwait(false);
        Updates.Dispose();
        Log.Dispose();
    }

    private Microsoft.Extensions.Logging.ILogger<T> Logger<T>() => Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<T>(Log);
}
