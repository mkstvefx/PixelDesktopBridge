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

    [SupportedOSPlatform("windows")]
    private static bool PressF11()
    {
        const uint Keyboard = 1;
        const ushort F11 = 0x7A;
        const ushort F11Scan = 0x57;
        const uint KeyUp = 2;
        Span<Input> inputs =
        [
            new Input { Type = Keyboard, Key = new KeyboardInput { VirtualKey = F11, ScanCode = F11Scan } },
            new Input { Type = Keyboard, Key = new KeyboardInput { VirtualKey = F11, ScanCode = F11Scan, Flags = KeyUp } },
        ];
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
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
    private static partial bool ClientToScreen(nint window, ref Point point);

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
