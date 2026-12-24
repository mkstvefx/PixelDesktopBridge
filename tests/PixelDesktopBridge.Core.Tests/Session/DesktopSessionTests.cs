using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Session;

/// <summary>The session against a fake phone and a real process in the place of scrcpy.</summary>
public sealed class DesktopSessionTests : IAsyncLifetime
{
    private static readonly SessionTimings Fast = new()
    {
        Display = TimeSpan.FromSeconds(10),
        Desktop = TimeSpan.FromSeconds(1),
        Reconnect = TimeSpan.FromSeconds(10),
        Close = TimeSpan.FromSeconds(3),
        Watch = TimeSpan.FromMilliseconds(40),
        Wait = TimeSpan.FromMilliseconds(20),
    };

    private static readonly SessionOptions Options = new() { Client = new ClientOptions { Width = 1920, Height = 1080, Density = 160 } };

    private readonly FakeAdbServer _server = new();
    private readonly TestLog _log = new();
    private readonly FakePhone _phone;
    private readonly AdbClient _adb;
    private readonly AdbServer _adbServer;
    private readonly DeviceMonitor _monitor;
    private DesktopSession? _session;

    public DesktopSessionTests()
    {
        _phone = new FakePhone(_server);
        _adb = new AdbClient(_server.Port);
        _adbServer = new AdbServer(_adb, "adb-is-not-needed", new LoggerFor<AdbServer>(_log));
        _monitor = new DeviceMonitor(_adb, _adbServer, new LoggerFor<DeviceMonitor>(_log));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _phone.PlugInAsync();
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
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join('\n', _log.Lines.Prepend("--- log").Append("--- phone").Concat(_phone.Log)));
    }

    [Fact]
    public async Task Shows_the_desktop_and_restores_the_phone_at_the_end()
    {
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });

        SessionState running = await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: true, Decoder: not null, FramesPerSecond: not null });
        Assert.Equal((2, 1920, 1080), (running.Desktop?.Id, running.Desktop?.Width, running.Desktop?.Height));
        Assert.Equal(("direct3d11", "d3d11va", 60), (running.Renderer, running.Decoder, running.FramesPerSecond));
        Assert.Equal(0, running.Reconnections);
        Assert.True(_phone.IsPanelOff);

        await session.StopAsync();

        Assert.Equal((SessionPhase.Ended, null), (session.State.Phase, session.State.Error));
        Assert.False(_phone.IsPanelOff);
        List<string> log = [.. _phone.Log];
        Assert.Equal("guardian started", log[0]); // before anything is changed
        Assert.True(log.IndexOf("set global stay_on_while_plugged_in 7") < log.FindIndex(l => l.StartsWith("display 2 1920x1080/160", StringComparison.Ordinal)));
        Assert.True(log.IndexOf("panel off") > log.FindIndex(l => l.StartsWith("display 2", StringComparison.Ordinal)), "the panel goes off once the desktop is visible");
        Assert.True(log.IndexOf("client gone") < log.IndexOf("end"));
        Assert.Equal("restored on request", log[^1]);
    }

    [Fact]
    public async Task An_ordinary_display_is_not_passed_off_as_a_desktop()
    {
        _phone.MakesDesktops = false;
        DesktopSession session = await StartAsync();
        var phases = new List<SessionPhase>();
        session.Changed += (_, _) => { lock (phases) { phases.Add(session.State.Phase); } };

        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.NoDesktop, session.State.Error?.Kind);
        Assert.Contains("can host apps: False", session.State.Error?.Details[0], StringComparison.Ordinal);
        Assert.DoesNotContain(SessionPhase.Running, phases);
        Assert.Single(_phone.Clients);
        Assert.Equal("restored on request", _phone.Log.Last());
    }

    [Fact]
    public async Task Closing_the_window_ends_the_session()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        await _phone.Clients.Last().ExitAsync(0);
        await session.Completion.WaitAsync(Token);

        Assert.Equal((SessionPhase.Ended, null), (session.State.Phase, session.State.Error));
        Assert.Single(_phone.Clients);
        Assert.Equal("restored on request", _phone.Log.Last());
    }

    [Fact]
    public async Task A_locked_phone_is_waited_for()
    {
        _phone.IsLocked = _phone.HasPin = true;
        DesktopSession session = await StartAsync();

        SessionState waiting = await UntilAsync(session, s => s.Phase == SessionPhase.WaitingForUnlock);
        Assert.True(waiting.IsPhoneLocked);
        Assert.Empty(_phone.Clients);
        Assert.Single(_phone.Log, l => l == "wm dismiss-keyguard");

        _phone.IsLocked = false;
        Assert.False((await UntilAsync(session, s => s.Phase == SessionPhase.Running)).IsPhoneLocked);
    }

    [Fact]
    public async Task A_lock_screen_without_protection_is_opened()
    {
        _phone.IsLocked = _phone.IsAsleep = true;
        DesktopSession session = await StartAsync();

        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        Assert.Contains("input keyevent 224", _phone.Log);
        Assert.False(_phone.IsLocked);
    }

    [Fact]
    public async Task The_phone_can_be_unlocked_in_a_window_of_its_own()
    {
        _phone.IsLocked = _phone.HasPin = true;
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });
        await UntilAsync(session, s => s.Phase == SessionPhase.WaitingForUnlock);

        await session.ShowPhoneScreenAsync(Token);
        await UntilAsync(() => _phone.Log.Contains("phone screen shown"));
        _phone.IsLocked = false;

        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: true });
        List<string> log = [.. _phone.Log];
        Assert.True(log.IndexOf("phone screen closed") < log.IndexOf("panel off"));
        Assert.Equal(2, _phone.Clients.Count);
    }

    [Fact]
    public async Task Locking_the_phone_during_a_session_does_not_end_it()
    {
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: true });

        _phone.IsLocked = _phone.HasPin = true;
        Assert.Equal(SessionPhase.Running, (await UntilAsync(session, s => s.IsPhoneLocked)).Phase);

        // The phone's own screen has to be on to show the lock screen, and goes off again afterwards.
        await session.ShowPhoneScreenAsync(Token);
        await UntilAsync(session, s => !s.IsPanelOff);
        await UntilAsync(() => _phone.Log.Contains("phone screen shown"));
        _phone.IsLocked = false;

        await UntilAsync(session, s => s is { IsPhoneLocked: false, IsPanelOff: true });
        Assert.Contains("phone screen closed", _phone.Log);
        Assert.False(_phone.Clients.First().Gone.IsCompleted);
    }

    [Fact]
    public async Task After_a_lost_connection_the_desktop_comes_back_with_its_windows()
    {
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        _phone.Open(51, "com.example.lower");
        _phone.Open(52, "com.example.upper");
        await UntilAsync(session, s => s is { Windows.Count: 2, IsPanelOff: true });

        await _phone.UnplugAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Reconnecting);
        await UntilAsync(() => _phone.Log.Contains("restored by itself"));
        Assert.Equal(["com.example.upper", "com.example.lower"], _phone.AppsOn(0));

        await _phone.PlugInAsync();
        SessionState again = await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: true, Windows.Count: 2 });

        Assert.Equal((3, 1), (again.Desktop?.Id, again.Reconnections));
        Assert.Equal(["com.example.upper", "com.example.lower"], _phone.AppsOn(3));
        Assert.Contains($"moveTaskToDesk 51 {FakePhone.DeskOf(3)}", _phone.Log.First(l => l.Contains("moveTaskToDesk", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Windows_from_before_a_restart_of_the_phone_are_forgotten()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        _phone.Open(51, "com.example.app");
        await UntilAsync(session, s => s.Windows.Count == 1);

        await _phone.UnplugAsync();
        _phone.BootCount++;
        await UntilAsync(session, s => s.Phase == SessionPhase.Reconnecting);
        await _phone.PlugInAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        Assert.DoesNotContain(_phone.Log, l => l.Contains("moveTaskToDesk", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Gives_up_when_the_phone_does_not_come_back()
    {
        DesktopSession session = await StartAsync(timings: Fast with { Reconnect = TimeSpan.FromMilliseconds(300) });
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        await _phone.UnplugAsync();
        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.PhoneGone, session.State.Error?.Kind);
    }

    [Fact]
    public async Task Gives_up_when_the_client_fails_again_and_again()
    {
        _phone.ClientScript = async client =>
        {
            await client.PrintErrorAsync("ERROR: Could not open video device");
            await client.ExitAsync(1);
        };
        DesktopSession session = await StartAsync();

        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.Client, session.State.Error?.Kind);
        Assert.Equal(["Could not open video device"], session.State.Error?.Details);
        Assert.Equal(3, _phone.Clients.Count);
        Assert.Equal("restored on request", _phone.Log.Last());
    }

    [Fact]
    public async Task Survives_a_crash_of_the_client()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        _phone.Open(51, "com.example.app");
        await UntilAsync(session, s => s.Windows.Count == 1);

        await _phone.Clients.Last().ExitAsync(139);

        SessionState again = await UntilAsync(session, s => s is { Reconnections: 1, Phase: SessionPhase.Running, Windows.Count: 1 });
        Assert.Equal(3, again.Desktop?.Id);
    }

    [Fact]
    public async Task Stop_works_while_the_desktop_is_still_starting()
    {
        _phone.ClientScript = client => client.Gone; // says nothing
        DesktopSession session = await StartAsync();
        await UntilAsync(() => !_phone.Clients.IsEmpty);

        await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), Token);

        Assert.Equal((SessionPhase.Ended, null), (session.State.Phase, session.State.Error));
        Assert.True(_phone.Clients.Last().Gone.IsCompleted);
        Assert.Equal("restored on request", _phone.Log.Last());
    }

    [Fact]
    public async Task A_client_that_does_not_close_is_ended()
    {
        DesktopSession session = await StartAsync(timings: Fast with { Close = TimeSpan.FromMilliseconds(300) });
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        await _phone.Clients.Last().BecomeStubbornAsync();
        await UntilAsync(() => _log.Lines.Any(l => l.Contains("stubborn", StringComparison.Ordinal)));

        await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), Token);

        Assert.Null(session.State.Error);
        Assert.Contains(_log.Lines, l => l.Contains("did not close in time", StringComparison.Ordinal) || OperatingSystem.IsWindows());
        Assert.Equal("restored on request", _phone.Log.Last());
    }

    [Fact]
    public async Task The_panel_follows_the_buttons()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Assert.False(_phone.IsPanelOff);

        Assert.True(await session.SetPanelAsync(on: false, Token));
        Assert.True(session.State.IsPanelOff);
        Assert.True(_phone.IsPanelOff);

        Assert.True(await session.SetPanelAsync(on: true, Token));
        Assert.False(session.State.IsPanelOff);
        Assert.False(_phone.IsPanelOff);
        Assert.Equal(SessionPhase.Running, session.State.Phase);
    }

    [Fact]
    public async Task A_panel_that_stays_on_is_not_reported_as_off()
    {
        _phone.RefusesPanelOff = true;
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        Assert.False(await session.SetPanelAsync(on: false, Token));

        Assert.False(session.State.IsPanelOff);
        Assert.Equal(SessionPhase.Running, session.State.Phase);
    }

    [Fact]
    public async Task A_panel_switched_on_at_the_phone_stays_on()
    {
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: true });

        await _phone.ReportAsync("event panel on");
        await UntilAsync(session, s => !s.IsPanelOff);
        await _phone.Clients.Last().ExitAsync(1);
        await UntilAsync(session, s => s is { Reconnections: 1, Phase: SessionPhase.Running });

        Assert.Single(_phone.Log, l => l == "panel off");
        Assert.False(_phone.IsPanelOff);
    }

    [Fact]
    public async Task A_new_resolution_reopens_the_window_with_the_same_apps()
    {
        SessionOptions options = Options;
        DesktopSession session = await StartAsync(options);
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        _phone.Open(51, "com.example.app");
        await UntilAsync(session, s => s.Windows.Count == 1);

        await session.ApplyAsync(options with { Client = options.Client with { Width = 2560, Height = 1440 } }, Token);

        SessionState changed = await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Desktop.Width: 2560, Windows.Count: 1 });
        Assert.Equal((0, SessionPhase.Running), (changed.Reconnections, changed.Phase));
        Assert.Equal(["com.example.app"], _phone.AppsOn(3));
        Assert.Single(_phone.Log, l => l == "guardian started");
    }

    [Fact]
    public async Task A_new_scale_keeps_the_window()
    {
        SessionOptions options = Options;
        DesktopSession session = await StartAsync(options);
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        await session.ApplyAsync(options with { Client = options.Client with { Density = 240 }, LocksPhoneAtEnd = true, ShowsOnScreenKeyboard = true }, Token);

        Assert.Contains("wm density 240 -d 2", _phone.Log);
        Assert.Contains("lock-at-end yes", _phone.Log);
        Assert.Contains("set secure show_ime_with_hard_keyboard 1", _phone.Log);
        Assert.Single(_phone.Clients);
    }

    [Fact]
    public async Task Missing_files_are_reported_before_the_phone_is_touched()
    {
        ClientInstallation broken = FakeClient.Installation with { ServerPath = "/nowhere/pixeldesktopbridge-server" };
        DesktopSession session = await StartAsync(installation: broken);

        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.Installation, session.State.Error?.Kind);
        Assert.Equal(["/nowhere/pixeldesktopbridge-server"], session.State.Error?.Details);
        Assert.Empty(_phone.Log);
    }

    [Fact]
    public async Task A_program_that_cannot_be_started_is_reported()
    {
        DesktopSession session = await StartAsync(installation: FakeClient.Installation with { ClientPath = FakeClient.Installation.ServerPath });

        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.Client, session.State.Error?.Kind);
        Assert.Equal("restored on request", _phone.Log.Last());
    }

    [Fact]
    public void Phones_on_the_network_are_refused()
    {
        var device = new AdbDevice { Serial = "192.168.0.7:5555", State = AdbDeviceState.Online, Connection = AdbConnectionType.Network };

        Assert.Throws<ArgumentException>(() => DesktopSession.Start(Services(FakeClient.Installation, Fast), device, Options));
    }

    [Theory]
    [InlineData(false, 1920, 1080, 1600, 1200, 900)]
    [InlineData(false, 1280, 720, 1000, 1000, 562)]
    [InlineData(true, 1920, 1080, 1600, 1200, 1200)]
    public void A_window_takes_the_shape_of_the_desktop(bool followsWindow, int width, int height, int windowWidth, int windowHeight, int expectedHeight)
    {
        WindowPlacement fitted = DesktopSession.Fit(
            new WindowPlacement(5, 6, windowWidth, windowHeight),
            Options.Client with { Width = width, Height = height, FollowsWindow = followsWindow });

        Assert.Equal(new WindowPlacement(5, 6, windowWidth, expectedHeight), fitted);
    }

    private static async Task<SessionState> UntilAsync(DesktopSession session, Func<SessionState, bool> condition)
    {
        await UntilAsync(() => condition(session.State) || session.State.Phase == SessionPhase.Ended);
        SessionState state = session.State;
        Assert.True(condition(state), $"The session ended before: {state}");
        return state;
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private SessionServices Services(ClientInstallation installation, SessionTimings timings) =>
        new(_adb, _monitor, new PhoneShell(_adb), installation, _log) { Timings = timings };

    private async Task<DesktopSession> StartAsync(SessionOptions? options = null, SessionTimings? timings = null, ClientInstallation? installation = null)
    {
        DeviceSnapshot snapshot = await _monitor.WaitForAsync(s => s.Devices.Count > 0, Token);
        return _session = DesktopSession.Start(Services(installation ?? FakeClient.Installation, timings ?? Fast), snapshot.Devices[0], options ?? Options);
    }
}
