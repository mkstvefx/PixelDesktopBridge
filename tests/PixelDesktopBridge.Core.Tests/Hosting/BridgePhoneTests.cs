using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Hosting;

/// <summary>From plugging the phone in until it is ready.</summary>
public sealed class BridgePhoneTests : BridgeTest
{
    [Fact]
    public async Task A_phone_that_needs_nothing_is_ready_at_once()
    {
        Assert.Equal(BridgeStage.Starting, Bridge.State.Stage);
        Bridge.Start();
        await UntilAsync(BridgeStage.NoPhone);

        await Phone.PlugInAsync();

        BridgeState state = await UntilAsync(BridgeStage.Ready);
        Assert.Equal("Pixel 9 Pro XL", state.Phone!.Name);
        Assert.DoesNotContain(state.Phone.Checks, c => c.Outcome == CheckOutcome.Failed);

        await Phone.UnplugAsync();
        Assert.Null((await UntilAsync(BridgeStage.NoPhone)).Phone);
    }

    [Fact]
    public async Task A_phone_has_to_allow_this_computer_first()
    {
        Bridge.Start();

        await Phone.PlugInAsync("UNAUTHORIZED");
        BridgeState state = await UntilAsync(BridgeStage.Unauthorized);
        Assert.Equal("Android phone", state.Phone!.Name); // it has not told its name yet

        await Phone.PlugInAsync();
        await UntilAsync(BridgeStage.Ready);
    }

    [Fact]
    public async Task A_phone_that_is_still_starting_is_asked_again()
    {
        Phone.IsStarted = false;
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(() => Bridge.State.Phone?.Details is { IsStarted: false });
        Assert.Equal(BridgeStage.Connecting, Bridge.State.Stage);

        Phone.IsStarted = true;

        await UntilAsync(BridgeStage.Ready);
    }

    [Fact]
    public async Task A_phone_without_its_window_shell_is_still_starting()
    {
        Phone.HasWindowShell = false;
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(() => Bridge.State.Phone?.Details is { IsStarted: false });
        Assert.Equal(BridgeStage.Connecting, Bridge.State.Stage); // and not NeedsRestart

        Phone.HasWindowShell = true;

        await UntilAsync(BridgeStage.Ready);
    }

    [Fact]
    public async Task A_request_to_check_again_counts_even_while_the_phone_is_answering()
    {
        Phone.HasFreeformFeature = Phone.DrawsTitleBars = false;
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.NeedsPreparation);

        Phone.OnDetailsTaken = () =>
        {
            Phone.OnDetailsTaken = null;
            Phone.HasFreeformFeature = Phone.DrawsTitleBars = true;
            Bridge.Refresh();
        };
        Bridge.Refresh();

