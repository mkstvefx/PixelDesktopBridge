using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Controls;

/// <summary>A small dot that says at a glance whether something is all right. Empty for neutral facts.</summary>
public sealed partial class ToneMark : UserControl
{
    public static readonly DependencyProperty ToneProperty =
        DependencyProperty.Register(nameof(Tone), typeof(Tone), typeof(ToneMark), new PropertyMetadata(Tone.Neutral));

    public ToneMark() => InitializeComponent();

    public Tone Tone
    {
        get => (Tone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }
}
