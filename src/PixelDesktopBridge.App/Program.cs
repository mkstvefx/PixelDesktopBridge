using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace PixelDesktopBridge.App;

internal static partial class Program
{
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

        // Setup and uninstaller look for it, see packaging/installer.
        using var running = new Mutex(initiallyOwned: false, "PixelDesktopBridge");
        Application.Start(arguments =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint process);
}