        await UntilAsync(BridgeStage.Ready);
    }

    [Fact]
    public async Task A_window_shell_that_never_answers_takes_a_restart()
    {
        Phone.HasWindowShell = false;
        await Phone.PlugInAsync();
        Bridge.Start();

        await UntilAsync(BridgeStage.NeedsRestart);
    }

    [Fact]
    public async Task A_phone_that_has_just_started_is_asked_again_about_its_floating_windows()
    {
        Phone.HasFreeformFeature = Phone.DrawsTitleBars = false;
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.NeedsPreparation);
        await Bridge.PrepareAsync(Token);
        await Phone.UnplugAsync();
        await UntilAsync(() => Bridge.State.Phone is { IsConnected: false });

        // The part of Android that draws title bars answers, but is not done with setting itself up.
        Phone.Restart();
        Phone.DrawsTitleBars = false;
        Phone.IsStarted = true;
        await Phone.PlugInAsync();
        await UntilAsync(() => Bridge.State.Phone?.Details is { IsStarted: false });
        Assert.Equal(BridgeStage.Restarting, Bridge.State.Stage); // and not NeedsRestart

        Phone.DrawsTitleBars = true;

        await UntilAsync(BridgeStage.Ready);
    }

    [Fact]
    public async Task Floating_windows_are_switched_on_with_one_restart()
    {
        Phone.HasFreeformFeature = Phone.DrawsTitleBars = false;
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.NeedsPreparation);
        Assert.Empty(Phone.Log); // nothing is changed before the person has agreed

        await Bridge.PrepareAsync(Token);

        Assert.Equal(["settings put global enable_freeform_support 1", "svc power reboot"], Phone.Log);
        Assert.Equal(BridgeStage.Restarting, Bridge.State.Stage);
        await Phone.UnplugAsync();
        await UntilAsync(() => Bridge.State.Phone is { IsConnected: false });
        Assert.Equal((BridgeStage.Restarting, "Pixel 9 Pro XL"), (Bridge.State.Stage, Bridge.State.Phone!.Name));

        Phone.Restart();
        await Phone.PlugInAsync();
        await UntilAsync(() => Bridge.State.Phone?.Details is { IsStarted: false });
        Assert.Equal(BridgeStage.Restarting, Bridge.State.Stage);
        Phone.IsStarted = true;
        await UntilAsync(BridgeStage.Ready);
    }

    [Fact]
    public async Task What_is_already_switched_on_only_takes_the_restart()
    {
        Phone.HasFreeformFeature = Phone.DrawsTitleBars = false;
        Phone.HasFreeformSetting = true;
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.NeedsRestart);

        await Bridge.PrepareAsync(Token);

        Assert.Equal(["svc power reboot"], Phone.Log);
    }

    [Fact]
    public async Task The_preparation_can_be_taken_back()
    {
        Phone.HasFreeformFeature = false;
        Phone.HasFreeformSetting = true;
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.Ready);

        await Bridge.UndoPreparationAsync(Token);

        await UntilAsync(() => Bridge.State.Phone?.Details is { FreeformSettingEnabled: false });
        Assert.False(Phone.HasFreeformSetting);
    }

    [Fact]
    public async Task A_phone_that_does_not_come_back_is_given_up()
    {
        await using Bridge bridge = Bridge;
        Bridge = Create(restart: TimeSpan.FromMilliseconds(200));
        Phone.HasFreeformFeature = Phone.DrawsTitleBars = false;
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.NeedsPreparation);

        await Bridge.PrepareAsync(Token);
        await Phone.UnplugAsync();

        await UntilAsync(BridgeStage.NoPhone);
    }

    [Theory]
    [InlineData(37, "false", true)] // like a Pixel 7 with Android 17
    [InlineData(36, "false", false)]
    [InlineData(35, "false", false)]
    [InlineData(34, "", false)] // does not even have the entry
    public async Task An_Android_without_Desktop_Mode_is_refused_with_the_reason(int apiLevel, string desktopMode, bool knowsDesks)
    {
        (Phone.ApiLevel, Phone.DesktopMode, Phone.KnowsDesks) = (apiLevel, desktopMode, knowsDesks);
        await Phone.PlugInAsync();
        Bridge.Start();

        BridgeState state = await UntilAsync(BridgeStage.Unsupported);

        Assert.Equal("Desktop Mode", state.Phone!.Checks.First(c => c.Outcome == CheckOutcome.Failed).Title);
        Bridge.StartDesktop();
        Assert.Null(Bridge.Session);
    }

    [Theory]
    [InlineData(36)]
    [InlineData(38)]
    public async Task What_the_phone_can_do_decides_and_not_its_version(int apiLevel)
    {
        (Phone.ApiLevel, Phone.DeviceCode) = (apiLevel, "a phone that nobody knows yet");
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.Ready);

        Bridge.StartDesktop();

        await UntilAsync(() => Bridge.State.Session is { Phase: SessionPhase.Running });
        Assert.Equal(CompatibilityLevel.NotTested, Compatibility.Judge(Bridge.State.Phone!.Details!));
    }

    [Fact]
    public async Task A_desktop_that_is_only_a_preview_is_switched_on_after_Android_has_refused_it()
    {
        (Phone.ApiLevel, Phone.MakesDesktops) = (36, false);
        await RefuseAsync();
        await UntilAsync(BridgeStage.NeedsDesktopOption);
        Assert.DoesNotContain(Phone.Log, c => c.StartsWith("settings", StringComparison.Ordinal)); // nothing before the person has agreed

        await Bridge.PrepareAsync(Token);

        Assert.True(Phone.HasDesktopOption);
        Assert.Equal("svc power reboot", Phone.Log.Last());
        Assert.Equal(BridgeStage.Restarting, Bridge.State.Stage);
        await Phone.UnplugAsync();
        await UntilAsync(() => Bridge.State.Phone is { IsConnected: false });
        Phone.Restart();
        Phone.MakesDesktops = Phone.IsStarted = true;
        await Phone.PlugInAsync();
        await UntilAsync(BridgeStage.Ready);
        Bridge.StartDesktop();
        await UntilAsync(() => Bridge.State.Session is { Phase: SessionPhase.Running });
        await Bridge.StopDesktopAsync();

        await UntilAsync(BridgeStage.Ready);
        await Bridge.UndoPreparationAsync(Token);
        Assert.False(Phone.HasDesktopOption);
    }

    [Fact]
    public async Task An_Android_that_opens_desktops_only_on_monitors_is_told_apart()
    {
        (Phone.ApiLevel, Phone.MakesDesktops) = (36, false);
        Phone.KnowsDesktopDisplays = false;

        await RefuseAsync();

        BridgeState state = await UntilAsync(BridgeStage.Unsupported); // and not a restart that would not help
        Assert.Contains("Android 17", state.Phone!.Checks.Single(c => c.Id == "desktop").Explanation, StringComparison.Ordinal);
        Phone.BootCount++; // as after a system update
        (Phone.ApiLevel, Phone.MakesDesktops, Phone.KnowsDesktopDisplays) = (37, true, true);
        Bridge.Refresh();
        await UntilAsync(BridgeStage.Ready);
    }

    [Theory]
    [InlineData(37, false)]
    [InlineData(36, true)]
    public async Task A_refusal_that_no_option_can_help_with_is_only_explained(int apiLevel, bool hasOption)
    {
        (Phone.ApiLevel, Phone.HasDesktopOption, Phone.MakesDesktops) = (apiLevel, hasOption, false);

        await RefuseAsync();

        await UntilAsync(BridgeStage.Ready);
        Assert.Equal(SessionFailure.NoDesktop, Bridge.State.Session!.Error!.Kind);
    }

    private async Task RefuseAsync()
    {
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.Ready);
        Bridge.StartDesktop();
        await UntilAsync(() => Bridge.Session is null && Bridge.State.Session is { Phase: SessionPhase.Ended });
    }

    [Fact]
    public async Task A_phone_on_the_network_is_refused()
    {
        await Phone.PlugInAsync(others: "device { serial: \"192.168.1.20:5555\" state: DEVICE model: \"Pixel_8\" connection_type: SOCKET }");
        Bridge.Start();
        await UntilAsync(() => Bridge.State.Phones.Count == 2 && Bridge.State.Phones.All(p => p.Details is not null));

        Assert.Equal(BridgeStage.Ready, Bridge.State.Stage); // the one with the cable is preferred
        Bridge.Select("192.168.1.20:5555");

        Assert.Equal(BridgeStage.Unsupported, Bridge.State.Stage);
        Assert.Equal("connection", Bridge.State.Phone!.Checks.First(c => c.Outcome == CheckOutcome.Failed).Id);
    }

    [Fact]
    public async Task Emulators_do_not_show_up_unless_wanted()
    {
        const string Emulator = "device { serial: \"emulator-5554\" state: DEVICE model: \"sdk\" connection_type: SOCKET }";
        await Phone.PlugInAsync("OFFLINE", Emulator);
        Bridge.Start();
        await UntilAsync(BridgeStage.Connecting);
        Assert.Single(Bridge.State.Phones);

        await using Bridge other = Create(acceptsEmulators: true);
        other.Start();
        await Phone.PlugInAsync("UNAUTHORIZED", Emulator);

        await UntilAsync(() => other.State.Stage == BridgeStage.Ready);
        Assert.Equal("emulator-5554", other.State.Phone!.Device.Serial);
    }

    [Fact]
    public async Task What_an_interrupted_session_has_left_behind_is_repaired_when_the_phone_is_back()
    {
        Phone.HasUnfinishedSession = true;
        await Phone.PlugInAsync();

        Bridge.Start();

        await UntilAsync(BridgeStage.Ready);
        Assert.False(Phone.HasUnfinishedSession);
        Assert.Equal(["guardian started", "end", "restored on request"], Phone.Log);
    }

    [Fact]
    public async Task What_changes_on_the_phone_is_seen_after_asking_again()
    {
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.Ready);
        Phone.HasFreeformFeature = Phone.DrawsTitleBars = false;

        Bridge.Refresh();

        await UntilAsync(BridgeStage.NeedsPreparation);
    }

    [Fact]
    public async Task The_serial_number_is_known_as_a_secret()
    {
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.Ready);

        Assert.Equal("adb: device '<phone>' not found", Redactor.Clean($"adb: device '{Fakes.FakePhone.Serial}' not found"));
        Assert.DoesNotContain(Log.Lines, l => l.Contains(Fakes.FakePhone.Serial, StringComparison.Ordinal));
    }
}
