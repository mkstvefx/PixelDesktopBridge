using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Pages;

/// <summary>Checks, the hardware test, connection, displays and the log.</summary>
public sealed partial class DiagnosticsPage : UserControl
{
    public DiagnosticsPage(AppViewModel app)
    {
        Diagnostics = app.Diagnostics;
        InitializeComponent();
    }

    public DiagnosticsViewModel Diagnostics { get; }
}
