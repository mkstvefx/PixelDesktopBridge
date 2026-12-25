using PixelDesktopBridge.Core.Settings;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Presentation.Tests;

/// <summary>The pages Desktop, Settings and Diagnostics.</summary>
public sealed class PagesTests : AppTest
{
    [Fact]
    public async Task The_phone_screen_goes_off_and_on()
    {
        await Ui;
        Assert.False(App.Desktop.TogglePhoneScreenCommand.CanExecute(null));
        await OpenDesktopAsync();
        Assert.Equal("Turn phone screen off", App.Desktop.PhoneScreenAction);

        await App.Desktop.TogglePhoneScreenCommand.ExecuteAsync(null);
        await UntilAsync(() => App.Desktop.IsPhoneScreenOff);
        Assert.True(Phone.IsPanelOff);
        Assert.Equal("Turn phone screen on", App.Desktop.PhoneScreenAction);
        Assert.Equal("Off", ValueOf(App.Dashboard.Facts, "Phone screen"));

        await App.Desktop.TogglePhoneScreenCommand.ExecuteAsync(null);
        await UntilAsync(() => !App.Desktop.IsPhoneScreenOff);
        Assert.False(Phone.IsPanelOff);
    }

    [Fact]
    public async Task A_phone_that_keeps_its_screen_on_is_reported()
    {
        await Ui;
        Phone.RefusesPanelOff = true;
        await OpenDesktopAsync();

        await App.Desktop.TogglePhoneScreenCommand.ExecuteAsync(null);

        Assert.Equal("The phone did not turn its screen off.", App.Notice);
        Assert.False(App.Desktop.IsPhoneScreenOff);
    }

    [Fact]
    public async Task The_power_button_can_be_told_to_leave_the_desktop_alone()
    {
        await Ui;
        App.Settings.PowerButtonKeepsDesktop.IsOn = false;
        await OpenDesktopAsync();
        Assert.DoesNotContain("power-button reported", Phone.Log);
        Phone.IsAsleep = true;
        await UntilAsync(() => App.Desktop.IsPhoneAsleep);

        App.Desktop.KeepDesktopCommand.Execute(null);

        await UntilAsync(() => !App.Desktop.IsPhoneAsleep && Phone.Log.Contains("power-button reported"));
        Assert.True(App.Settings.PowerButtonKeepsDesktop.IsOn);
        await Phone.ReportAsync("event power button");
        await UntilAsync(() => App.Desktop.IsPhoneScreenOff);
    }

    [Fact]
    public async Task A_missing_taskbar_is_mentioned()
    {
        await Ui;
        Phone.DesktopsWithoutTaskbar = 9;

        await OpenDesktopAsync();

        await UntilAsync(() => App.Desktop is { IsTaskbarMissing: true, IsRunning: true } && App.Desktop.ReopenCommand.CanExecute(null));
        Phone.DesktopsWithoutTaskbar = 0;
        App.Desktop.ReopenCommand.Execute(null);

        await UntilAsync(() => App.Desktop is { IsTaskbarMissing: false, IsRunning: true });
    }

    [Fact]
    public async Task A_computer_without_sound_output_is_mentioned()
    {
        await Ui;
        Phone.ComputerPlaysSound = false;

        await OpenDesktopAsync();

        await UntilAsync(() => App.Desktop is { IsSoundOnPhoneOnly: true, IsRunning: true });
    }

