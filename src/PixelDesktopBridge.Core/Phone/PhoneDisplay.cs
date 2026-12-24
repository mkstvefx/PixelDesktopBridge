using System.Globalization;
using System.Text.RegularExpressions;

namespace PixelDesktopBridge.Core.Phone;

/// <summary>What a display is actually showing, as opposed to what Android's power manager wants it to show.</summary>
public enum DisplayPower
{
    Unknown,
    Off,
    On,

    /// <summary>Low-power states such as the always-on display. The panel emits light.</summary>
    Doze,
}

/// <summary>One line of <c>cmd display get-displays</c>.</summary>
public sealed partial record PhoneDisplay
{
    /// <summary>The phone's own panel is always display 0.</summary>
    public const int BuiltIn = 0;

    public required int Id { get; init; }

    public required string Name { get; init; }

    /// <summary>INTERNAL, EXTERNAL, VIRTUAL, OVERLAY or WIFI.</summary>
    public required string Type { get; init; }

    /// <summary>
    /// Displays of one group sleep and wake together. Up to Android 17.0 the desktop belongs to the group of the phone's panel (0),
    /// since 17.2 it has a group of its own.
    /// </summary>
    public int GroupId { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public int Density { get; init; }

    /// <summary>The state that was requested.</summary>
    public DisplayPower State { get; init; }

    /// <summary>The state the hardware has confirmed. Virtual displays have none.</summary>
    public DisplayPower CommittedState { get; init; }

    /// <summary>False while Android mirrors the phone to this display instead of showing a desktop there.</summary>
    public bool CanHostTasks { get; init; }

    /// <summary>Whether Android may turn this display into a desktop.</summary>
    public bool AllowsDesktop { get; init; }

    public static IReadOnlyList<PhoneDisplay> ParseList(string output)
    {
        var displays = new List<PhoneDisplay>();
        foreach (string line in PhoneText.Lines(output))
        {
            Match match = Line().Match(line);
            if (!match.Success)
            {
                continue;
            }

            displays.Add(new PhoneDisplay
            {
                Id = Number(match.Groups["id"]),
                Name = match.Groups["name"].Value,
                Type = Field(line, "type") ?? "UNKNOWN",
                GroupId = Number(match.Groups["group"]),
                Width = Number(match.Groups["width"]),
                Height = Number(match.Groups["height"]),
                Density = int.TryParse(Field(line, "density"), NumberStyles.None, CultureInfo.InvariantCulture, out int density) ? density : 0,
                State = ParsePower(Field(line, "state")),
                CommittedState = ParsePower(Field(line, "committedState")),
                CanHostTasks = Field(line, "canHostTasks") == "true",
                AllowsDesktop = line.Contains("FLAG_ALLOWS_CONTENT_MODE_SWITCH", StringComparison.Ordinal),
            });
        }

        return displays;
    }

    // "Display id 2: DisplayInfo{"name", displayId 2, displayGroupId 1, FLAG_…, real 1920 x 1080, …"
    [GeneratedRegex("""^Display id (?<id>[0-9]{1,9}): DisplayInfo\{"(?<name>.*?)", displayId [0-9]+, displayGroupId (?<group>-?[0-9]{1,9}),.*?, real (?<width>[0-9]{1,9}) x (?<height>[0-9]{1,9}),""", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    /// <summary>Value of a plain "name value" pair. The delimiter before it keeps "state" from matching "committedState".</summary>
    private static string? Field(string line, string name)
    {
        string key = $", {name} ";
        int start = line.IndexOf(key, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        start += key.Length;
        int end = line.AsSpan(start).IndexOfAny(" ,}");
        return end < 0 ? line[start..] : line.Substring(start, end);
    }

    private static DisplayPower ParsePower(string? text) => text switch
    {
        "OFF" => DisplayPower.Off,
        "ON" or "VR" => DisplayPower.On,
        "DOZE" or "DOZE_SUSPEND" or "ON_SUSPEND" => DisplayPower.Doze,
        _ => DisplayPower.Unknown,
    };

    private static int Number(Group group) => int.Parse(group.ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
}
