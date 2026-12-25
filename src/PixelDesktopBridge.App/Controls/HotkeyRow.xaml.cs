using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PixelDesktopBridge.Core.Settings;
using PixelDesktopBridge.Presentation;
using Windows.System;
using Windows.UI.Core;

namespace PixelDesktopBridge.App.Controls;

/// <summary>A shortcut. It is changed by pressing the new one while the field has the focus.</summary>
public sealed partial class HotkeyRow : UserControl
{
    public static readonly DependencyProperty SettingProperty =
        DependencyProperty.Register(nameof(Setting), typeof(HotkeySetting), typeof(HotkeyRow), new PropertyMetadata(null));

    public HotkeyRow() => InitializeComponent();

    public HotkeySetting? Setting
    {
        get => (HotkeySetting?)GetValue(SettingProperty);
        set => SetValue(SettingProperty, value);
    }

    private static bool IsModifier(VirtualKey key) => key
        is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
        or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
        or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
        or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    private static HotkeyModifiers PressedModifiers()
    {
        static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        return (IsDown(VirtualKey.Control) ? HotkeyModifiers.Ctrl : 0)
            | (IsDown(VirtualKey.Shift) ? HotkeyModifiers.Shift : 0)
            | (IsDown(VirtualKey.Menu) ? HotkeyModifiers.Alt : 0)
            | (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows) ? HotkeyModifiers.Win : 0);
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        HotkeyModifiers modifiers = PressedModifiers();
        if (IsModifier(args.Key) || (args.Key is VirtualKey.Tab or VirtualKey.Escape && modifiers is 0 or HotkeyModifiers.Shift))
        {
            return; // only half of a shortcut, or the way out of the field
        }

        args.Handled = true;
        Setting?.Press(modifiers, (int)args.Key);
    }

    private void OnClear(object sender, RoutedEventArgs args) => Setting?.Clear();
}
