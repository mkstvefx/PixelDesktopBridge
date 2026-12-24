using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PixelDesktopBridge.Core.Settings;

/// <summary>What a shortcut does.</summary>
public enum HotkeyAction
{
    TogglePhoneScreen,
    ToggleFullscreen,
    ShowApplication,
    StopDesktop,
}

/// <summary>Values as Windows defines them for RegisterHotKey.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// A shortcut such as "Ctrl+Shift+F9". The defaults use function keys on purpose: Ctrl+Alt with a letter is AltGr on many
/// keyboards, and a shortcut on it would make characters such as @ impossible to type.
/// </summary>
/// <param name="Key">The virtual key code of Windows.</param>
[JsonConverter(typeof(HotkeyConverter))]
public sealed record Hotkey(HotkeyModifiers Modifiers, int Key)
{
    private const int F1 = 0x70;

    private static readonly Dictionary<string, int> _names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pause"] = 0x13,
        ["Space"] = 0x20,
        ["PageUp"] = 0x21,
        ["PageDown"] = 0x22,
        ["End"] = 0x23,
        ["Home"] = 0x24,
        ["Left"] = 0x25,
        ["Up"] = 0x26,
        ["Right"] = 0x27,
        ["Down"] = 0x28,
        ["Insert"] = 0x2D,
        ["Delete"] = 0x2E,
        ["Enter"] = 0x0D,
    };

    /// <summary>
    /// A shortcut takes its keys away from every program, so it needs at least two modifier keys, or one together with a function
    /// key.
    /// </summary>
    public bool IsAcceptable =>
        (Modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0
        && (IsFunctionKey || int.PopCount((int)Modifiers) >= 2)
        && NameOf(Key) is not null;

    private bool IsFunctionKey => Key is >= F1 and < F1 + 24;

    public static bool TryParse(string? text, [NotNullWhen(true)] out Hotkey? hotkey)
    {
        hotkey = null;
        string[] parts = (text ?? "").Split('+', StringSplitOptions.TrimEntries);
        HotkeyModifiers modifiers = 0;
        foreach (string part in parts[..^1])
        {
            if (!Enum.TryParse(part, ignoreCase: true, out HotkeyModifiers modifier) || modifier == 0 || !Enum.IsDefined(modifier))
            {
                return false;
            }

            modifiers |= modifier;
        }

        if (KeyOf(parts[^1]) is not { } key)
        {
            return false;
        }

        hotkey = new Hotkey(modifiers, key);
        return hotkey.IsAcceptable;
    }

    public override string ToString()
    {
        IEnumerable<HotkeyModifiers> order = [HotkeyModifiers.Win, HotkeyModifiers.Ctrl, HotkeyModifiers.Alt, HotkeyModifiers.Shift];
        return string.Join('+', [.. order.Where(m => Modifiers.HasFlag(m)).Select(m => m.ToString()), NameOf(Key) ?? "?"]);
    }

    private static int? KeyOf(string name)
    {
        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0]))
        {
            return char.ToUpperInvariant(name[0]);
        }

        return _names.TryGetValue(name, out int key) ? key
            : name.Length is 2 or 3 && name[0] is 'F' or 'f'
                && int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= 24
                ? F1 + number - 1
                : null;
    }

    private static string? NameOf(int key) => key switch
    {
        >= F1 and < F1 + 24 => string.Create(CultureInfo.InvariantCulture, $"F{key - F1 + 1}"),
        >= '0' and <= '9' or >= 'A' and <= 'Z' => ((char)key).ToString(),
        _ => _names.FirstOrDefault(n => n.Value == key).Key,
    };

    /// <summary>Readable text in the settings file. What cannot be read becomes "no shortcut".</summary>
    internal sealed class HotkeyConverter : JsonConverter<Hotkey?>
    {
        public override Hotkey? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            TryParse(reader.GetString(), out Hotkey? hotkey) ? hotkey : null;

        public override void Write(Utf8JsonWriter writer, Hotkey? value, JsonSerializerOptions options) => writer.WriteStringValue(value?.ToString());
    }
}

/// <summary>One shortcut for every action. Null switches it off.</summary>
public sealed record HotkeySettings
{
    public Hotkey? TogglePhoneScreen { get; init; } = Default("F9");

    public Hotkey? ShowApplication { get; init; } = Default("F10");

    public Hotkey? ToggleFullscreen { get; init; } = Default("F11");

    public Hotkey? StopDesktop { get; init; } = Default("F12");

    public Hotkey? this[HotkeyAction action] => action switch
    {
        HotkeyAction.TogglePhoneScreen => TogglePhoneScreen,
        HotkeyAction.ToggleFullscreen => ToggleFullscreen,
        HotkeyAction.ShowApplication => ShowApplication,
        HotkeyAction.StopDesktop => StopDesktop,
        _ => null,
    };

    public HotkeySettings With(HotkeyAction action, Hotkey? hotkey) => action switch
    {
        HotkeyAction.TogglePhoneScreen => this with { TogglePhoneScreen = hotkey },
        HotkeyAction.ToggleFullscreen => this with { ToggleFullscreen = hotkey },
        HotkeyAction.ShowApplication => this with { ShowApplication = hotkey },
        HotkeyAction.StopDesktop => this with { StopDesktop = hotkey },
        _ => this,
    };

    private static Hotkey Default(string key) => Hotkey.TryParse($"Ctrl+Shift+{key}", out Hotkey? hotkey) ? hotkey : throw new FormatException(key);
}
