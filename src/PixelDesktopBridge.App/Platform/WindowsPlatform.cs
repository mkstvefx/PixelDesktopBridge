using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using PixelDesktopBridge.Core.Settings;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Platform;

/// <summary>What the view models need from Windows.</summary>
internal sealed partial class WindowsPlatform : IPlatform, IDisposable
{
    private readonly Window _window;
    private readonly DispatcherQueue _queue;
    private readonly Hotkeys _hotkeys;
    private readonly SemaphoreSlim _dialog = new(1, 1);

    public WindowsPlatform(Window window)
    {
        _window = window;
        _queue = window.DispatcherQueue;
        Handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        _hotkeys = new Hotkeys(Handle, action => HotkeyPressed?.Invoke(action));
    }

    public event Action<HotkeyAction>? HotkeyPressed;

    /// <summary>An installer is ready and waits for the application to close.</summary>
    public event Action<string>? UpdateReady;

    /// <summary>The installer leaves its uninstaller next to the application.</summary>
    public bool CanInstallUpdates => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    public nint Handle { get; }

    public void Post(Action action) => _queue.TryEnqueue(() => action());

    public async Task<bool> AskAsync(Question question) =>
        await ShowAsync(new ContentDialog
        {
            Title = question.Title,
            Content = question.Text,
            PrimaryButtonText = question.Yes,
            CloseButtonText = question.No,
            DefaultButton = ContentDialogButton.Primary,
        }) == ContentDialogResult.Primary;

    /// <summary>One dialog after another; WinUI does not allow two at a time.</summary>
    public async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        await _dialog.WaitAsync();
        try
        {
            dialog.XamlRoot = _window.Content.XamlRoot;
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialog.Release();
        }
    }

    public async Task<string?> ChooseFileAsync(string suggestedName)
    {
        var picker = new FileSavePicker(_window.AppWindow.Id)
        {
            SuggestedFileName = suggestedName,
            DefaultFileExtension = ".txt",
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
        };
        picker.FileTypeChoices.Add("Text", [".txt"]);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    /// <summary>Opens a web page or a folder with the program Windows has for it.</summary>
    public void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();

    public void InstallUpdate(string installer) => UpdateReady?.Invoke(installer);

    public void ShowWindow()
    {
        const int Restore = 9;
        if (IsIconic(Handle))
        {
            ShowWindow(Handle, Restore);
        }

        SetForegroundWindow(Handle);
    }

    public bool SeesPhoneOnUsb() => UsbPhones.IsPixelConnected();

    public IReadOnlyList<HotkeyAction> UseHotkeys(HotkeySettings? hotkeys) => _hotkeys.Use(hotkeys);

    public void Dispose()
    {
        _hotkeys.Dispose();
        _dialog.Dispose();
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}
