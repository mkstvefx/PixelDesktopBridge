using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using PixelDesktopBridge.Core.Diagnostics;
using PixelDesktopBridge.Core.Phone;

namespace PixelDesktopBridge.Core.Acceptance;

/// <summary>The results of a hardware test as a text that can be kept as evidence. It contains no serial number.</summary>
public static class AcceptanceReport
{
    public static string Create(IReadOnlyList<AcceptanceResult> results, PhoneDetails? phone, string version, Redactor redactor)
    {
        var text = new StringBuilder();
        void Line(string line = "") => text.Append(redactor.Clean(line)).Append('\n');

        Line("# PixelDesktopBridge hardware test");
        Line();
        Line(string.Create(CultureInfo.InvariantCulture, $"- Date: {DateTimeOffset.Now:yyyy-MM-dd HH:mm zzz}"));
        Line($"- PixelDesktopBridge: {version}");
        Line($"- Computer: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        Line(phone is null
            ? "- Phone: unknown"
            : $"- Phone: {phone.Manufacturer} {phone.Model} ({phone.DeviceCode}), Android {phone.AndroidRelease}, API {phone.FullApiLevel}, build {phone.BuildId}, security patch {phone.SecurityPatch}");
        Line();
        Line("| | Promise | Result |");
        Line("|---|---|---|");
        foreach (AcceptanceResult result in results)
        {
            Line($"| {result.Id} | {result.Title} | {Name(result.Outcome)} |");
        }

        foreach (AcceptanceResult result in results.Where(r => r.Evidence.Count > 0))
        {
            Line();
            Line($"## {result.Id}. {result.Title}: {Name(result.Outcome)}");
            Line();
            foreach (string evidence in result.Evidence)
            {
                Line($"- {evidence}");
            }
        }

        return text.ToString();
    }

    public static string Name(AcceptanceOutcome outcome) => outcome switch
    {
        AcceptanceOutcome.Passed => "passed",
        AcceptanceOutcome.Failed => "failed",
        _ => "not tested",
    };
}
