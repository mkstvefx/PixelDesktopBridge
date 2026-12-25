using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Pages;

/// <summary>Controls for the desktop: window, size and the phone's screen.</summary>
public sealed partial class DesktopPage : UserControl
{
    public DesktopPage(AppViewModel app)
    {
        App = app;
        InitializeComponent();
    }

    public AppViewModel App { get; }

    public DesktopViewModel Desktop => App.Desktop;
}
