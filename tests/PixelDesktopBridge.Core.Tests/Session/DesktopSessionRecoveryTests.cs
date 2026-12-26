using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Session;

/// <summary>What a session does when something breaks.</summary>
public sealed class DesktopSessionRecoveryTests : SessionTest
{
    [Fact]
    public async Task After_a_lost_connection_the_desktop_comes_back_with_its_windows()
    {
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.lower");
        Phone.Open(52, "com.example.upper");
        await UntilAsync(session, s => s is { Windows.Count: 2, IsPanelOff: true });

        await Phone.UnplugAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Reconnecting);
        await UntilAsync(() => Phone.Log.Contains("restored by itself"));
        Assert.Equal(["com.example.upper", "com.example.lower"], Phone.AppsOn(0));

        await Phone.PlugInAsync();
        SessionState again = await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: true, Windows.Count: 2 });

        Assert.Equal((3, 1), (again.Desktop?.Id, again.Reconnections));
        Assert.Equal(["com.example.upper", "com.example.lower"], Phone.AppsOn(3));
        Assert.Equal(["place 3 51 com.example.lower 5 10 20 810 620", "place 3 52 com.example.upper 5 10 20 810 620"], Phone.Placed);
    }

    [Fact]
    public async Task Apps_that_still_run_come_back_even_if_our_own_program_does_not_work()
    {
        Phone.RefusesWorkspaces = true;
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.lower");
        Phone.Open(52, "com.example.upper");
        await UntilAsync(session, s => s.Windows.Count == 2);
        Phone.SkippedMoves = 1;

        await Phone.UnplugAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Reconnecting);
        await Phone.PlugInAsync();
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Windows.Count: 2 });

        Assert.Equal(["com.example.upper", "com.example.lower"], Phone.AppsOn(3));
    }

    [Fact]
    public async Task An_app_that_was_opened_just_before_the_resolution_changes_comes_along()
    {
        SessionOptions options = Options;
        DesktopSession session = await StartAsync(options, Fast with { Watch = TimeSpan.FromMinutes(1) });
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        await UntilAsync(() => session.State.Desktop is not null);
        Phone.Open(51, "com.example.last");

        await session.ApplyAsync(options with { Client = options.Client with { Width = 2560, Height = 1440 } }, Token);
        await UntilAsync(() => Phone.AppsOn(3).Count == 1);

        Assert.Equal(["com.example.last"], Phone.AppsOn(3));
    }

    [Fact]
    public async Task A_window_that_Android_left_behind_the_desktop_is_put_onto_it()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.SkippedMoves = 1;

        Phone.OpenBehind(51, "com.example.app");

        await UntilAsync(session, s => s.Windows is [{ IsLost: false }]);
        Assert.Equal(["com.example.app"], Phone.AppsOn(2));
    }

    [Fact]
    public async Task An_app_that_opens_in_fullscreen_gets_a_window_once()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        Phone.OpenFullscreen(51, "com.example.app");
        await UntilAsync(session, s => s.Windows is [{ IsFreeform: true }]);

        // Now somebody chooses fullscreen for it.
        Phone.OpenFullscreen(51, "com.example.app");
        await UntilAsync(session, s => s.Windows is [{ IsFullscreen: true }]);
        await Task.Delay(300, Token);
        Assert.True(session.State.Windows is [{ IsFullscreen: true }]);

        Assert.True(await session.PutAppsIntoWindowsAsync(Token));
        await UntilAsync(session, s => s.Windows is [{ IsFreeform: true }]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_launcher_that_draws_no_taskbar_is_started_again_under_the_open_desktop(bool isStuckFromTheStart)
    {
        Phone.IsLauncherStuck = isStuckFromTheStart;
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.app");
        await UntilAsync(session, s => s.Windows.Count == 1);
        await Task.Delay(300, Token);

        Phone.IsLauncherStuck = Phone.IsLauncherStuck || !isStuckFromTheStart;
        await UntilAsync(() => !Phone.IsLauncherStuck);
        await Task.Delay(500, Token);

        Assert.Single(Phone.Clients);
        Assert.Single(Phone.Log, l => l.StartsWith("am force-stop", StringComparison.Ordinal));
        Assert.False(session.State.IsTaskbarMissing);
        Assert.Single(session.State.Windows);
    }

    [Fact]
    public async Task A_desktop_without_a_taskbar_is_opened_once_more_with_its_windows()
    {
        Phone.DesktopsWithoutTaskbar = 1;
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.app");

        SessionState state = await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Desktop.Id: 3, Windows.Count: 1 });
        await Task.Delay(500, Token);

        Assert.False(state.IsTaskbarMissing);
        Assert.Equal(["com.example.app"], Phone.AppsOn(3));
        Assert.Equal(2, Phone.Clients.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_empty_desktop_without_a_taskbar_is_opened_once_more_instead_of_the_launcher(bool isMissingFromTheStart)
    {
        Phone.DesktopsWithoutTaskbar = isMissingFromTheStart ? 1 : 0;
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        await Task.Delay(300, Token);
        Phone.DesktopsWithoutTaskbar = 1;

        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Desktop.Id: 3 });
        await Task.Delay(500, Token);

        Assert.False(session.State.IsTaskbarMissing);
        Assert.Equal(2, Phone.Clients.Count);
        Assert.DoesNotContain(Phone.Log, l => l.StartsWith("am force-stop", StringComparison.Ordinal));
    }

    [Fact]
    public async Task If_that_does_not_bring_the_taskbar_the_session_goes_on_and_says_so()
    {
        Phone.DesktopsWithoutTaskbar = 9;
        DesktopSession session = await StartAsync();

        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsTaskbarMissing: true });
        await Task.Delay(500, Token);

        Assert.Equal(2, Phone.Clients.Count);
        Assert.Equal(SessionPhase.Running, session.State.Phase);
    }

    [Fact]
    public async Task A_taskbar_that_disappears_later_is_reported_and_comes_back_on_request()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        await Task.Delay(300, Token);
        Phone.Open(51, "com.example.app");

        Phone.HidesTaskbar = true;
        await UntilAsync(session, s => s.IsTaskbarMissing);
        Assert.Single(Phone.Clients); // Nobody is interrupted at work.

        Phone.HidesTaskbar = false;
        session.Reopen();
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Desktop.Id: 3, Windows.Count: 1, IsTaskbarMissing: false });
        Assert.Equal(["com.example.app"], Phone.AppsOn(3));
    }

    [Fact]
    public async Task Windows_from_before_a_restart_of_the_phone_are_forgotten()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.app");
        await UntilAsync(session, s => s.Windows.Count == 1);

        await Phone.UnplugAsync();
        Phone.BootCount++;
        await UntilAsync(session, s => s.Phase == SessionPhase.Reconnecting);
        await Phone.PlugInAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        Assert.DoesNotContain(Phone.Log, l => l.Contains("moveTaskToDesk", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Gives_up_when_the_phone_does_not_come_back()
    {
        DesktopSession session = await StartAsync(timings: Fast with { Reconnect = TimeSpan.FromMilliseconds(300) });
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        await Phone.UnplugAsync();
        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.PhoneGone, session.State.Error?.Kind);
    }

    [Fact]
    public async Task Gives_up_when_the_client_fails_again_and_again()
    {
        Phone.ClientScript = async client =>
        {
            await client.PrintErrorAsync("ERROR: Could not open video device");
            await client.ExitAsync(1);
        };
        DesktopSession session = await StartAsync();

        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.Client, session.State.Error?.Kind);
        Assert.Equal(["Could not open video device"], session.State.Error?.Details);
        Assert.Equal(3, Phone.Clients.Count);
        Assert.Equal("restored on request", Phone.LastWord);
    }

    [Fact]
    public async Task Without_a_sound_output_the_desktop_opens_all_the_same()
    {
        Phone.ComputerPlaysSound = false;

        DesktopSession session = await StartAsync();

        SessionState state = await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsSoundOnPhoneOnly: true });
        Assert.Equal(0, state.Reconnections);
        Assert.Equal(2, Phone.Clients.Count);
        Assert.Single(Phone.Log, l => l == "guardian started");
    }

    [Theory]
    [InlineData(AudioTarget.Computer, true)]
    [InlineData(AudioTarget.Both, true)]
    [InlineData(AudioTarget.Phone, false)] // as the person wants it
    public async Task A_computer_that_has_no_sound_output_opens_the_desktop_only_once(AudioTarget audio, bool isMentioned)
    {
        Phone.ComputerPlaysSound = Engine.HasSoundOutput = false;

        DesktopSession session = await StartAsync(Options with { Client = Options.Client with { Audio = audio } });

        SessionState state = await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Assert.Equal(isMentioned, state.IsSoundOnPhoneOnly);
        Assert.Contains("--no-audio", Assert.Single(Phone.Clients).Arguments);
    }

    [Theory]
    [InlineData(AudioTarget.Computer, null, 25)]
    [InlineData(AudioTarget.Computer, 3, 3)]
    [InlineData(AudioTarget.Both, null, null)]
    [InlineData(AudioTarget.Phone, null, null)]
    public async Task Sets_the_volume_for_the_computer_only_once(AudioTarget audio, int? before, int? after)
    {
        Phone.ComputerVolume = before;

        DesktopSession session = await StartAsync(Options with { Client = Options.Client with { Audio = audio } });

        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Assert.Equal(after, Phone.ComputerVolume);
    }

    [Fact]
    public async Task A_phone_that_does_not_know_the_volume_opens_its_desktop_all_the_same()
    {
        Phone.RefusesVolume = true;

        DesktopSession session = await StartAsync();

        SessionState state = await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Assert.Equal(0, state.Reconnections);
    }

    [Fact]
    public async Task Survives_a_crash_of_the_client()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.app");
        await UntilAsync(session, s => s.Windows.Count == 1);

        await Phone.Clients.Last().ExitAsync(139);

        SessionState again = await UntilAsync(session, s => s is { Reconnections: 1, Phase: SessionPhase.Running, Windows.Count: 1 });
        Assert.Equal(3, again.Desktop?.Id);
    }

    [Fact]
    public async Task A_client_that_does_not_close_is_ended()
    {
        DesktopSession session = await StartAsync(timings: Fast with { Close = TimeSpan.FromMilliseconds(300) });
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        await Phone.Clients.Last().BecomeStubbornAsync();
        await UntilAsync(() => Log.Lines.Any(l => l.Contains("stubborn", StringComparison.Ordinal)));

        await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), Token);

        Assert.Null(session.State.Error);
        Assert.Contains(Log.Lines, l => l.Contains("did not close in time", StringComparison.Ordinal) || OperatingSystem.IsWindows());
        Assert.Equal("restored on request", Phone.LastWord);
    }

    [Fact]
    public async Task A_program_that_cannot_be_started_is_reported()
    {
        DesktopSession session = await StartAsync(installation: FakeClient.Installation with { ClientPath = FakeClient.Installation.ServerPath });

        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.Client, session.State.Error?.Kind);
        Assert.Equal("restored on request", Phone.LastWord);
    }

    [Fact]
    public async Task Missing_files_are_reported_before_the_phone_is_touched()
    {
        ClientInstallation broken = FakeClient.Installation with { ServerPath = "/nowhere/pixeldesktopbridge-server" };
        DesktopSession session = await StartAsync(installation: broken);

        await session.Completion.WaitAsync(Token);

        Assert.Equal(SessionFailure.Installation, session.State.Error?.Kind);
        Assert.Equal(["/nowhere/pixeldesktopbridge-server"], session.State.Error?.Details);
        Assert.Empty(Phone.Log);
    }
}
