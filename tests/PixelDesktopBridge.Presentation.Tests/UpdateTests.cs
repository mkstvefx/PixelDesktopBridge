using Xunit;

namespace PixelDesktopBridge.Presentation.Tests;

/// <summary>This is version 1.2.3.</summary>
public sealed class UpdateTests : AppTest
{
    [Fact]
    public async Task Update_now_downloads_and_installs()
    {
        await Ui;
        Web.Publish("1.2.4");
        App.Start();
        await UntilAsync(() => App.Updates.IsOffered);
        Assert.Equal("PixelDesktopBridge 1.2.4 is available. You have 1.2.3.", App.Updates.Offer);
        Assert.Single(Web.Requests);

        await App.Updates.InstallCommand.ExecuteAsync(null);

        Assert.EndsWith("PixelDesktopBridge-1.2.4-x64-setup.exe", Platform.Installer, StringComparison.Ordinal);
        Assert.True(File.Exists(Platform.Installer));
        Assert.True(App.Updates.IsInstalling);
        Assert.False(App.Updates.PostponeCommand.CanExecute(null));
        Assert.Empty(Platform.Questions);
    }

    [Fact]
    public async Task Later_downloads_nothing()
    {
        await Ui;
        Web.Publish("1.2.4");
        App.Start();
        await UntilAsync(() => App.Updates.IsOffered);

        App.Updates.PostponeCommand.Execute(null);

        Assert.False(App.Updates.IsOffered);
        Assert.Single(Web.Requests);
        Assert.Null(Platform.Installer);

        // It can still be had in the settings.
        await App.Updates.CheckCommand.ExecuteAsync(null);
        Assert.True(App.Updates.IsOffered);
    }

    [Fact]
    public async Task An_open_desktop_is_closed_only_with_consent()
    {
        await Ui;
        Web.Publish("1.2.4");
        await OpenDesktopAsync();
        await UntilAsync(() => App.Updates.IsOffered);
        Platform.Agrees = false;

        await App.Updates.InstallCommand.ExecuteAsync(null);

        Assert.Single(Platform.Questions);
        Assert.False(App.Updates.IsOffered);
        Assert.Null(Platform.Installer);
        Assert.Equal("The desktop is open", App.Situation.Title);
    }

    [Fact]
    public async Task A_wrong_file_is_not_installed()
    {
        await Ui;
        Web.Publish("1.2.4", promised: [1]);
        App.Start();
        await UntilAsync(() => App.Updates.IsOffered);

        await App.Updates.InstallCommand.ExecuteAsync(null);

        Assert.Null(Platform.Installer);
        Assert.Contains("not the one that was published", App.Notice, StringComparison.Ordinal);
        Assert.True(App.Updates.IsOffered);
        Assert.True(App.Updates.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_copy_without_installer_opens_the_page()
    {
        await Ui;
        Web.Publish("1.2.4");
        Platform.CanInstallUpdates = false;
        await App.Updates.CheckCommand.ExecuteAsync(null);

        await App.Updates.InstallCommand.ExecuteAsync(null);

        Assert.Equal(["https://github.com/mkstvefx/PixelDesktopBridge/releases/tag/v1.2.4"], Platform.Opened);
        Assert.Null(Platform.Installer);
    }

    [Fact]
    public async Task Nobody_is_asked_who_does_not_want_that()
    {
        await Ui;
        Web.Publish("1.2.4");
        App.Updates.LooksForUpdates.IsOn = false;
        await ConnectAsync();
        await Task.Delay(200, Token);
        await Ui;
        Assert.Empty(Web.Requests);

        await App.Updates.CheckCommand.ExecuteAsync(null);
        Assert.Equal("Version 1.2.4 is available.", App.Updates.Result);
    }

    [Fact]
    public async Task Without_the_internet_only_the_settings_mention_it()
    {
        await Ui;
        App.Start();
        await UntilAsync(() => App.Updates.Result is not null);

        Assert.Equal("GitHub could not be reached to look for a new version.", App.Updates.Result);
        Assert.Null(App.Notice);
        Assert.False(App.Updates.IsOffered);

        Web.Publish("1.2.3");
        await App.Updates.CheckCommand.ExecuteAsync(null);
        Assert.Equal("This is the newest version.", App.Updates.Result);
    }
}
