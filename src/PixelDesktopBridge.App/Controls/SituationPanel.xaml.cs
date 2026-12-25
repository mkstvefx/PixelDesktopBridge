using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Controls;

/// <summary>Where things stand in one sentence, and the button for what comes next.</summary>
public sealed partial class SituationPanel : UserControl
{
    public static readonly DependencyProperty AppProperty =
        DependencyProperty.Register(nameof(App), typeof(AppViewModel), typeof(SituationPanel), new PropertyMetadata(null));

    public SituationPanel() => InitializeComponent();

    public AppViewModel? App
    {
        get => (AppViewModel?)GetValue(AppProperty);
        set => SetValue(AppProperty, value);
    }
}
