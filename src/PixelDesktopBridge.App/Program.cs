using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace PixelDesktopBridge.App;

internal static partial class Program
{
    /// <summary>Setup and uninstaller look for it, see packaging/installer.</summary>
    private static Mutex? _running;

    /// <summary>Two instances would compete for the phone, so a second one only brings the first to the front.</summary>
    [STAThread]
    private static void Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        AppInstance first = AppInstance.FindOrRegisterForKey("PixelDesktopBridge");
        if (!first.IsCurrent)
        {
            AllowSetForegroundWindow(first.ProcessId);
            AppActivationArguments arguments = AppInstance.GetCurrent().GetActivatedEventArgs();
            Task.Run(async () => await first.RedirectActivationToAsync(arguments)).Wait(TimeSpan.FromSeconds(5));
            return;
        }

        _running = new Mutex(initiallyOwned: false, "PixelDesktopBridge");
        Application.Start(arguments =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        _running.Dispose();
    }

    /// <summary>
    /// Starts the installer of a newer version. To be called when everything is stopped, right before the window closes: Windows can
    /// examine the file first, and until then there is something to see. Setup shows its progress, asks nothing, and opens the new
    /// version at the end. It replaces this copy, so it has to install for the same people: for everybody means that Windows asks for
    /// an administrator.
    /// </summary>
    internal static void StartInstaller(string installer)
    {
        _running?.Dispose();
        bool isForEverybody = AppContext.BaseDirectory.StartsWith(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase);
        try
        {
            using Process? setup = Process.Start(installer, ["/SILENT", "/NORESTART", isForEverybody ? "/ALLUSERS" : "/CURRENTUSER", "/update=1"]);
        }
        catch (Win32Exception)
        {
            // Windows or a virus scanner does not allow it. This version stays, opens again and offers the update once more.
            AppInstance.GetCurrent().UnregisterKey();
            using Process? again = Process.Start(Environment.ProcessPath!);
        }
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint process);
}
