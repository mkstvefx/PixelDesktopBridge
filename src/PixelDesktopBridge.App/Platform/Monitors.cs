using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PixelDesktopBridge.Core.Settings;

namespace PixelDesktopBridge.App.Platform;

/// <summary>The monitors of this computer in physical pixels.</summary>
internal static partial class Monitors
{
    private delegate bool MonitorCallback(nint monitor, nint context, nint area, nint parameter);

    /// <summary>All monitors, the one with the given window first. Can be called on any thread.</summary>
    public static IReadOnlyList<Screen> Read(nint window)
    {
        const uint Nearest = 2;
        nint own = MonitorFromWindow(window, Nearest);
        List<(bool IsOwn, Screen Screen)> monitors = [];
        EnumDisplayMonitors(
            0,
            0,
            (monitor, _, _, _) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(monitor, ref info))
                {
                    const int Effective = 0;
                    double scale = GetDpiForMonitor(monitor, Effective, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;
                    monitors.Add((monitor == own, new Screen(info.Monitor.ToArea(), info.Work.ToArea(), scale, RefreshRateOf(info))));
                }

                return true;
            },
            0);
        return monitors.Count == 0
            ? [new Screen(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1)] // a session without a monitor, such as a locked one
            : [.. monitors.OrderByDescending(m => m.IsOwn).Select(m => m.Screen)];
    }

    private static int RefreshRateOf(in MonitorInfo monitor)
    {
        const int Current = -1;
        var mode = new Mode { Size = (ushort)Marshal.SizeOf<Mode>() };

        // 0 and 1 stand for "whatever the device does", for example on a remote desktop.
        return EnumDisplaySettingsW(in monitor.Device[0], Current, ref mode) && mode.Frequency > 1 ? (int)mode.Frequency : 60;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplaySettingsW(in ushort device, int number, ref Mode mode);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint MonitorFromWindow(nint window, uint fallback);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(nint context, nint clip, [MarshalAs(UnmanagedType.FunctionPtr)] MonitorCallback callback, nint parameter);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [LibraryImport("shcore.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly ScreenArea ToArea() => new(Left, Top, Right - Left, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        public DeviceName Device;
    }

    /// <summary>UTF-16 with a zero at the end.</summary>
    [InlineArray(32)]
    private struct DeviceName
    {
        private ushort _first;
    }

    /// <summary>The two fields of DEVMODEW that matter here.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct Mode
    {
        [FieldOffset(68)]
        public ushort Size;

        [FieldOffset(184)]
        public uint Frequency;
    }
}
