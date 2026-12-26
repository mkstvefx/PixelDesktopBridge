using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PixelDesktopBridge.Core.Client;

/// <summary>What the application does with the client's window from outside. Everything is in physical pixels.</summary>
internal static partial class ClientWindow
{
    /// <summary>Brings the window to the front and gives it the keyboard. Windows permits that to the program in front only.</summary>
    public static bool Activate(nint window)
    {
        if (!OperatingSystem.IsWindows() || window == 0)
        {
            return false;
        }

        if (IsIconic(window))
        {
            const int Restore = 9;
            ShowWindow(window, Restore);
        }

        return SetForegroundWindow(window);
    }

    /// <summary>Presses F11 in the window, which is scrcpy's shortcut for fullscreen.</summary>
    public static bool ToggleFullscreen(nint window) => Activate(window) && OperatingSystem.IsWindows() && PressF11();

    /// <summary>Takes a maximized window back to its former size, so that this is what fullscreen returns to.</summary>
    public static void Restore(nint window)
    {
        const int Restore = 9;
        if (OperatingSystem.IsWindows() && window != 0)
        {
            ShowWindow(window, Restore);
        }
    }

    /// <summary>Whether the window is maximized. Null while it is minimized or fullscreen, or if there is none.</summary>
    public static bool? IsMaximized(nint window) =>
        !OperatingSystem.IsWindows() || window == 0 || IsIconic(window) || IsFullscreen(window) ? null : IsZoomed(window);

    /// <summary>True while the window covers a whole screen without borders.</summary>
    public static bool IsFullscreen(nint window)
    {
        if (!OperatingSystem.IsWindows() || window == 0)
        {
            return false;
        }

        const int Style = -16;
        const nint Caption = 0x00C00000;
        return (GetWindowLongPtrW(window, Style) & Caption) == 0;
    }

    /// <summary>Where the picture is, or null while the window is minimized, maximized or fullscreen.</summary>
    public static WindowPlacement? GetPlacement(nint window)
    {
        if (!OperatingSystem.IsWindows() || window == 0 || IsIconic(window) || IsZoomed(window) || IsFullscreen(window)
            || !GetClientRect(window, out Rect client) || client.Right <= 0 || client.Bottom <= 0)
        {
            return null;
        }

        var corner = default(Point);
        return ClientToScreen(window, ref corner) ? new WindowPlacement(corner.X, corner.Y, client.Right, client.Bottom) : null;
    }

    /// <summary>How large the picture is, also in fullscreen, or null while the window is minimized.</summary>
    public static (int Width, int Height)? GetSize(nint window) =>
        !OperatingSystem.IsWindows() || window == 0 || IsIconic(window) || !GetClientRect(window, out Rect client) || client.Right <= 0
            || client.Bottom <= 0 ? null : (client.Right, client.Bottom);

    /// <summary>Makes the client tell the phone its size again: it only does so when the size changes, so it changes by one pixel and back.</summary>
    public static void RepeatSize(nint window)
    {
        // The window neither moves nor comes to the front, and one that does not respond is not waited for.
        const uint NoMove = 0x2, NoOrder = 0x4, NoActivate = 0x10, NoOwnerOrder = 0x200, DoNotWait = 0x4000;
        const uint Flags = NoMove | NoOrder | NoActivate | NoOwnerOrder | DoNotWait;
        if (OperatingSystem.IsWindows() && window != 0 && GetWindowRect(window, out Rect outer))
        {
            int width = outer.Right - outer.Left;
            int height = outer.Bottom - outer.Top;
            SetWindowPos(window, 0, 0, 0, width, height - 1, Flags);
            SetWindowPos(window, 0, 0, 0, width, height, Flags);
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool PressF11()
    {
        const uint Keyboard = 1;
        const ushort F11 = 0x7A;
        const ushort F11Scan = 0x57;
        const uint Extended = 1;
        const uint KeyUp = 2;

        // Whoever has used a shortcut still holds its keys, and Ctrl+Shift+F11 means nothing to scrcpy. So they are released first.
        ReadOnlySpan<(ushort Key, ushort Scan, uint Flags)> modifiers =
        [
            (0xA0, 0x2A, 0), (0xA1, 0x36, 0), // Shift
            (0xA2, 0x1D, 0), (0xA3, 0x1D, Extended), // Ctrl
            (0xA4, 0x38, 0), (0xA5, 0x38, Extended), // Alt
            (0x5B, 0x5B, Extended), (0x5C, 0x5C, Extended), // Windows
        ];
        var inputs = new List<Input>();
        foreach ((ushort key, ushort scan, uint flags) in modifiers)
        {
            if (GetAsyncKeyState(key) < 0)
            {
                inputs.Add(new Input { Type = Keyboard, Key = new KeyboardInput { VirtualKey = key, ScanCode = scan, Flags = flags | KeyUp } });
            }
        }

        inputs.Add(new Input { Type = Keyboard, Key = new KeyboardInput { VirtualKey = F11, ScanCode = F11Scan } });
        inputs.Add(new Input { Type = Keyboard, Key = new KeyboardInput { VirtualKey = F11, ScanCode = F11Scan, Flags = KeyUp } });
        return SendInput((uint)inputs.Count, CollectionsMarshal.AsSpan(inputs), Marshal.SizeOf<Input>()) == inputs.Count;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsZoomed(nint window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetWindowLongPtrW(nint window, int index);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint window, out Rect rect);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Rect rect);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreen(nint window, ref Point point);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint SendInput(uint count, Span<Input> inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    /// <summary>INPUT with its union reduced to the keyboard member. The union is as large as MOUSEINPUT, 8 bytes more.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public KeyboardInput Key;
        private readonly ulong _padding;
    }
}
