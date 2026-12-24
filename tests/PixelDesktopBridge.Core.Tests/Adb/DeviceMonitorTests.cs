using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Adb;

public sealed class DeviceMonitorTests : IAsyncLifetime
{
    private readonly FakeAdbServer _server = new();
    private readonly TestLog _log = new();
    private readonly AdbClient _client;
    private readonly AdbServer _adbServer;
    private readonly DeviceMonitor _monitor;

    public DeviceMonitorTests()
    {
        _client = new AdbClient(_server.Port);
        _adbServer = new AdbServer(_client, "/nowhere/adb", new LoggerFor<AdbServer>(_log));
        _monitor = new DeviceMonitor(_client, _adbServer, new LoggerFor<DeviceMonitor>(_log));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await _monitor.DisposeAsync();
        await _adbServer.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Reports_phones_as_they_come_and_go()
    {
        int changes = 0;
        _monitor.Changed += (_, _) => Interlocked.Increment(ref changes);
        _monitor.Start();
        var phone = new FakePhone(_server);

        await phone.PlugInAsync();
        AdbDevice device = Assert.Single((await _monitor.WaitForAsync(s => s.Devices.Count > 0, Token)).Devices);
        Assert.Equal((FakePhone.Serial, true, AdbConnectionType.Usb, 10000), (device.Serial, device.IsOnline, device.Connection, device.MaxSpeedMbps));

        await phone.UnplugAsync();
        Assert.Null((await _monitor.WaitForAsync(s => s.Devices.Count == 0, Token)).Problem);
        Assert.InRange(changes, 2, 3); // the list may have been empty at first
    }

    [Fact]
    public async Task Keeps_serial_numbers_out_of_the_log()
    {
        _monitor.Start();
        await new FakePhone(_server).PlugInAsync();
        await _monitor.WaitForAsync(s => s.Devices.Count > 0, Token);

        Assert.Contains(_log.Lines, l => l.Contains("Pixel 9 Pro XL", StringComparison.Ordinal));
        Assert.DoesNotContain(_log.Lines, l => l.Contains(FakePhone.Serial, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Connects_again_when_the_server_was_restarted()
    {
        await new FakePhone(_server).PlugInAsync();
        _monitor.Start();
        await _monitor.WaitForAsync(s => s.Devices.Count > 0, Token);

        _server.DropAllConnections();

        Assert.Empty((await _monitor.WaitForAsync(s => s.Problem is not null, Token)).Devices);
        Assert.Null((await _monitor.WaitForAsync(s => s.Devices.Count > 0, Token)).Problem);
    }

    [Fact]
    public async Task Says_why_there_is_no_list()
    {
        await _server.DisposeAsync(); // and the program that could start another one does not exist
        _monitor.Start();

        DeviceSnapshot snapshot = await _monitor.WaitForAsync(s => s.Problem is not null, Token);

        Assert.Empty(snapshot.Devices);
        Assert.Equal(AdbFailure.ServerUnavailable, snapshot.Problem?.Failure);
        Assert.StartsWith("adb could not be started", snapshot.Problem?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_that_runs_already_is_shared()
    {
        await _adbServer.EnsureRunningAsync(Token); // would fail if it tried to start the program
        await _adbServer.DisposeAsync();

        Assert.Equal(41, await _client.GetServerVersionAsync(Token)); // and has not been stopped
    }

    [Fact]
    public void Adb_is_kept_off_the_network()
    {
        var environment = new Dictionary<string, string?>
        {
            ["ADB_SERVER_SOCKET"] = "tcp:10.0.0.1:5037",
            ["ANDROID_ADB_SERVER_ADDRESS"] = "10.0.0.1",
            ["ADB_TRACE"] = "all",
            ["PATH"] = "/bin",
        };

        AdbServer.Harden(environment);

        Assert.Equal(["ADB_MDNS=0", "ADB_MDNS_AUTO_CONNECT=0", "PATH=/bin"], environment.Select(e => $"{e.Key}={e.Value}").Order(StringComparer.Ordinal));
    }
}
