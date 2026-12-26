using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Session;

/// <summary>From the start of a session to its end.</summary>
public sealed class DesktopSessionTests : SessionTest
{
    [Fact]
    public async Task Shows_the_desktop_and_restores_the_phone_at_the_end()
    {
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });

        SessionState running = await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: true, Decoder: not null, FramesPerSecond: not null });
        Assert.Equal((2, 1920, 1080), (running.Desktop?.Id, running.Desktop?.Width, running.Desktop?.Height));
        Assert.Equal(("direct3d11", "d3d11va", 60), (running.Renderer, running.Decoder, running.FramesPerSecond));
        Assert.Equal(0, running.Reconnections);
        Assert.True(Phone.IsPanelOff);

        await session.StopAsync();

        Assert.Equal((SessionPhase.Ended, null), (session.State.Phase, session.State.Error));
        Assert.False(Phone.IsPanelOff);
        List<string> log = [.. Phone.Log];
        Assert.Equal("guardian started", log[0]); // before anything is changed
        Assert.True(log.IndexOf("set global stay_on_while_plugged_in 7") < log.FindIndex(l => l.StartsWith("display 2 1920x1080/160", StringComparison.Ordinal)));
        Assert.True(log.IndexOf("panel off") > log.FindIndex(l => l.StartsWith("display 2", StringComparison.Ordinal)), "the panel goes off once the desktop is visible");
        Assert.True(log.IndexOf("client gone") < log.IndexOf("end"));
        Assert.Equal("restored on request", log[^1]);
    }

    [Fact]
    public async Task An_ordinary_display_is_not_passed_off_as_a_desktop()
    {
        Phone.MakesDesktops = false;
        DesktopSession session = await StartAsync();
        var phases = new List<SessionPhase>();
        session.Changed += (_, _) => { lock (phases) { phases.Add(session.State.Phase); } };

        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.NoDesktop, session.State.Error?.Kind);
        Assert.Contains("can host apps: False", session.State.Error?.Details[0], StringComparison.Ordinal);
        Assert.DoesNotContain(SessionPhase.Running, phases);
        Assert.Equal(2, Phone.Clients.Count);
        Assert.Equal("restored on request", Phone.LastWord);
    }

    [Fact]
    public async Task A_display_that_Android_has_overlooked_is_replaced()
    {
        Phone.OverlookedDisplays = 1;

        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        Assert.Equal((2, 0), (Phone.Clients.Count, session.State.Reconnections));
    }

    [Fact]
    public async Task Closing_the_window_ends_the_session()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        await Phone.Clients.Last().ExitAsync(0);
        await session.Completion.WaitAsync(Token);

        Assert.Equal((SessionPhase.Ended, null), (session.State.Phase, session.State.Error));
        Assert.Single(Phone.Clients);
        Assert.Equal("restored on request", Phone.LastWord);
    }

    [Fact]
    public async Task A_locked_phone_is_waited_for()
    {
        Phone.IsLocked = Phone.HasPin = true;
        DesktopSession session = await StartAsync();

        SessionState waiting = await UntilAsync(session, s => s.Phase == SessionPhase.WaitingForUnlock);
        Assert.True(waiting.IsPhoneLocked);
        Assert.Empty(Phone.Clients);
        Assert.Single(Phone.Log, l => l == "wm dismiss-keyguard");

        Phone.IsLocked = false;
        Assert.False((await UntilAsync(session, s => s.Phase == SessionPhase.Running)).IsPhoneLocked);
    }

    [Fact]
    public async Task No_desktop_is_opened_while_the_lock_screen_is_just_going_away()
    {
        Phone.IsLocked = Phone.HasPin = true;
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.WaitingForUnlock);

        Phone.LocksAgain = true;
        Phone.IsLocked = false;
        await UntilAsync(() => !Phone.LocksAgain);
        await UntilAsync(session, s => s is { Phase: SessionPhase.WaitingForUnlock, IsPhoneLocked: true });
        Assert.Empty(Phone.Clients);

        Phone.IsLocked = false;
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Assert.Single(Phone.Clients);
    }

    [Fact]
    public async Task A_lock_screen_without_protection_is_opened()
    {
        Phone.IsLocked = Phone.IsAsleep = true;
        DesktopSession session = await StartAsync();

        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        Assert.Contains("input keyevent 224", Phone.Log);
        Assert.False(Phone.IsLocked);
    }

    [Fact]
    public async Task Stop_works_while_the_desktop_is_still_starting()
    {
        Phone.ClientScript = client => client.Gone; // says nothing
        DesktopSession session = await StartAsync();
        await UntilAsync(() => !Phone.Clients.IsEmpty);

        await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), Token);

        Assert.Equal((SessionPhase.Ended, null), (session.State.Phase, session.State.Error));
        Assert.Equal("restored on request", Phone.LastWord);
        await Phone.Clients.Last().Gone.WaitAsync(TimeSpan.FromSeconds(5), Token);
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
}
