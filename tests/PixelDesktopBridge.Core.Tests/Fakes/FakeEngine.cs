using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Wallpapers;
using PixelDesktopBridge.Core.Workspaces;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Fakes;

/// <summary>The engine with a fake phone and a real process in the place of scrcpy.</summary>
internal sealed class FakeEngine : IAsyncDisposable
{
    private readonly FakeAdbServer _server = new();
    private readonly AdbServer _adbServer;

    public FakeEngine()
    {
        Phone = new FakePhone(_server);
        Adb = new AdbClient(_server.Port);
        _adbServer = new AdbServer(Adb, "adb-is-not-needed", new LoggerFor<AdbServer>(Log));
        Monitor = new DeviceMonitor(Adb, _adbServer, new LoggerFor<DeviceMonitor>(Log));
    }

    public static SessionTimings Fast { get; } = new()
    {
        Display = TimeSpan.FromSeconds(10),
        Desktop = TimeSpan.FromSeconds(1),
        Reconnect = TimeSpan.FromSeconds(10),
        Close = TimeSpan.FromSeconds(3),
        Watch = TimeSpan.FromMilliseconds(40),
        Wait = TimeSpan.FromMilliseconds(20),
        Move = TimeSpan.FromMilliseconds(200),
        Taskbar = TimeSpan.FromMilliseconds(200),
        TaskbarAgain = TimeSpan.FromMilliseconds(50),
    };

    public FakePhone Phone { get; }

    public AdbClient Adb { get; }

    public DeviceMonitor Monitor { get; }

    public TestLog Log { get; } = new();

    public WallpaperStore? Wallpaper { get; init; }

    public WorkspaceStorage Workspaces => new(Adb, new LoggerFor<WorkspaceStorage>(Log));

    public static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    /// <summary>Whether the application can see that this computer has something that plays sound.</summary>
    public bool HasSoundOutput { get; set; } = true;

    public SessionServices Services(ClientInstallation? installation = null, SessionTimings? timings = null) =>
        new(Adb, Monitor, new PhoneShell(Adb), installation ?? FakeClient.Installation, Log) { Timings = timings ?? Fast, Wallpaper = Wallpaper, Workspaces = Workspaces, CanPlaySound = () => HasSoundOutput };

    public async ValueTask DisposeAsync()
    {
        await Monitor.DisposeAsync();
        await _adbServer.DisposeAsync();
        await _server.DisposeAsync();
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join('\n', Log.Lines.Prepend("--- log").Append("--- phone").Concat(Phone.Log)));
    }
}
