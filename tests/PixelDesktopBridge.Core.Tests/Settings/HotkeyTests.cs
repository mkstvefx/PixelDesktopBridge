using PixelDesktopBridge.Core.Settings;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Settings;

public sealed class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Shift+F9", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x78)]
    [InlineData("ctrl + f11", HotkeyModifiers.Ctrl, 0x7A)]
    [InlineData("Win+Alt+P", HotkeyModifiers.Win | HotkeyModifiers.Alt, 'P')]
    [InlineData("Ctrl+Alt+PageUp", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x21)]
    [InlineData("Ctrl+Shift+7", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, '7')]
    public void Text_is_understood(string text, HotkeyModifiers modifiers, int key)
    {
        Assert.True(Hotkey.TryParse(text, out Hotkey? hotkey));
        Assert.Equal(new Hotkey(modifiers, key), hotkey);
        Assert.True(Hotkey.TryParse(hotkey.ToString(), out Hotkey? again));
        Assert.Equal(hotkey, again);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("F9")] // would take the key away from every program
    [InlineData("Shift+F9")]
    [InlineData("Ctrl+C")]
    [InlineData("Shift+A")]
    [InlineData("Ctrl+Shift+")]
    [InlineData("Ctrl+Shift+F25")]
    [InlineData("Ctrl+Shift+Nonsense")]
    [InlineData("Hyper+Ctrl+A")]
    [InlineData("0+Ctrl+Shift+A")]
    public void What_is_no_shortcut_or_too_common_is_refused(string? text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void Defaults_leave_the_characters_of_other_keyboard_layouts_alone()
    {
        var defaults = new HotkeySettings();

        Hotkey[] all = [.. Enum.GetValues<HotkeyAction>().Select(a => defaults[a]!)];

        Assert.Equal(all.Length, all.Distinct().Count());
        Assert.All(all, h => Assert.False(h.Modifiers.HasFlag(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt), $"{h} is AltGr"));
    }

    [Fact]
    public void One_shortcut_can_be_changed()
    {
        Assert.True(Hotkey.TryParse("Win+Shift+Z", out Hotkey? hotkey));

        HotkeySettings changed = new HotkeySettings().With(HotkeyAction.StopDesktop, hotkey);

        Assert.Equal("Win+Shift+Z", changed[HotkeyAction.StopDesktop]!.ToString());
        Assert.Equal("Ctrl+Shift+F9", changed[HotkeyAction.TogglePhoneScreen]!.ToString());
    }
}
