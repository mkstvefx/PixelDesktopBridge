using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Settings;

namespace PixelDesktopBridge.Core.Diagnostics;

/// <summary>What a report is made of. Whatever is not known is left out.</summary>
public sealed record ReportContent
{
    public required string Version { get; init; }

    public required AppSettings Settings { get; init; }

    public int? AdbVersion { get; init; }

    public string? AdbProblem { get; init; }

    public AdbDevice? Device { get; init; }

    public PhoneDetails? Details { get; init; }

    public PhoneStatus? Status { get; init; }

    public SessionState? Session { get; init; }

    public IReadOnlyList<Screen> Screens { get; init; } = [];

    public IReadOnlyList<LogEntry> Log { get; init; } = [];
}

/// <summary>
/// A text file that helps to find out why something does not work. It stays on this computer until the person sends it to somebody,
/// contains no serial number, and names no apps that are open on the phone.
/// </summary>
public static class DiagnosticReport
{
    public static string Create(ReportContent content, Redactor redactor)
    {
        var text = new StringBuilder();
        void Line(string line = "") => text.Append(redactor.Clean(line)).Append('\n');
        void Section(string title)
        {
            Line();
            Line($"## {title}");
            Line();
        }

        Line("# PixelDesktopBridge diagnostic report");
        Line();
        Line(string.Create(CultureInfo.InvariantCulture, $"Created: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}"));
        Line($"Version: {content.Version}");
        Line($"Windows: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        Line($"Runtime: {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})");
        foreach (Screen screen in content.Screens)
        {
            Line(string.Create(CultureInfo.InvariantCulture, $"Monitor: {screen.Bounds.Width}x{screen.Bounds.Height} at {screen.Scale:P0}"));
        }

        Section("ADB");
        Line(content.AdbVersion is { } version ? string.Create(CultureInfo.InvariantCulture, $"Server: protocol {version}, this computer only") : "Server: not running");
        if (content.AdbProblem is { } problem)
        {
            Line($"Problem: {problem}");
        }

        Section("Phone");
        if (content.Device is { } device)
        {
            WritePhone(content, device, Line);
        }
        else
        {
            Line("No phone connected.");
        }

        if (content.Session is { } session)
        {
            Section("Session");
            WriteSession(session, Line);
        }

        Section("Settings");
        Line(SettingsStore.Format(content.Settings));

        Section("Log");
        foreach (LogEntry entry in content.Log)
        {
            Line(entry.ToString());
        }

        return text.ToString();
    }

    private static void WritePhone(ReportContent content, AdbDevice device, Action<string> line)
    {
        line($"State: {device.State}, {device.Connection}");
        line(string.Create(CultureInfo.InvariantCulture, $"Speed: {device.NegotiatedSpeedMbps?.ToString(CultureInfo.InvariantCulture) ?? "unknown"} Mbit/s"));
        if (content.Details is { } details)
        {
            line($"Model: {details.Manufacturer} {details.Model} ({details.DeviceCode})");
            line($"Android: {details.AndroidRelease}, API {details.FullApiLevel}, build {details.BuildId}, security patch {details.SecurityPatch}");
            line($"Desktop Mode: {details.SupportsDesktopMode?.ToString() ?? "unknown"}, floating windows: feature {details.HasFreeformFeature}, "
                + $"setting {details.FreeformSettingEnabled}, in use {details.WindowShellSupportsFreeform}");
            line($"Way to the desktop: {details.Adapter?.Name ?? "none"}, compatibility: {Compatibility.Name(Compatibility.Judge(details))}, knows desks: {details.KnowsDesks}, "
                + $"developer option {details.DesktopOptionEnabled}, refused: {details.Refusal}, second displays: {details.HasSecondaryDisplays?.ToString() ?? "unknown"}, "
                + $"switches its screen: {details.CanSwitchPanel}, keyboards: {details.AcceptsKeyboards}");
            foreach (CompatibilityCheck check in Compatibility.Evaluate(device, details))
            {
                line($"Check: {check.Outcome,-7} {check.Title}: {check.Explanation}");
            }
        }

        if (content.Status is { } status)
        {
            line($"Locked: {status.IsLocked}, asleep: {status.IsAsleep}");
            foreach (PhoneDisplay display in status.Displays)
            {
                DisplayWindows? windows = status.FindWindows(display.Id);
                line(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Display {display.Id}: {display.Type}, {display.Width}x{display.Height} at {display.Density} dpi, {display.State}/{display.CommittedState}, "
                    + $"desktop: {windows?.IsDesktop ?? false}, windows: {windows?.Windows.Count ?? 0}"));
            }
        }
    }

    private static void WriteSession(SessionState session, Action<string> line)
    {
        line($"Phase: {session.Phase}, phone's screen off: {session.IsPanelOff}, interruptions: {session.Reconnections}");
        line($"Renderer: {session.Renderer ?? "unknown"}, decoder: {session.Decoder ?? "processor"}");
        if (session.Error is { } error)
        {
            line($"Error: {error.Kind}: {error.Message}");
            foreach (string detail in error.Details)
            {
                line($"  {detail}");
            }
        }
    }
}
