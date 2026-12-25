using System.Globalization;

namespace PixelDesktopBridge.Core.Phone;

/// <summary>What changes on the phone while a session runs. Read in one go every few seconds.</summary>
public sealed record PhoneStatus
{
    private const string PowerMark = "#power";
    private const string KeyguardMark = "#keyguard";
    private const string WindowsMark = "#windows";

    /// <summary>Prints everything <see cref="Parse"/> needs. The filters keep names and other private details on the phone.</summary>
    internal const string Command =
        "cmd display get-displays; "
        + "echo '" + PowerMark + "'; dumpsys power | sed -n -e '/^ *mWakefulness=[A-Z]/p' -e '/powerGroupId: /p' -e '/current screen policy: /p'; "
        + "echo '" + KeyguardMark + "'; dumpsys window policy | sed -n '/KeyguardServiceDelegate/,/occluded=/p'; "
        + "echo '" + WindowsMark + "'; dumpsys activity containers";

    public IReadOnlyList<PhoneDisplay> Displays { get; init; } = [];

    public IReadOnlyList<DisplayWindows> Windows { get; init; } = [];

    /// <summary>True while the lock screen covers the phone, with or without a PIN.</summary>
    public bool IsLocked { get; init; }

    /// <summary>Groups of displays that are asleep, see <see cref="PhoneDisplay.GroupId"/>.</summary>
    public IReadOnlySet<int> SleepingGroups { get; init; } = new HashSet<int>();

    public bool IsAsleep => SleepingGroups.Contains(0);

    public PhoneDisplay? Panel => Displays.FirstOrDefault(d => d.Id == PhoneDisplay.BuiltIn);

    public PhoneDisplay? FindDisplay(int id) => Displays.FirstOrDefault(d => d.Id == id);

    public DisplayWindows? FindWindows(int displayId) => Windows.FirstOrDefault(w => w.DisplayId == displayId);

    internal static PhoneStatus Parse(string output)
    {
        Dictionary<string, string> sections = Split(output);
        return new PhoneStatus
        {
            Displays = PhoneDisplay.ParseList(sections[""]),
            Windows = DisplayWindows.Parse(sections.GetValueOrDefault(WindowsMark, "")),
            IsLocked = sections.GetValueOrDefault(KeyguardMark, "").Contains("showing=true", StringComparison.Ordinal),
            SleepingGroups = ParseSleepingGroups(sections.GetValueOrDefault(PowerMark, "")),
        };
    }

    /// <summary>
    /// Android's power manager names the screen policy of every display group: 0 off, 1 doze, 2 dim, 3 bright. The wakefulness it
    /// prints next to it is only valid after the first change since the phone was started.
    /// </summary>
    private static HashSet<int> ParseSleepingGroups(string text)
    {
        var sleeping = new HashSet<int>();
        int? group = null;
        bool anyPolicy = false;
        foreach (string line in text.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (Number(line, "powerGroupId: ") is { } id)
            {
                group = id;
            }
            else if (group is { } current && Number(line, "current screen policy: ") is { } policy)
            {
                anyPolicy = true;
                if (policy <= 1)
                {
                    sleeping.Add(current);
                }
            }
        }

        if (!anyPolicy && (text.Contains("mWakefulness=Asleep", StringComparison.Ordinal) || text.Contains("mWakefulness=Dozing", StringComparison.Ordinal)))
        {
            sleeping.Add(0);
        }

        return sleeping;
    }

    private static int? Number(string line, string label)
    {
        int start = line.IndexOf(label, StringComparison.Ordinal);
        return start >= 0 && int.TryParse(line.AsSpan(start + label.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;
    }

    private static Dictionary<string, string> Split(string output)
    {
        var sections = new Dictionary<string, string>(StringComparer.Ordinal);
        string name = "";
        int start = 0;
        int position = 0;
        while (position < output.Length)
        {
            int end = output.IndexOf('\n', position);
            end = end < 0 ? output.Length : end;
            if (output.AsSpan(position, end - position) is PowerMark or KeyguardMark or WindowsMark)
            {
                sections[name] = output[start..position];
                name = output[position..end];
                start = Math.Min(end + 1, output.Length);
            }

            position = end + 1;
        }

        sections[name] = output[start..];
        return sections;
    }
}
