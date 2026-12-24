using System.Globalization;
using System.Text.RegularExpressions;

namespace PixelDesktopBridge.Core.Phone;

/// <summary>An app window as Android's window manager lists it.</summary>
/// <param name="TaskId">Android's identifier of the task.</param>
/// <param name="Component">Package and activity, for example <c>com.android.settings/.Settings</c>.</param>
/// <param name="WindowingMode">freeform, fullscreen, multi-window or pinned.</param>
/// <param name="Left">Left edge in pixels of the display.</param>
/// <param name="Top">Top edge in pixels of the display.</param>
/// <param name="Right">Right edge in pixels of the display.</param>
/// <param name="Bottom">Bottom edge in pixels of the display.</param>
public sealed record AppWindow(int TaskId, string Component, string WindowingMode, int Left, int Top, int Right, int Bottom)
{
    public bool IsFreeform => WindowingMode == "freeform";

    public string Package => Component.Split('/', 2)[0];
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
                if (taskLine.Groups["name"].Value == "Desk")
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
                        Number(task.Groups["b"])));
                }

                task = null;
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
