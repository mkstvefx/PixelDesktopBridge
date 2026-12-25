using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Controls;

/// <summary>A setting that is on or off.</summary>
public sealed partial class SwitchRow : UserControl
{
    public static readonly DependencyProperty SettingProperty =
        DependencyProperty.Register(nameof(Setting), typeof(SwitchSetting), typeof(SwitchRow), new PropertyMetadata(null));

    public SwitchRow() => InitializeComponent();

    public SwitchSetting? Setting
    {
        get => (SwitchSetting?)GetValue(SettingProperty);
        set => SetValue(SettingProperty, value);
    }
}
