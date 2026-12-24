using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Controls;

/// <summary>A setting with a few values: what it is about on the left, the values on the right.</summary>
public sealed partial class ChoiceRow : UserControl
{
    public static readonly DependencyProperty SettingProperty =
        DependencyProperty.Register(nameof(Setting), typeof(ChoiceSetting), typeof(ChoiceRow), new PropertyMetadata(null, OnSettingChanged));

    public ChoiceRow() => InitializeComponent();

    public ChoiceSetting? Setting
    {
        get => (ChoiceSetting?)GetValue(SettingProperty);
        set => SetValue(SettingProperty, value);
    }

    private static void OnSettingChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var row = (ChoiceRow)sender;
        if (args.OldValue is ChoiceSetting before)
        {
            before.PropertyChanged -= row.OnValueChanged;
        }

        if (args.NewValue is ChoiceSetting now)
        {
            // In this order: a ComboBox without items refuses to select one.
            row.Choices.ItemsSource = now.Names;
            row.Choices.SelectedIndex = now.Selected;
            now.PropertyChanged += row.OnValueChanged;
        }
    }

    private void OnValueChanged(object? sender, PropertyChangedEventArgs args) => Choices.SelectedIndex = Setting?.Selected ?? -1;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Setting is { } setting)
        {
            setting.Selected = Choices.SelectedIndex;
        }
    }
}
