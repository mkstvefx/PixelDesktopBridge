using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Wallpapers;
using PixelDesktopBridge.Core.Workspaces;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Session;

/// <summary>A session with a fake phone and a real process in the place of scrcpy.</summary>
public abstract class SessionTest : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pdb-session-").FullName;
    private readonly FakeEngine _engine;
    private DesktopSession? _session;

    protected SessionTest()
    {
        Wallpaper = new WallpaperStore(Path.Combine(_folder, "wallpaper.jpg"), Microsoft.Extensions.Logging.Abstractions.NullLogger<WallpaperStore>.Instance);
        _engine = new FakeEngine { Wallpaper = Wallpaper };
    }

    protected WallpaperStore Wallpaper { get; }

    protected void ForgetWallpaper() => File.Delete(Path.Combine(_folder, "wallpaper.jpg"));

    protected WorkspaceStorage Workspaces => _engine.Workspaces;

    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    protected static SessionOptions Options { get; } = new() { Client = new ClientOptions { Width = 1920, Height = 1080, Density = 160 } };

    protected static SessionTimings Fast => FakeEngine.Fast;

    private protected FakeEngine Engine => _engine;

    private protected FakePhone Phone => _engine.Phone;

    private protected TestLog Log => _engine.Log;

    public async ValueTask InitializeAsync()
    {
        await Phone.PlugInAsync();
        _engine.Monitor.Start();
    }

    public async ValueTask DisposeAsync()
    {
        if (_session is not null)
        {
            await _session.DisposeAsync();
        }

        await _engine.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
        GC.SuppressFinalize(this);
    }

    protected static async Task<SessionState> UntilAsync(DesktopSession session, Func<SessionState, bool> condition)
    {
        await UntilAsync(() => condition(session.State) || session.State.Phase == SessionPhase.Ended);
        SessionState state = session.State;
        Assert.True(condition(state), $"The session ended before: {state}");
        return state;
    }

    protected static Task UntilAsync(Func<bool> condition) => FakeEngine.UntilAsync(condition);

    protected SessionServices Services(ClientInstallation installation, SessionTimings timings) => _engine.Services(installation, timings);

    protected async Task<DesktopSession> StartAsync(SessionOptions? options = null, SessionTimings? timings = null, ClientInstallation? installation = null)
    {
        DeviceSnapshot snapshot = await _engine.Monitor.WaitForAsync(s => s.Devices.Count > 0, Token);
        return _session = DesktopSession.Start(_engine.Services(installation, timings), snapshot.Devices[0], options ?? Options);
    }
}
