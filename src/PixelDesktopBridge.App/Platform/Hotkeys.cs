using System.Runtime.InteropServices;
using PixelDesktopBridge.Core.Settings;

namespace PixelDesktopBridge.App.Platform;

/// <summary>Shortcuts that work in every program. Windows reports them to the application's window.</summary>
internal sealed partial class Hotkeys : IDisposable
{
    private const uint HotkeyMessage = 0x0312;
    private const nuint SubclassId = 1;

    private readonly nint _window;
    private readonly Action<HotkeyAction> _pressed;

    // Windows keeps a pointer to it, so it must not be collected.
    private readonly SubclassCallback _callback;
    private readonly List<HotkeyAction> _registered = [];

    public Hotkeys(nint window, Action<HotkeyAction> pressed)
    {
        _window = window;
        _pressed = pressed;
        _callback = OnMessage;
        SetWindowSubclass(window, _callback, SubclassId, 0);
    }

    private delegate nint SubclassCallback(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    /// <summary>Replaces all shortcuts. Returns those that belong to another program.</summary>
    public IReadOnlyList<HotkeyAction> Use(HotkeySettings? hotkeys)
    {
        foreach (HotkeyAction action in _registered)
        {
            UnregisterHotKey(_window, (int)action);
        }

        _registered.Clear();
        List<HotkeyAction> taken = [];
        foreach (HotkeyAction action in Enum.GetValues<HotkeyAction>())
        {
            const uint NoRepeat = 0x4000;
            if (hotkeys?[action] is { } hotkey)
            {
                (RegisterHotKey(_window, (int)action, (uint)hotkey.Modifiers | NoRepeat, (uint)hotkey.Key) ? _registered : taken).Add(action);
            }
        }

        return taken;
    }

    public void Dispose()
    {
        Use(null);
        RemoveWindowSubclass(_window, _callback, SubclassId);
    }

    private nint OnMessage(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == HotkeyMessage && _registered.Contains((HotkeyAction)wParam))
        {
            _pressed((HotkeyAction)wParam);
            return 0;
        }

        return DefSubclassProc(window, message, wParam, lParam);
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint window, int id);

    [LibraryImport("comctl32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint window, [MarshalAs(UnmanagedType.FunctionPtr)] SubclassCallback callback, nuint id, nuint data);

    [LibraryImport("comctl32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint window, [MarshalAs(UnmanagedType.FunctionPtr)] SubclassCallback callback, nuint id);

    [LibraryImport("comctl32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);
}
