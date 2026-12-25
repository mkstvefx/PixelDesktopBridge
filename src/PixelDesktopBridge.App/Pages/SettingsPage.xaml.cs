using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Pages;

/// <summary>Everything that can be chosen.</summary>
public sealed partial class SettingsPage : UserControl
{
    public SettingsPage(AppViewModel app)
    {
        Settings = app.Settings;
        InitializeComponent();
    }

    public SettingsViewModel Settings { get; }

    private void OnOpenLicenses(object sender, RoutedEventArgs args) =>
        Settings.OpenCommand.Execute(Path.Combine(AppContext.BaseDirectory, "licenses"));
}
