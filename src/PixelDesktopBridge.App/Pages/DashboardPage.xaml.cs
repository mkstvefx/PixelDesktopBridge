using System.Globalization;
using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Pages;

/// <summary>Phone, connection and session at a glance.</summary>
public sealed partial class DashboardPage : UserControl
{
    public DashboardPage(AppViewModel app)
    {
        App = app;
        Steps = [.. app.Dashboard.FirstSteps.Select((text, i) => new FirstStep((i + 1).ToString(CultureInfo.CurrentCulture), text))];
        InitializeComponent();
    }

    public AppViewModel App { get; }

    public IReadOnlyList<FirstStep> Steps { get; }
}
