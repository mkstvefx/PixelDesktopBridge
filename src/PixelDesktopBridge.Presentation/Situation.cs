using System.Globalization;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Workspaces;

namespace PixelDesktopBridge.Presentation;

/// <summary>What the large button does.</summary>
public enum MainAction
{
    None,
    Start,
    Stop,
    Prepare,

    /// <summary>Show the phone's lock screen on the computer.</summary>
    Unlock,
}

public enum Tone
{
    Neutral,
    Good,
    Attention,
    Problem,
}

/// <summary>The state of the application in words a person can act on.</summary>
public sealed record Situation(string Title, string Text, Tone Tone = Tone.Neutral, MainAction Action = MainAction.None, string ActionText = "", bool IsBusy = false)
{
    /// <summary>Lines that may explain a problem. They come from the phone or from scrcpy.</summary>
    public IReadOnlyList<string> Details { get; init; } = [];

    /// <summary>The saved desktop is opened by the large button, and an empty one by another.</summary>
    public bool CanStartNew { get; init; }

    public static Situation Describe(BridgeState state, bool seesPhoneOnUsb = false)
    {
        string name = state.Phone?.Name ?? "Your phone";
        return state.Stage switch
        {
            BridgeStage.Starting => new("Looking for your phone", "", IsBusy: true),
            BridgeStage.NoAdb => new(
                "Phones cannot be reached",
                $"{state.AdbProblem} PixelDesktopBridge keeps trying.",
                Tone.Problem),
            BridgeStage.NoPhone when seesPhoneOnUsb => new(
                "Switch on USB debugging",
                "Windows sees a phone, but the phone does not accept commands yet. Follow the steps below on the phone.",
                Tone.Attention),
            BridgeStage.NoPhone => new("Connect your Pixel", "Use a USB cable that carries data, not only power."),
            BridgeStage.Unauthorized => new(
                "Allow this computer on your phone",
                "Unlock the phone and answer the question about USB debugging. Choose “Always allow from this computer” to be asked only once.",
                Tone.Attention),
            BridgeStage.Connecting when state.Phone?.Details is { IsStarted: false } => new($"{name} is starting", "This takes a moment.", IsBusy: true),
            BridgeStage.Connecting => new($"Connecting to {name}", "This takes a moment.", IsBusy: true),
            BridgeStage.Unsupported => new(
                "Desktop Mode is not possible",
                string.Join(' ', state.Phone!.Checks.Where(c => c.Outcome == CheckOutcome.Failed && c.Id != Compatibility.WindowsCheck).Select(c => c.Explanation)),
                Tone.Problem),
            BridgeStage.NeedsPreparation => new(
                $"Prepare {name} once",
                "Android's developer option for floating windows has to be switched on, and the phone has to be restarted. This is needed only once.",
                Tone.Attention,
                MainAction.Prepare,
                "Prepare phone"),
            BridgeStage.NeedsDesktopOption => new(
                $"Switch on Desktop Mode on {name}",
                "This Android has Desktop Mode as a preview, and did not open it. Its developer option has to be switched on, and the phone has to be restarted. This is needed only once.",
                Tone.Attention,
                MainAction.Prepare,
                "Prepare phone"),
            BridgeStage.NeedsRestart => new(
                $"Restart {name} once",
                "Everything that Desktop Mode needs is switched on. It takes effect when the phone has been restarted.",
                Tone.Attention,
                MainAction.Prepare,
                "Restart phone"),
            BridgeStage.Restarting => new(
                $"{name} is restarting",
                "This takes about a minute. Leave the cable connected.",
                IsBusy: true),
            BridgeStage.Ready when state.Session?.Error is { } error => new(
                "The desktop was closed",
                error.Message,
                Tone.Problem,
                MainAction.Start,
                Saved(state) is null ? "Start desktop" : Resume) { Details = error.Details, CanStartNew = Saved(state) is not null },
            BridgeStage.Ready when Saved(state) is { } saved => new(
                $"{name} is ready",
                $"Your last desktop is saved on the phone, with {Count(saved.Windows.Count)}, from {When(saved.SavedAt)}.",
                Tone.Good,
                MainAction.Start,
                Resume) { CanStartNew = true },
            BridgeStage.Ready => new(
                $"{name} is ready",
                "Its apps open in windows on this computer. They keep running on the phone.",
                Tone.Good,
                MainAction.Start,
                "Start desktop"),
            _ => DescribeSession(state.Session!, name),
        };
    }

    private const string Resume = "Resume previous session";

    private static SavedWorkspace? Saved(BridgeState state) => state.Phone?.Workspace is { Windows.Count: > 0 } saved ? saved : null;

    private static string Count(int apps) => apps == 1 ? "1 app" : string.Create(CultureInfo.InvariantCulture, $"{apps} apps");

    private static string When(DateTimeOffset time)
    {
        DateTime local = time.LocalDateTime;
        return local.Date == DateTime.Today ? $"today, {local:t}" : $"{local:d}, {local:t}";
    }

    /// <summary>Nobody should think that everything is as it was when it is not.</summary>
    private static IEnumerable<string> DescribeRestored(IReadOnlyList<RestoredApp> apps)
    {
        string[] anew = [.. apps.Where(a => a.How == RestoredHow.OpenedAnew).Select(a => a.App).Distinct()];
        string[] failed = [.. apps.Where(a => a.How == RestoredHow.Failed).Select(a => a.App).Distinct()];
        if (anew.Length > 0)
        {
            yield return $"Android no longer had what was open in {string.Join(", ", anew)}, so there you begin anew.";
        }

        if (failed.Length > 0)
        {
            yield return $"Could not be opened: {string.Join(", ", failed)}. This is tried again the next time.";
        }
    }

    private static Situation DescribeSession(SessionState session, string name) => session.Phase switch
    {
        SessionPhase.WaitingForUnlock => new(
            $"Unlock {name}",
            "Android opens the desktop only on an unlocked phone. Unlock it by hand, or from this computer: the window with the phone's screen stays black while you type the PIN, because Android hides it. Press Enter at the end.",
            Tone.Attention,
            MainAction.Unlock,
            "Unlock from here"),
        SessionPhase.Running when session.Restoring is { } apps => new(
            "Bringing your desktop back",
            $"{session.Restored.Count} of {Count(apps)} so far.",
            Tone.Good,
            MainAction.Stop,
            "Stop desktop",
            IsBusy: true),
        SessionPhase.Running => new(
            "The desktop is open",
            string.Join(' ', (string[])[session.IsPanelOff ? $"The screen of {name} is off." : $"The screen of {name} is on.", .. DescribeRestored(session.Restored)]),
            Tone.Good,
            MainAction.Stop,
            "Stop desktop"),
        SessionPhase.Reconnecting => new(
            "The connection was interrupted",
            string.Join(" ", new[] { session.LastInterruption?.Message, $"{name} works as usual again. The desktop opens once more as soon as possible." }.OfType<string>()),
            Tone.Attention,
            MainAction.Stop,
            "Stop waiting",
            IsBusy: true),
        SessionPhase.Stopping or SessionPhase.Ended => new("Closing the desktop", "The phone is being restored.", IsBusy: true),
        _ => new("Opening the desktop", "", Tone.Neutral, MainAction.Stop, "Cancel", IsBusy: true),
    };
}
