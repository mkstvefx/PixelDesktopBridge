using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Controls;

/// <summary>Facts below each other, with their names on the left.</summary>
public sealed partial class FactList : UserControl
{
    public static readonly DependencyProperty FactsProperty =
        DependencyProperty.Register(nameof(Facts), typeof(object), typeof(FactList), new PropertyMetadata(null));

    public FactList() => InitializeComponent();

    /// <summary>A list of <see cref="Fact"/>.</summary>
    public object? Facts
    {
        get => GetValue(FactsProperty);
        set => SetValue(FactsProperty, value);
    }
}
