using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Session;

/// <summary>A session with a fake phone and a real process in the place of scrcpy.</summary>
public abstract class SessionTest : IAsyncLifetime
{
    private readonly FakeAdbServer _server = new();
    private readonly AdbClient _adb;
    private readonly AdbServer _adbServer;
    private readonly DeviceMonitor _monitor;
    private DesktopSession? _session;

    protected SessionTest()
    {
        Phone = new FakePhone(_server);
        _adb = new AdbClient(_server.Port);
        _adbServer = new AdbServer(_adb, "adb-is-not-needed", new LoggerFor<AdbServer>(Log));
        _monitor = new DeviceMonitor(_adb, _adbServer, new LoggerFor<DeviceMonitor>(Log));
    }

    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    protected static SessionOptions Options { get; } = new() { Client = new ClientOptions { Width = 1920, Height = 1080, Density = 160 } };

    protected static SessionTimings Fast { get; } = new()
    {
        Display = TimeSpan.FromSeconds(10),
        Desktop = TimeSpan.FromSeconds(1),
        Reconnect = TimeSpan.FromSeconds(10),
        Close = TimeSpan.FromSeconds(3),
        Watch = TimeSpan.FromMilliseconds(40),
        Wait = TimeSpan.FromMilliseconds(20),
    };

    private protected FakePhone Phone { get; }

    private protected TestLog Log { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await Phone.PlugInAsync();
        _monitor.Start();
    }

    public async ValueTask DisposeAsync()
    {
        if (_session is not null)
        {
            await _session.DisposeAsync();
        }

        await _monitor.DisposeAsync();
        await _adbServer.DisposeAsync();
        await _server.DisposeAsync();
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join('\n', Log.Lines.Prepend("--- log").Append("--- phone").Concat(Phone.Log)));
        GC.SuppressFinalize(this);
    }

    protected static async Task<SessionState> UntilAsync(DesktopSession session, Func<SessionState, bool> condition)
    {
        await UntilAsync(() => condition(session.State) || session.State.Phase == SessionPhase.Ended);
        SessionState state = session.State;
        Assert.True(condition(state), $"The session ended before: {state}");
        return state;
    }

    protected static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    protected SessionServices Services(ClientInstallation installation, SessionTimings timings) =>
        new(_adb, _monitor, new PhoneShell(_adb), installation, Log) { Timings = timings };

    protected async Task<DesktopSession> StartAsync(SessionOptions? options = null, SessionTimings? timings = null, ClientInstallation? installation = null)
    {
        DeviceSnapshot snapshot = await _monitor.WaitForAsync(s => s.Devices.Count > 0, Token);
        return _session = DesktopSession.Start(Services(installation ?? FakeClient.Installation, timings ?? Fast), snapshot.Devices[0], options ?? Options);
    }
}