    [Fact]
    public async Task A_resolution_that_is_chosen_for_the_open_desktop_is_used_at_once()
    {
        await Ui;
        await OpenDesktopAsync();
        Assert.Equal("Match the window (sharpest)", App.Desktop.Resolution.Names[App.Desktop.Resolution.Selected]);

        App.Desktop.Resolution.Selected = 3;

        await UntilAsync(() => Phone.Clients.Count == 2);
        Assert.Contains(Phone.Clients.Last().Arguments, a => a.StartsWith("--new-display=2560x1440/", StringComparison.Ordinal));
        await UntilTitleAsync("The desktop is open");
        Assert.False(App.HasSettingsToApply);
        Assert.StartsWith("2560 × 1440", ValueOf(App.Dashboard.Facts, "Resolution"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_choice_counts_even_while_the_desktop_is_opening_again()
    {
        await Ui;
        await OpenDesktopAsync();

        App.Desktop.Resolution.Selected = 1;
        await UntilAsync(() => !App.Desktop.IsRunning);
        App.Desktop.Scale.Selected = App.Desktop.Scale.Names.ToList().IndexOf("200 %");

        // With another display, or on the one that has opened just before: the scale of an open desktop can be changed. A desktop of
        // this size has room for 120 %.
        await UntilAsync(() => App.Desktop.IsRunning && !App.HasSettingsToApply
            && (Phone.Clients.Last().Arguments.Contains("--new-display=1280x720/192") || Phone.Log.Contains("wm density 192 -d 3")));
    }

    [Fact]
    public async Task Other_settings_wait_until_they_are_applied()
    {
        await Ui;
        await OpenDesktopAsync();

        App.Settings.Clipboard.IsOn = false;
        await UntilAsync(() => App.HasSettingsToApply);
        Assert.Single(Phone.Clients);
        await App.ApplySettingsCommand.ExecuteAsync(null);

        await UntilAsync(() => Phone.Clients.Count == 2 && !App.HasSettingsToApply);
        Assert.Contains("--no-clipboard-autosync", Phone.Clients.Last().Arguments);
    }

    [Fact]
    public async Task Every_choice_is_saved()
    {
        await Ui;
        SettingsViewModel settings = App.Settings;
        ChoiceSetting[] choices =
        [
            settings.Resolution, settings.Scale, settings.FrameRate, settings.Quality, settings.Codec, settings.Keyboard,
            settings.ClientKey, settings.PointerMovement, settings.Audio,
        ];
        Assert.All(choices, choice =>
        {
            Assert.InRange(choice.Selected, 0, choice.Names.Count - 1);
            for (int i = 0; i < choice.Names.Count; i++)
            {
                choice.Selected = i;
                Assert.Equal(i, choice.Selected);
            }

            choice.Selected = -1; // what a list says while it is being filled
            Assert.Equal(choice.Names.Count - 1, choice.Selected);
        });
        SwitchSetting[] switches =
        [
            settings.HardwareDecoding, settings.OnScreenKeyboard, settings.Clipboard, settings.StartsAutomatically,
            settings.StartsWithPanelOff, settings.StartsFullscreen, settings.LocksPhoneAtEnd,
        ];
        Assert.All(switches, s =>
        {
            bool before = s.IsOn;
            s.IsOn = !before;
            Assert.Equal(!before, s.IsOn);
        });

        var reopened = new SettingsStore(Path.Combine(Folder, "settings.json"), Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsStore>.Instance);
        Assert.Equal(Engine.Settings.Current, reopened.Current);
        Assert.Equal(DesktopResolution.UltraHd2160, reopened.Current.Resolution);
        Assert.True(reopened.Current.LocksPhoneAtEnd);
    }

    [Fact]
    public async Task Shortcuts_are_recorded_by_pressing_them()
    {
        await Ui;
        HotkeySetting stop = App.Settings.Hotkeys.Single(h => h.Action == HotkeyAction.StopDesktop);
        Assert.Equal("Ctrl+Shift+F12", stop.Text);

        Assert.False(stop.Press(HotkeyModifiers.Shift, 'A')); // would make a capital A impossible
        Assert.NotNull(stop.Problem);
        Assert.False(stop.Press(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x78));
        Assert.Equal("Ctrl+Shift+F9 is already used for another action.", stop.Problem);
        Assert.True(stop.Press(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x23));
        Assert.Equal(("Ctrl+Alt+End", null), (stop.Text, stop.Problem));

        stop.Clear();
        Assert.Equal("", stop.Text);
        Assert.Null(Engine.Settings.Current.Hotkeys.StopDesktop);
    }

    [Fact]
    public async Task Shortcuts_of_other_programs_are_pointed_out()
    {
        await Ui;
        Platform.Taken = [HotkeyAction.ShowApplication];

        App.CheckHotkeys();

        Assert.Equal("Ctrl+Shift+F10 is used by another program.", App.Settings.Hotkeys.Single(h => h.Problem is not null).Problem);
    }

    [Fact]
    public async Task Diagnostics_show_checks_displays_and_the_log()
    {
        await Ui;
        await OpenDesktopAsync();

        Assert.Equal(6, App.Diagnostics.Checks.Count);
        Assert.Contains($"127.0.0.1:{Engine.Adb.Port}", ValueOf(App.Diagnostics.Facts, "ADB server"), StringComparison.Ordinal);
        await App.Diagnostics.ReadDisplaysCommand.ExecuteAsync(null);
        Assert.Contains(App.Diagnostics.Displays, d => d.Value.StartsWith("Phone screen, ", StringComparison.Ordinal));
        Assert.Contains(App.Diagnostics.Displays, d => d.Value.StartsWith("Desktop, ", StringComparison.Ordinal));
        await UntilAsync(() => App.Diagnostics.Log.Any(l => l.Text.Contains("a desktop", StringComparison.Ordinal)));

        App.Diagnostics.OpenLogFolderCommand.Execute(null);
        Assert.Equal([Path.Combine(Folder, "logs")], Platform.Opened);
        Assert.True(Directory.Exists(Platform.Opened[0]));
    }

    [Fact]
    public async Task The_report_says_a_lot_but_not_which_phone_it_was()
    {
        await Ui;
        await OpenDesktopAsync();
        Platform.File = Path.Combine(Folder, "report.txt");

        await App.Diagnostics.SaveReportCommand.ExecuteAsync(null);

        string report = await File.ReadAllTextAsync(Platform.File, Token);
        Assert.Contains("Version: 1.2.3", report, StringComparison.Ordinal);
        Assert.Contains("Model: Google Pixel 9 Pro XL (komodo)", report, StringComparison.Ordinal);
        Assert.Contains("Phase: Running", report, StringComparison.Ordinal);
        Assert.DoesNotContain(FakePhone.Serial, report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_that_cannot_be_written_is_reported()
    {
        await Ui;
        Platform.File = Path.Combine(Folder, "no such folder", "report.txt");

        await App.Diagnostics.SaveReportCommand.ExecuteAsync(null);

        Assert.NotNull(App.Notice);
    }

    [Fact]
    public async Task The_preparation_is_taken_back_after_a_yes()
    {
        await Ui;
        Phone.HasFreeformFeature = false;
        Phone.HasFreeformSetting = true;
        await ConnectAsync();

        Platform.Agrees = false;
        await App.Diagnostics.UndoPreparationCommand.ExecuteAsync(null);
        Assert.True(Phone.HasFreeformSetting);
        Platform.Agrees = true;
        await App.Diagnostics.UndoPreparationCommand.ExecuteAsync(null);

        Assert.False(Phone.HasFreeformSetting);
        await UntilAsync(() => !App.Diagnostics.CanUndoPreparation);
    }
}
