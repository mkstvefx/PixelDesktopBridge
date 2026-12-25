using PixelDesktopBridge.Core.Session;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Session;

/// <summary>What can be done while a session runs.</summary>
public sealed class DesktopSessionControlTests : SessionTest
{
    [Fact]
    public async Task The_phone_can_be_unlocked_in_a_window_of_its_own()
    {
        Phone.IsLocked = Phone.HasPin = true;
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });
        await UntilAsync(session, s => s.Phase == SessionPhase.WaitingForUnlock);

        await session.ShowPhoneScreenAsync(Token);
        await UntilAsync(() => Phone.Log.Contains("phone screen shown"));
        Phone.IsLocked = false;

        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: true });
        List<string> log = [.. Phone.Log];
        Assert.True(log.IndexOf("phone screen closed") < log.IndexOf("panel off"));
        Assert.Equal(2, Phone.Clients.Count);
    }

    [Fact]
    public async Task Locking_the_phone_during_a_session_does_not_end_it()
    {
        DesktopSession session = await StartAsync(Options with { StartsWithPanelOff = true });
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: true });

        Phone.IsLocked = Phone.HasPin = true;
        Assert.Equal(SessionPhase.Running, (await UntilAsync(session, s => s.IsPhoneLocked)).Phase);

        // The phone's own screen has to be on to show the lock screen, and goes off again afterwards.
        await session.ShowPhoneScreenAsync(Token);
        await UntilAsync(session, s => !s.IsPanelOff);
        await UntilAsync(() => Phone.Log.Contains("phone screen shown"));
        Phone.IsLocked = false;

        await UntilAsync(session, s => s is { IsPhoneLocked: false, IsPanelOff: true });
        await UntilAsync(() => Phone.Log.Contains("phone screen closed"));
        Assert.False(Phone.Clients.First().Gone.IsCompleted);
    }

    [Fact]
    public async Task The_panel_follows_the_buttons()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Assert.False(Phone.IsPanelOff);

        Assert.True(await session.SetPanelAsync(on: false, Token));
        Assert.True(session.State.IsPanelOff);
        Assert.True(Phone.IsPanelOff);

        Assert.True(await session.SetPanelAsync(on: true, Token));
        Assert.False(session.State.IsPanelOff);
        Assert.False(Phone.IsPanelOff);
        Assert.Equal(SessionPhase.Running, session.State.Phase);
    }

    [Fact]
    public async Task An_answer_from_before_does_not_undo_a_switch()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        using var taken = new SemaphoreSlim(0);
        using var arrives = new ManualResetEventSlim();
        Phone.OnStatusTaken = () =>
        {
            Phone.OnStatusTaken = null;
            taken.Release();
            arrives.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
        };
        Assert.True(await taken.WaitAsync(TimeSpan.FromSeconds(10), Token));

        // The phone has said that its panel is on. Before that arrives, it is switched off.
        Assert.True(await session.SetPanelAsync(on: false, Token));
        var states = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        session.Changed += (_, _) => states.Enqueue(session.State.IsPanelOff);
        using var next = new SemaphoreSlim(0);
        Phone.OnStatusTaken = () => next.Release();
        arrives.Set();
        Assert.True(await next.WaitAsync(TimeSpan.FromSeconds(10), Token));

        Assert.True(session.State.IsPanelOff);
        Assert.DoesNotContain(false, states);
    }

    [Fact]
    public async Task A_panel_that_stays_on_is_not_reported_as_off()
    {
        Phone.RefusesPanelOff = true;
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

        await Phone.ReportAsync("event panel on");
        await UntilAsync(session, s => !s.IsPanelOff);
        await Phone.Clients.Last().ExitAsync(1);
        await UntilAsync(session, s => s is { Reconnections: 1, Phase: SessionPhase.Running });

        Assert.Single(Phone.Log, l => l == "panel off");
        Assert.False(Phone.IsPanelOff);
    }

    [Fact]
    public async Task The_power_button_switches_only_the_panel()
    {
        DesktopSession session = await StartAsync(Options with { PowerButtonKeepsDesktop = true });
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsPanelOff: false });
        Assert.Contains("power-button reported", Phone.Log);

        await Phone.ReportAsync("event power button");
        await UntilAsync(session, s => s.IsPanelOff);
        await Phone.ReportAsync("event power button");
        await UntilAsync(session, s => !s.IsPanelOff);

        Assert.Equal(SessionPhase.Running, session.State.Phase);
        Assert.Single(Phone.Clients);
    }

    [Fact]
    public async Task The_power_button_can_be_given_back_during_the_session()
    {
        SessionOptions options = Options;
        DesktopSession session = await StartAsync(options);
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Assert.DoesNotContain(Phone.Log, l => l.StartsWith("power-button", StringComparison.Ordinal)); // Android's as long as nobody asks

        await session.ApplyAsync(options with { PowerButtonKeepsDesktop = true }, Token);
        await session.ApplyAsync(options, Token);

        Assert.Equal(["power-button reported", "power-button android"], Phone.Log.Where(l => l.StartsWith("power-button", StringComparison.Ordinal)));
        Assert.Single(Phone.Clients);
    }

    [Fact]
    public async Task A_new_resolution_reopens_the_window_with_the_same_apps()
    {
        SessionOptions options = Options;
        DesktopSession session = await StartAsync(options);
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.app");
        await UntilAsync(session, s => s.Windows.Count == 1);

        await session.ApplyAsync(options with { Client = options.Client with { Width = 2560, Height = 1440 } }, Token);

        SessionState changed = await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Desktop.Width: 2560, Windows.Count: 1 });
        Assert.Equal((0, SessionPhase.Running), (changed.Reconnections, changed.Phase));
        Assert.Equal(["com.example.app"], Phone.AppsOn(3));
        Assert.Single(Phone.Log, l => l == "guardian started");
    }

    [Fact]
    public async Task A_new_scale_keeps_the_window()
    {
        SessionOptions options = Options;
        DesktopSession session = await StartAsync(options);
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);

        await session.ApplyAsync(options with { Client = options.Client with { Density = 240 }, LocksPhoneAtEnd = true, ShowsOnScreenKeyboard = true }, Token);

        Assert.Contains("wm density 240 -d 2", Phone.Log);
        Assert.Contains("lock-at-end yes", Phone.Log);
        Assert.Contains("set secure show_ime_with_hard_keyboard 1", Phone.Log);
        Assert.Single(Phone.Clients);
    }

    [Fact]
    public async Task The_scale_follows_the_size_of_the_window()
    {
        SessionOptions options = Options with { Client = Options.Client with { FollowsWindow = true, Density = 200 } };
        DesktopSession session = await StartAsync(options);
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Desktop.Density: 200 });

        // A small window: scrcpy has lowered the density, and that is left alone.
        Phone.Resize(900, 500, 133);
        await UntilAsync(session, s => s.Desktop is { Width: 900, Density: 133 });
        Assert.DoesNotContain(Phone.Log, l => l.StartsWith("wm density", StringComparison.Ordinal));

        // Another scale is chosen, for which this window has no room. It comes as soon as there is.
        await session.ApplyAsync(options with { Client = options.Client with { Density = 240 } }, Token);
        Assert.Contains("wm density 133 -d 2", Phone.Log);
        Phone.Resize(1920, 1080, 133);
        await UntilAsync(session, s => s.Desktop is { Width: 1920, Density: 240 });
        Assert.Contains("wm density 240 -d 2", Phone.Log);
    }

    [Fact]
    public async Task A_phone_that_insists_on_a_density_is_asked_once()
    {
        Phone.InsistsOnDensity = true;
        DesktopSession session = await StartAsync(Options with { Client = Options.Client with { FollowsWindow = true, Density = 200 } });
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Desktop.Density: 200 });

        Phone.Resize(1920, 1080, 150);
        await UntilAsync(() => Phone.Log.Contains("wm density 200 -d 2"));
        await Task.Delay(300, Token);

        Assert.Single(Phone.Log, l => l.StartsWith("wm density", StringComparison.Ordinal));
        Assert.Equal(SessionPhase.Running, session.State.Phase);
    }
}
