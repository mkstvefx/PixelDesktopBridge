using System.Globalization;
using System.Text.RegularExpressions;

namespace PixelDesktopBridge.Core.Phone;

/// <summary>An app window as Android's window manager lists it.</summary>
/// <param name="TaskId">Android's identifier of the task.</param>
/// <param name="Component">Package and activity that are on top in this window, for example <c>com.android.settings/.Settings</c>.</param>
/// <param name="WindowingMode">freeform, fullscreen, multi-window or pinned.</param>
/// <param name="Left">Left edge in pixels of the display.</param>
/// <param name="Top">Top edge in pixels of the display.</param>
/// <param name="Right">Right edge in pixels of the display.</param>
/// <param name="Bottom">Bottom edge in pixels of the display.</param>
public sealed record AppWindow(int TaskId, string Component, string WindowingMode, int Left, int Top, int Right, int Bottom)
{
    public bool IsFreeform => WindowingMode == "freeform";

    /// <summary>Fills the display without a title bar, so that it can be neither moved nor resized nor closed.</summary>
    public bool IsFullscreen => WindowingMode == "fullscreen" && !IsMinimized;

    /// <summary>
    /// The app that the window belongs to. What is on top can be of another one for a while, such as Android's question for a permission.
    /// </summary>
    public string Package => (BaseComponent ?? Component).Split('/', 2)[0];

    /// <summary>Package and activity that the window was opened with, if something else is on top.</summary>
    public string? BaseComponent { get; init; }

    /// <summary>The desk this window is on, or null. A minimized window is on none.</summary>
    public int? DeskId { get; init; }

    public bool IsMinimized { get; init; }

    /// <summary>
    /// A floating window that Android has put next to the desk instead of onto it. It is behind the wallpaper, so nobody can see
    /// or reach it. This happens to an app that starts while a busy phone is still opening another one.
    /// </summary>
    public bool IsLost => IsFreeform && DeskId is null && !IsMinimized;
}

/// <summary>What Android's window manager knows about one display, read from <c>dumpsys activity containers</c>.</summary>
public sealed partial record DisplayWindows
{
    public required int DisplayId { get; init; }

    /// <summary>Windowing mode for new windows. "freeform" is what makes a display a desktop.</summary>
    public string DefaultWindowingMode { get; init; } = "undefined";

    /// <summary>
    /// The desk, which is what Android's window shell calls a desktop with its floating windows. Null if it has not made this
    /// display a desktop. With several desks it is the topmost, which is the one that is visible.
    /// </summary>
    public int? DeskId { get; init; }

    /// <summary>App windows, topmost first. Launcher and wallpaper are not included.</summary>
    public IReadOnlyList<AppWindow> Windows { get; init; } = [];

    /// <summary>True if Android itself manages this display as a desktop with floating windows.</summary>
    public bool IsDesktop => DefaultWindowingMode == "freeform" && DeskId is not null;

    public static IReadOnlyList<DisplayWindows> Parse(string output)
    {
        var displays = new List<DisplayWindows>();
        DisplayWindows? display = null;
        var windows = new List<AppWindow>();
        Match? task = null;
        bool isInWindow = false; // The lines are about the window that was found last.
        Match? root = null; // The desk, or the place for its minimized windows, that the lines are below.

        void Finish()
        {
            if (display is not null)
            {
                displays.Add(display with { Windows = [.. windows] });
                windows.Clear();
            }
        }

        foreach (string line in PhoneText.Lines(output))
        {
            if (DisplayLine().Match(line) is { Success: true } displayLine)
            {
                Finish();
                display = new DisplayWindows { DisplayId = Number(displayLine.Groups["id"]) };
                task = null;
                isInWindow = false;
                root = null;
            }
            else if (display is null)
            {
                continue;
            }
            else if (AreaLine().Match(line) is { Success: true } area)
            {
                display = display with { DefaultWindowingMode = Mode(area.Groups["mode"].Value) };
            }
            else if (TaskLine().Match(line) is { Success: true } taskLine)
            {
                task = taskLine;
                isInWindow = false;
                if (root is not null && taskLine.Groups["id"].Index <= root.Groups["id"].Index)
                {
                    root = null;
                }

                string name = taskLine.Groups["name"].Value;
                if (name == "Desk" || name.StartsWith("MinimizedDesk", StringComparison.Ordinal))
                {
                    root = taskLine;
                }

                if (name == "Desk")
                {
                    display = display with { DeskId = display.DeskId ?? Number(taskLine.Groups["id"]) };
                }
            }
            else if (task is not null && ActivityLine().Match(line) is { Success: true } activity)
            {
                // The first activity below a task is the one on top. Activities of the same task further down belong to its back stack.
                string component = activity.Groups["component"].Value;
                if (task.Groups["type"].Value == "standard" && !component.EndsWith(".DesktopWallpaperActivity", StringComparison.Ordinal))
                {
                    windows.Add(new AppWindow(
                        Number(task.Groups["id"]),
                        component,
                        Mode(task.Groups["mode"].Value),
                        Number(task.Groups["l"]),
                        Number(task.Groups["t"]),
                        Number(task.Groups["r"]),
                        Number(task.Groups["b"]))
                    {
                        DeskId = root?.Groups["name"].Value == "Desk" ? Number(root.Groups["id"]) : null,
                        IsMinimized = root is not null && root.Groups["name"].Value != "Desk",
                    });
                    isInWindow = true;
                }

                task = null;
            }
            else if (isInWindow && ActivityLine().Match(line) is { Success: true } below)
            {
                windows[^1] = windows[^1] with { BaseComponent = below.Groups["component"].Value };
            }
        }

        Finish();
        return displays;
    }

    // ├─ Display 2 name="Desktop" type=undefined mode=fullscreen …
    [GeneratedRegex("""^\W*Display (?<id>[0-9]{1,9}) name=""", RegexOptions.CultureInvariant)]
    private static partial Regex DisplayLine();

    // ├─ DefaultTaskDisplayArea type=undefined mode=FREEFORM override-mode=…
    [GeneratedRegex("""^\W*DefaultTaskDisplayArea type=\S+ mode=(?<mode>\S+)""", RegexOptions.CultureInvariant)]
    private static partial Regex AreaLine();

    // ├─ Task=11(Desk) type=standard mode=FREEFORM override-mode=… requested-bounds=… bounds=[0,0][1920,1080]
    [GeneratedRegex("""^\W*Task=(?<id>[0-9]{1,9})(?:\((?<name>[^)]*)\))? type=(?<type>\S+) mode=(?<mode>\S+) .* bounds=\[(?<l>-?[0-9]{1,9}),(?<t>-?[0-9]{1,9})\]\[(?<r>-?[0-9]{1,9}),(?<b>-?[0-9]{1,9})\]""", RegexOptions.CultureInvariant)]
    private static partial Regex TaskLine();

    // └─ ActivityRecord{115291966 u0 com.android.settings/.Settings t13} type=…
    [GeneratedRegex("""^\W*ActivityRecord\{\S+ u\d+ (?<component>\S+)""", RegexOptions.CultureInvariant)]
    private static partial Regex ActivityLine();

    private static string Mode(string text) => text.ToLowerInvariant();

    private static int Number(Group group) => int.Parse(group.ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
}
