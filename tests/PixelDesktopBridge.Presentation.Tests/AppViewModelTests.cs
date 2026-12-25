using PixelDesktopBridge.Core.Settings;
using Xunit;

namespace PixelDesktopBridge.Presentation.Tests;

/// <summary>What the person sees and does, from the first start to the open desktop.</summary>
public sealed class AppViewModelTests : AppTest
{
    [Fact]
    public async Task From_an_empty_desk_to_the_desktop_and_back()
    {
        await Ui;
        App.Start();
        await UntilTitleAsync("Connect your Pixel");
        Assert.True(App.Dashboard.ShowsFirstSteps);
        Assert.False(App.DoMainActionCommand.CanExecute(null));
        Assert.Equal("Not connected", ValueOf(App.Dashboard.Facts, "Phone"));

        await Phone.PlugInAsync();
        await UntilTitleAsync("Pixel 9 Pro XL is ready");
        Assert.False(App.Dashboard.ShowsFirstSteps);
        Assert.Equal((MainAction.Start, "Start desktop"), (App.Situation.Action, App.Situation.ActionText));
        Assert.StartsWith("Android 17 (API 37", ValueOf(App.Dashboard.Facts, "Android"), StringComparison.Ordinal);
        Assert.StartsWith("USB, 10 Gbit/s", ValueOf(App.Dashboard.Facts, "Connection"), StringComparison.Ordinal);
        Assert.Equal("Closed", ValueOf(App.Dashboard.Facts, "Desktop"));

        await App.DoMainActionCommand.ExecuteAsync(null);
        await UntilTitleAsync("The desktop is open");
        Assert.True(App.CanStop);
        Assert.StartsWith("Open since", ValueOf(App.Dashboard.Facts, "Desktop"), StringComparison.Ordinal);
        Assert.Equal("On", ValueOf(App.Dashboard.Facts, "Phone screen"));

        await App.StopDesktopCommand.ExecuteAsync(null);
        await UntilTitleAsync("Pixel 9 Pro XL is ready");
        Assert.False(App.CanStop);
        Assert.Contains("restored on request", Phone.Log);
    }

    [Fact]
    public async Task A_phone_without_USB_debugging_is_recognised()
    {
        await Ui;
        Platform.HasUnknownPhone = true;

        App.Start();

        await UntilTitleAsync("Switch on USB debugging");
        Assert.True(App.Dashboard.ShowsFirstSteps);
    }

    [Fact]
    public async Task Preparing_the_phone_takes_a_yes()
    {
        await Ui;
        Phone.HasFreeformFeature = Phone.DrawsTitleBars = false;
        await Phone.PlugInAsync();
        App.Start();
        await UntilTitleAsync("Prepare Pixel 9 Pro XL once");

        Platform.Agrees = false;
        await App.DoMainActionCommand.ExecuteAsync(null);
        Assert.Contains("restarts the phone", Assert.Single(Platform.Questions).Text, StringComparison.Ordinal);
        Assert.Empty(Phone.Log);

        Platform.Agrees = true;
        await App.DoMainActionCommand.ExecuteAsync(null);
        await UntilTitleAsync("Pixel 9 Pro XL is restarting");
        Assert.True(Phone.HasFreeformSetting);

        await Phone.UnplugAsync();
        Phone.Restart();
        Phone.IsStarted = true;
        await Phone.PlugInAsync();
        await UntilTitleAsync("Pixel 9 Pro XL is ready");
        Assert.True(App.Diagnostics.CanUndoPreparation);
    }

    [Fact]
    public async Task A_locked_phone_can_be_unlocked_from_here()
    {
        await Ui;
        Phone.IsLocked = Phone.HasPin = true;
        await ConnectAsync();

        await App.DoMainActionCommand.ExecuteAsync(null);
        await UntilTitleAsync("Unlock Pixel 9 Pro XL");
        Assert.True(App.CanStop); // the large button does something else
        await App.DoMainActionCommand.ExecuteAsync(null);

        await UntilAsync(() => Phone.Clients.Any(c => c.Arguments.Contains("--display-id=0")));
        Phone.IsLocked = false;
        await UntilTitleAsync("The desktop is open");
    }

    [Fact]
    public async Task A_failure_is_explained_and_can_be_tried_again()
    {
        await Ui;
        Phone.MakesDesktops = false;
        await ConnectAsync();

        await App.DoMainActionCommand.ExecuteAsync(null);

        await UntilTitleAsync("The desktop was closed");
        Assert.Equal((Tone.Problem, MainAction.Start), (App.Situation.Tone, App.Situation.Action));
        Assert.Equal("Android did not turn the display into a desktop.", App.Situation.Text);
        Assert.NotEmpty(App.Situation.Details);
        Phone.MakesDesktops = true;
        await App.DoMainActionCommand.ExecuteAsync(null);
        await UntilTitleAsync("The desktop is open");
    }

    [Fact]
    public async Task An_interruption_is_announced_and_can_be_ended()
    {
        await Ui;
        await OpenDesktopAsync();

        await Phone.UnplugAsync();
        await UntilTitleAsync("The connection was interrupted");
        Assert.Equal("Interrupted", ValueOf(App.Dashboard.Facts, "Connection"));

        await App.DoMainActionCommand.ExecuteAsync(null);
        await UntilTitleAsync("Connect your Pixel");
    }

    [Fact]
    public async Task One_of_several_phones_is_chosen()
    {
        await Ui;
        await Phone.PlugInAsync(others: "device { serial: \"192.168.1.20:5555\" state: DEVICE model: \"Pixel_8\" connection_type: SOCKET }");
        App.Start();
        await UntilTitleAsync("Pixel 9 Pro XL is ready");
        await UntilAsync(() => App.HasSeveralPhones && App.State.Phones.All(p => p.Details is not null));
        Assert.Equal(0, App.SelectedPhone);

        App.SelectedPhone = 1;

        await UntilTitleAsync("Desktop Mode is not possible");
        Assert.Contains("Connect it with a USB cable", App.Situation.Text, StringComparison.Ordinal);
        Assert.Equal(1, App.SelectedPhone);
    }

    [Fact]
    public async Task Shortcuts_work_while_a_desktop_is_open_and_belong_to_others_otherwise()
    {
        await Ui;
        await ConnectAsync();
        Assert.Null(Platform.Hotkeys);

        await App.DoMainActionCommand.ExecuteAsync(null);
        await UntilTitleAsync("The desktop is open");
        Assert.Equal(new HotkeySettings(), Platform.Hotkeys);
        Platform.Press(HotkeyAction.TogglePhoneScreen);
        await UntilAsync(() => Phone.IsPanelOff);
        await UntilAsync(() => App.Desktop.IsPhoneScreenOff);
        Platform.Press(HotkeyAction.TogglePhoneScreen);
        await UntilAsync(() => !Phone.IsPanelOff);
        Platform.Press(HotkeyAction.ShowApplication);
        Assert.Equal(1, Platform.WindowShown);

        Platform.Press(HotkeyAction.StopDesktop);
        await UntilTitleAsync("Pixel 9 Pro XL is ready");
        Assert.Null(Platform.Hotkeys);
    }

    [Fact]
    public async Task Closing_the_application_restores_the_phone()
    {
        await Ui;
        await OpenDesktopAsync();
        await App.Desktop.TogglePhoneScreenCommand.ExecuteAsync(null);
        Assert.True(Phone.IsPanelOff);

        await App.DisposeAsync();

        Assert.False(Phone.IsPanelOff);
        Assert.Null(Platform.Hotkeys);
    }
}
