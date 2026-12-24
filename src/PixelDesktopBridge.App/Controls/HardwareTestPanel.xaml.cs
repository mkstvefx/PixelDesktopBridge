using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Controls;

/// <summary>The guided test: what to do now, the two answers, and what is known so far.</summary>
public sealed partial class HardwareTestPanel : UserControl
{
    public static readonly DependencyProperty TestProperty =
        DependencyProperty.Register(nameof(Test), typeof(HardwareTestViewModel), typeof(HardwareTestPanel), new PropertyMetadata(null));

    public HardwareTestPanel() => InitializeComponent();

    public HardwareTestViewModel? Test
    {
        get => (HardwareTestViewModel?)GetValue(TestProperty);
        set => SetValue(TestProperty, value);
    }
}
