using System.Runtime.InteropServices;

namespace PixelDesktopBridge.App.Platform;

/// <summary>What plays sound on this computer.</summary>
internal static partial class SoundOutput
{
    public static bool IsThere() => waveOutGetNumDevs() > 0;

    [LibraryImport("winmm.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint waveOutGetNumDevs();
}
