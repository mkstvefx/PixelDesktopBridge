using PixelDesktopBridge.Core.Settings;

namespace PixelDesktopBridge.Presentation;

/// <summary>A question that has to be answered before something happens that cannot be undone at once.</summary>
public sealed record Question(string Title, string Text, string Yes, string No);

/// <summary>What the view models need from the program that shows them.</summary>
public interface IPlatform
{
    /// <summary>Raised on the thread of the user interface when a shortcut is pressed anywhere in Windows.</summary>
    event Action<HotkeyAction>? HotkeyPressed;

    /// <summary>Runs something on the thread of the user interface, later if this is another thread.</summary>
    void Post(Action action);

    Task<bool> AskAsync(Question question);

    /// <summary>Lets the person choose where to save a text file. Null if they have changed their mind.</summary>
    Task<string?> ChooseFileAsync(string suggestedName);

    /// <summary>Opens a web page or a folder.</summary>
    void Open(string target);

    /// <summary>Whether this copy was installed by the installer, which can then replace it.</summary>
    bool CanInstallUpdates { get; }

    /// <summary>Closes the application like the person would, runs the installer, and opens the application again.</summary>
    void InstallUpdate(string installer);

    /// <summary>Brings the application's own window to the front.</summary>
    void ShowWindow();

    /// <summary>
    /// Whether Windows sees a phone on USB that ADB does not. Then the cable is fine, but USB debugging is off or the driver is
    /// missing.
    /// </summary>
    bool SeesPhoneOnUsb();

    /// <summary>
    /// Registers the shortcuts, or removes them if there are none. Returns those that another program already uses.
    /// </summary>
    IReadOnlyList<HotkeyAction> UseHotkeys(HotkeySettings? hotkeys);
}
