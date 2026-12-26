using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using PixelDesktopBridge.App.Platform;
using PixelDesktopBridge.Core.Hosting;

namespace PixelDesktopBridge.App;

/// <summary>Puts engine and window together.</summary>
public sealed partial class App : Application
{
    private ILogger? _logger;
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        DebugSettings.XamlResourceReferenceFailed += (_, e) => LogMissingResource(e.Message);
        UnhandledException += (_, e) => LogCrash(e.Exception, e.Message);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => LogForgottenError(e.Exception);
    }

    /// <summary>For example "1.0.0".</summary>
    private static string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";

    /// <summary>The window restores the phone and stops the engine when it is closed.</summary>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        nint handle = 0;
        var engine = new Engine(new EngineOptions
        {
            ProgramFolder = Path.Combine(AppContext.BaseDirectory, "scrcpy"),
            DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PixelDesktopBridge"),
            CanPlaySound = SoundOutput.IsThere,
            GetScreens = () => Monitors.Read(handle),

            // For development and for the tests that run without a phone.
            AcceptsEmulators = Environment.GetEnvironmentVariable("PDB_ALLOW_EMULATOR") == "1",
        });
        _logger = engine.Log.CreateLogger(nameof(App));
        LogStart(_logger, Version, Environment.OSVersion.VersionString);
        _window = new MainWindow(engine, Version);
        handle = _window.Handle;
        _window.Activate();
        AppInstance.GetCurrent().Activated += (_, _) => _window.DispatcherQueue.TryEnqueue(_window.ComeToFront);
    }

    /// <summary>
    /// The phone needs no help when this happens: it notices that the connection is gone and restores itself.
    /// </summary>
    private void LogCrash(Exception? exception, string message = "")
    {
        if (_logger is not null)
        {
            LogCrash(_logger, exception, message);
        }

        Debug.WriteLine(exception);
    }

    private void LogMissingResource(string message)
    {
        if (_logger is not null)
        {
            LogMissingResource(_logger, message);
        }
    }

    private void LogForgottenError(Exception exception)
    {
        if (_logger is not null)
        {
            LogForgottenError(_logger, exception);
        }
    }

    [LoggerMessage(LogLevel.Information, "PixelDesktopBridge {Version} on {System}.")]
    private static partial void LogStart(ILogger logger, string version, string system);

    [LoggerMessage(LogLevel.Critical, "PixelDesktopBridge has to close because of an unexpected error. {Message}")]
    private static partial void LogCrash(ILogger logger, Exception? exception, string message);

    [LoggerMessage(LogLevel.Error, "Part of the window is missing. {Message}")]
    private static partial void LogMissingResource(ILogger logger, string message);

    [LoggerMessage(LogLevel.Warning, "An error in the background had no consequences.")]
    private static partial void LogForgottenError(ILogger logger, Exception exception);
}
