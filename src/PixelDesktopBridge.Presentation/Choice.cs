using CommunityToolkit.Mvvm.ComponentModel;
using PixelDesktopBridge.Core.Settings;

namespace PixelDesktopBridge.Presentation;

/// <summary>A setting with a few values to choose from.</summary>
public abstract class ChoiceSetting : ObservableObject
{
    /// <summary>Raised after the person has chosen something else.</summary>
    public event Action? Chosen;

    public required string Title { get; init; }

    public string Explanation { get; init; } = "";

    public abstract IReadOnlyList<string> Names { get; }

    public abstract int Selected { get; set; }

    /// <summary>Reads the setting again.</summary>
    internal void Update() => OnPropertyChanged(nameof(Selected));

    protected void OnChosen()
    {
        Update();
        Chosen?.Invoke();
    }
}

/// <inheritdoc/>
internal sealed class ChoiceSetting<T>(
    SettingsStore store,
    Func<AppSettings, T> read,
    Func<AppSettings, T, AppSettings> write,
    IReadOnlyList<(T Value, string Name)> values) : ChoiceSetting
{
    public override IReadOnlyList<string> Names { get; } = [.. values.Select(v => v.Name)];

    public override int Selected
    {
        get
        {
            T current = read(store.Current);
            return values.ToList().FindIndex(v => EqualityComparer<T>.Default.Equals(v.Value, current));
        }

        set
        {
            // A list that is being filled reports "nothing selected" for a moment.
            if (value >= 0 && value < values.Count && value != Selected)
            {
                store.Update(s => write(s, values[value].Value));
                OnChosen();
            }
        }
    }
}

/// <summary>A setting that is on or off.</summary>
public sealed class SwitchSetting : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly Func<AppSettings, bool> _read;
    private readonly Func<AppSettings, bool, AppSettings> _write;

    internal SwitchSetting(SettingsStore store, Func<AppSettings, bool> read, Func<AppSettings, bool, AppSettings> write)
    {
        _store = store;
        _read = read;
        _write = write;
    }

    public required string Title { get; init; }

    public string Explanation { get; init; } = "";

    public bool IsOn
    {
        get => _read(_store.Current);
        set
        {
            if (value != IsOn)
            {
                _store.Update(s => _write(s, value));
                Update();
            }
        }
    }

    internal void Update() => OnPropertyChanged(nameof(IsOn));
}

/// <summary>The shortcut for one action.</summary>
public sealed partial class HotkeySetting : ObservableObject
{
    private readonly SettingsStore _store;

    internal HotkeySetting(SettingsStore store, HotkeyAction action)
    {
        _store = store;
        Action = action;
    }

    public HotkeyAction Action { get; }

    public required string Title { get; init; }

    /// <summary>The shortcut as text. Empty if there is none.</summary>
    public string Text => Current?.ToString() ?? "";

    /// <summary>Why the shortcut does not work, or why the last one was refused.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    private Hotkey? Current => _store.Current.Hotkeys[Action];

    /// <summary>Called with every combination that is pressed while the field has the focus.</summary>
    /// <returns>Whether it was accepted.</returns>
    public bool Press(HotkeyModifiers modifiers, int key)
    {
        var hotkey = new Hotkey(modifiers, key);
        if (!hotkey.IsAcceptable)
        {
            Problem = "Use Ctrl, Alt or the Windows key together with another key, for example Ctrl+Shift+F9.";
            return false;
        }

        HotkeyAction? other = Enum.GetValues<HotkeyAction>().Where(a => a != Action && _store.Current.Hotkeys[a] == hotkey).Cast<HotkeyAction?>().FirstOrDefault();
        if (other is not null)
        {
            Problem = $"{hotkey} is already used for another action.";
            return false;
        }

        Set(hotkey);
        return true;
    }

    public void Clear() => Set(null);

    internal void Update(bool isTaken)
    {
        Problem = isTaken ? $"{Text} is used by another program." : null;
        OnPropertyChanged(nameof(Text));
    }

    private void Set(Hotkey? hotkey)
    {
        Problem = null;
        _store.Update(s => s with { Hotkeys = s.Hotkeys.With(Action, hotkey) });
        OnPropertyChanged(nameof(Text));
    }
}
