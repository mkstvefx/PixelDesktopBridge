using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Settings;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Hosting;

/// <summary>Desktops as the application opens, changes and closes them.</summary>
public sealed class BridgeSessionTests : BridgeTest
{
    [Fact]
    public async Task The_desktop_opens_and_closes()
    {
        Settings.Update(s => s with { StartsWithPanelOff = true });
        await OpenDesktopAsync();
        Bridge.StartDesktop(); // a second click changes nothing
        await UntilAsync(() => Bridge.State.Session!.IsPanelOff);
        Assert.Equal(BridgeStage.InSession, Bridge.State.Stage);
        FakeClient client = Assert.Single(Phone.Clients);
        Assert.Contains("--flex-display", client.Arguments);

        await Bridge.StopDesktopAsync();

        Assert.Equal((BridgeStage.Ready, SessionPhase.Ended), (Bridge.State.Stage, Bridge.State.Session!.Phase));
        Assert.Null(Bridge.State.Session.Error);
        Assert.Null(Bridge.Session);
        Assert.False(Phone.IsPanelOff);
        Assert.NotNull(Settings.Current.Placement); // the next one opens in the same place
    }

    [Fact]
    public async Task A_desktop_that_fails_says_why()
    {
        Phone.MakesDesktops = false;
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.Ready);

        Bridge.StartDesktop();

        await UntilAsync(SessionPhase.Ended);
        await UntilAsync(BridgeStage.Ready);
        Assert.Equal(SessionFailure.NoDesktop, Bridge.State.Session!.Error!.Kind);
        await Phone.UnplugAsync();
        await Phone.PlugInAsync();
        await UntilAsync(() => Bridge.State is { Stage: BridgeStage.Ready, Session: null }); // a new connection, a new chance
    }

    [Fact]
    public async Task The_desktop_starts_by_itself_once_per_connection()
    {
        Settings.Update(s => s with { StartsAutomatically = true });
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(SessionPhase.Running);

        await Phone.Clients.Last().ExitAsync(0); // the person closes the window
        await UntilAsync(BridgeStage.Ready);
        Bridge.Refresh();
        await Task.Delay(200, Token);
        Assert.Single(Phone.Clients);

        await Phone.UnplugAsync();
        await UntilAsync(BridgeStage.NoPhone);
        await Phone.PlugInAsync();
        await UntilAsync(SessionPhase.Running);
        Assert.Equal(2, Phone.Clients.Count);
    }

    [Fact]
    public async Task Choosing_the_automatic_start_does_not_open_a_desktop_at_once()
    {
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.Ready);

        Settings.Update(s => s with { StartsAutomatically = true });
        await Task.Delay(200, Token);

        Assert.Equal(BridgeStage.Ready, Bridge.State.Stage);
    }

    [Fact]
    public async Task The_phone_stays_known_while_its_cable_is_out()
    {
        await OpenDesktopAsync();

        await Phone.UnplugAsync();
        await UntilAsync(SessionPhase.Reconnecting);
        await UntilAsync(() => Bridge.State.Phone is { IsConnected: false });
        Assert.Equal((BridgeStage.InSession, "Pixel 9 Pro XL"), (Bridge.State.Stage, Bridge.State.Phone!.Name));

        await Phone.PlugInAsync();
        await UntilAsync(SessionPhase.Running);
        Assert.True(Bridge.State.Phone!.IsConnected);
        Assert.Equal(1, Bridge.State.Session!.Reconnections);

        // What is changed on the phone now belongs to the session. Nobody else may undo it.
        await Task.Delay(200, Token);
        Assert.Equal(2, Phone.Log.Count(l => l == "guardian started"));
    }

    [Fact]
    public async Task Settings_of_the_window_are_applied_on_request()
    {
        await OpenDesktopAsync();
        Assert.False(Bridge.State.HasSettingsToApply);

        Settings.Update(s => s with { Quality = VideoQuality.Best, SyncClipboard = false });
        Assert.True(Bridge.State.HasSettingsToApply);
        await Bridge.ApplySettingsAsync(Token);

        Assert.False(Bridge.State.HasSettingsToApply);
        await UntilAsync(() => Phone.Clients.Count == 2 && Bridge.State.Session!.Phase == SessionPhase.Running);
        Assert.Contains("--no-clipboard-autosync", Phone.Clients.Last().Arguments);
        Assert.DoesNotContain("--no-clipboard-autosync", Phone.Clients.First().Arguments);
    }

    [Fact]
    public async Task What_can_be_changed_in_the_open_window_does_not_reopen_it()
    {
        await OpenDesktopAsync();

        Settings.Update(s => s with { ScalePercent = 175, LocksPhoneAtEnd = true, ShowsOnScreenKeyboard = true });
        await Bridge.ApplySettingsAsync(Token);

        Assert.Contains(Phone.Log, c => c.StartsWith("wm density 280 -d ", StringComparison.Ordinal));
        Assert.Contains("set secure show_ime_with_hard_keyboard 1", Phone.Log);
        await Task.Delay(200, Token);
        Assert.Single(Phone.Clients);
        Assert.False(Bridge.State.HasSettingsToApply);
    }

    [Fact]
    public async Task Settings_that_have_nothing_to_do_with_the_open_window_need_no_applying()
    {
        await OpenDesktopAsync();

        Settings.Update(s => s with
        {
            StartsAutomatically = true,
            StartsFullscreen = true,
            StartsWithPanelOff = true,
            Hotkeys = s.Hotkeys.With(HotkeyAction.StopDesktop, null),
            Placement = new(1, 2, 3, 4),
        });

        Assert.False(Bridge.State.HasSettingsToApply);
    }

    [Fact]
    public async Task Closing_the_application_restores_the_phone()
    {
        Settings.Update(s => s with { StartsWithPanelOff = true });
        await OpenDesktopAsync();
        await UntilAsync(() => Phone.IsPanelOff);

        await Bridge.DisposeAsync();

        Assert.False(Phone.IsPanelOff);
        Assert.Contains("restored on request", Phone.Log);
        Bridge = Create();
    }
}
