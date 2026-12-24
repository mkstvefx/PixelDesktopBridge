using System.Diagnostics;
using System.Globalization;
using System.Text;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;

namespace PixelDesktopBridge.Core.Acceptance;

/// <summary>
/// Goes through everything the project promises on a real phone, together with the person in front of it. Whatever can be measured
/// is measured; the person is asked only for what no program can see. A step that could not be done stays open and never counts as
/// passed.
/// </summary>
public sealed class AcceptanceTest(Bridge bridge, PhoneShell shell, IAcceptanceGuide guide)
{
    /// <summary>Contains letters that change places between common keyboard layouts.</summary>
    internal const string Word = "lazy-42";

    private const int Attempts = 3;
    private static readonly CompositeFormat _measured = CompositeFormat.Parse("{0:HH:mm:ss} measured: {1}");
    private static readonly CompositeFormat _answered = CompositeFormat.Parse("{0:HH:mm:ss} asked: “{1}” Answer: {2}.");

    private readonly Lock _lock = new();
    private readonly List<string> _evidence = [];
    private AcceptanceResult[] _results =
    [
        new("A", "A Pixel 9 Pro XL connects over USB-C", AcceptanceOutcome.Open, []),
        new("B", "Android's own Desktop Mode appears on this computer", AcceptanceOutcome.Open, []),
        new("C", "Apps run in floating windows", AcceptanceOutcome.Open, []),
        new("D", "The laptop's keyboard and trackpad control it", AcceptanceOutcome.Open, []),
        new("E", "The phone's screen can be switched off completely", AcceptanceOutcome.Open, []),
        new("F", "The desktop keeps running while the screen is off", AcceptanceOutcome.Open, []),
        new("G", "The phone's screen can be switched on again", AcceptanceOutcome.Open, []),
        new("H", "Pulling the cable ends everything safely", AcceptanceOutcome.Open, []),
        new("I", "Neither root nor an unlocked bootloader is involved", AcceptanceOutcome.Open, []),
        new("J", "It installs and starts without complicated steps", AcceptanceOutcome.Open, []),
    ];

    /// <summary>Raised when a step is done.</summary>
    public event Action? Changed;

    public AcceptanceTimings Timings { get; init; } = new();

    public IReadOnlyList<AcceptanceResult> Results
    {
        get
        {
            lock (_lock)
            {
                return [.. _results];
            }
        }
    }

    private static TimeProvider Time => TimeProvider.System;

    private DesktopSession Session => bridge.Session ?? throw new TestStoppedException("The desktop is closed.");

    private string Serial => bridge.State.Phone?.Device.Serial ?? throw new TestStoppedException("The phone is gone.");

    /// <summary>
    /// Runs all steps. Needs a phone that is ready or on which a desktop is already open. The phone is back to normal afterwards,
    /// also when the test is cancelled.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await RunStepAsync("A", CheckConnectionAsync, cancellationToken).ConfigureAwait(false);
            await RunStepAsync("I", CheckSecurityAsync, cancellationToken).ConfigureAwait(false);
            if (await RunStepAsync("B", CheckDesktopAsync, cancellationToken).ConfigureAwait(false))
            {
                await RunStepAsync("C", CheckWindowsAsync, cancellationToken).ConfigureAwait(false);
                await RunStepAsync("D", CheckInputAsync, cancellationToken).ConfigureAwait(false);
                if (await RunStepAsync("E", CheckPanelOffAsync, cancellationToken).ConfigureAwait(false))
                {
                    await RunStepAsync("F", CheckPersistenceAsync, cancellationToken).ConfigureAwait(false);
                    await RunStepAsync("G", CheckPanelOnAsync, cancellationToken).ConfigureAwait(false);
                }

                await RunStepAsync("H", CheckCableAsync, cancellationToken).ConfigureAwait(false);
            }

            await RunStepAsync("J", CheckEaseAsync, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            guide.Tell("Closing the desktop", "The phone is being restored.");
            await bridge.StopDesktopAsync().ConfigureAwait(false);
        }
    }

    private async Task<bool> RunStepAsync(string id, Func<CancellationToken, Task<AcceptanceOutcome>> step, CancellationToken cancellationToken)
    {
        _evidence.Clear();
        AcceptanceOutcome outcome = AcceptanceOutcome.Open;
        try
        {
            outcome = await step(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            // Whatever it is belongs in the report, and the other steps can still find something out.
            Measured(e.Message);
            outcome = AcceptanceOutcome.Failed;
        }
        finally
        {
            lock (_lock)
            {
                _results = [.. _results.Select(r => r.Id == id ? r with { Outcome = outcome, Evidence = [.. _evidence] } : r)];
            }

            Changed?.Invoke();
        }

        return outcome == AcceptanceOutcome.Passed;
    }

    private Task<AcceptanceOutcome> CheckConnectionAsync(CancellationToken cancellationToken)
    {
        if (bridge.State.Phone is not { Details: { } details, Device: { } device })
        {
            throw new TestStoppedException("There is no phone that answers.");
        }

        string speed = device.NegotiatedSpeedMbps is { } mbps ? Invariant($", {mbps} Mbit/s") : "";
        Measured(Invariant($"{details.Model} ({details.DeviceCode}), Android {details.AndroidRelease}, API {details.FullApiLevel}, connection: {device.Connection}{speed}, debugging authorized"));
        if (details.IsEmulator)
        {
            Measured("This is an emulator and not a phone.");
            return Task.FromResult(AcceptanceOutcome.Open);
        }

        if (device.Connection != AdbConnectionType.Usb || details.ApiLevel < Compatibility.MinimumApiLevel)
        {
            return Task.FromResult(AcceptanceOutcome.Failed);
        }

        if (details.DeviceCode != Compatibility.PrimaryDevice)
        {
            Measured("This is another phone than the one this promise is about.");
            return Task.FromResult(AcceptanceOutcome.Open);
        }

        return Task.FromResult(AcceptanceOutcome.Passed);
    }

    private async Task<AcceptanceOutcome> CheckSecurityAsync(CancellationToken cancellationToken)
    {
        PhoneSecurity security = await shell.GetSecurityAsync(Serial, cancellationToken).ConfigureAwait(false);
        Measured(Invariant($"commands run as user {security.UserId} (0 would be root), verified boot: {Name(security.VerifiedBoot)}, bootloader locked: {Name(security.BootloaderLocked)}"));
        return security switch
        {
            { UserId: 0 } => AcceptanceOutcome.Failed,
            { VerifiedBoot: "green", BootloaderLocked: "1" } => AcceptanceOutcome.Passed,
            _ => AcceptanceOutcome.Open,
        };

        static string Name(string value) => value.Length > 0 ? value : "not reported";
    }

    private async Task<AcceptanceOutcome> CheckDesktopAsync(CancellationToken cancellationToken)
    {
        guide.Tell("Opening the desktop", "This takes a few seconds. If the phone is locked, unlock it.");
        bridge.StartDesktop();
        bool isOpen = await UntilAsync(() => Task.FromResult(bridge.State.Session is { Phase: SessionPhase.Running or SessionPhase.Ended }), Timings.Start, cancellationToken).ConfigureAwait(false);
        if (!isOpen || bridge.State.Session is not { Phase: SessionPhase.Running })
        {
            throw new TestStoppedException(bridge.State.Session?.Error?.Message ?? "The desktop did not open in time.");
        }

        (PhoneDisplay display, DisplayWindows windows) = await ReadDesktopAsync(cancellationToken).ConfigureAwait(false);
        Measured(Invariant($"Android's window manager lists display {display.Id} ({display.Type}, {display.Width}x{display.Height}, {display.Density} dpi), windowing mode {windows.DefaultWindowingMode}, desk {windows.DeskId}"));
        return windows.IsDesktop && await AskAsync("Look at the desktop window", "Do you see Android's desktop in it, with a taskbar at the bottom?", cancellationToken).ConfigureAwait(false)
            ? AcceptanceOutcome.Passed
            : AcceptanceOutcome.Failed;
    }

    private async Task<AcceptanceOutcome> CheckWindowsAsync(CancellationToken cancellationToken)
    {
        guide.Tell("Opening two apps", "Settings and Files open on the desktop.");
        int display = Session.State.Desktop?.Id ?? throw new TestStoppedException("The desktop is closed.");
        await shell.OpenSettingsAsync(Serial, display, cancellationToken).ConfigureAwait(false);
        await shell.OpenFilesAsync(Serial, display, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<AppWindow> before = [];
        bool areFloating = await UntilAsync(
            async () => (before = await ReadFloatingAsync(cancellationToken).ConfigureAwait(false)).Count >= 2,
            Timings.Reaction,
            cancellationToken).ConfigureAwait(false);
        Measured("floating windows: " + Describe(before));
        if (!areFloating)
        {
            return AcceptanceOutcome.Failed;
        }

        before = await ReadSettledAsync(cancellationToken).ConfigureAwait(false);
        Measured("at rest: " + Describe(before));
        for (int i = 0; i < Attempts; i++)
        {
            if (!await AskAsync(
                    "Move a window",
                    "Settings and Files are open. Take one of them by its title bar and drag it with the trackpad, so that both overlap.",
                    cancellationToken,
                    "Done",
                    "It does not work").ConfigureAwait(false))
            {
                return AcceptanceOutcome.Failed;
            }

            IReadOnlyList<AppWindow> after = await ReadFloatingAsync(cancellationToken).ConfigureAwait(false);
            if (FindMoved(before, after) is { } moved)
            {
                Measured(moved);
                return AcceptanceOutcome.Passed;
            }

            Measured("no window has moved");
        }

        return AcceptanceOutcome.Failed;
    }

    private async Task<AcceptanceOutcome> CheckInputAsync(CancellationToken cancellationToken)
    {
        for (int i = 0; i < Attempts; i++)
        {
            if (!await AskAsync(
                    "Type something",
                    $"Click into a text field on the desktop, for example the search in Settings, and type: {Word}",
                    cancellationToken,
                    "Done",
                    "It does not work").ConfigureAwait(false))
            {
                return AcceptanceOutcome.Failed;
            }

            int count = await shell.CountOnScreenAsync(Serial, Word, cancellationToken).ConfigureAwait(false);
            Measured(Invariant($"elements on the phone's displays that show “{Word}”: {count}"));
            if (count > 0)
            {
                return await AskAsync(
                    "Which keyboard and pointer?",
                    "Did you use the keyboard and the trackpad that are built into this laptop?",
                    cancellationToken).ConfigureAwait(false)
                    ? AcceptanceOutcome.Passed
                    : AcceptanceOutcome.Open;
            }
        }

        return AcceptanceOutcome.Failed;
    }

    private async Task<AcceptanceOutcome> CheckPanelOffAsync(CancellationToken cancellationToken)
    {
        guide.Tell("Switching the phone's screen off", "Look at the phone.");
        return await SwitchPanelAsync(DisplayPower.Off, cancellationToken).ConfigureAwait(false)
            && await AskAsync("Look at the phone", "Is its screen completely black?", cancellationToken).ConfigureAwait(false)
            ? AcceptanceOutcome.Passed
            : AcceptanceOutcome.Failed;
    }

    private async Task<AcceptanceOutcome> CheckPersistenceAsync(CancellationToken cancellationToken)
    {
        int? display = Session.State.Desktop?.Id;
        IReadOnlyList<AppWindow> before = await ReadSettledAsync(cancellationToken).ConfigureAwait(false);
        long start = Stopwatch.GetTimestamp();
        int samples = 0;
        int good = 0;
        string? moved = null;
        while (Stopwatch.GetElapsedTime(start) is var elapsed && elapsed < Timings.Dark)
        {
            guide.Tell(
                "The phone's screen stays off",
                Invariant($"Keep using the desktop: move a window, scroll, type. {Math.Ceiling((Timings.Dark - elapsed).TotalSeconds)} seconds left."));
            PhoneStatus status = await shell.GetStatusAsync(Serial, cancellationToken).ConfigureAwait(false);
            samples++;
            DisplayWindows? windows = display is { } id ? status.FindWindows(id) : null;
            if (status.Panel?.CommittedState == DisplayPower.Off && windows is { IsDesktop: true } && !status.IsAsleep && Session.State.Phase == SessionPhase.Running)
            {
                good++;
            }

            moved ??= windows is null ? null : FindMoved(before, windows.Windows);
            await Task.Delay(Timings.Sample, cancellationToken).ConfigureAwait(false);
        }

        Measured(Invariant($"in {good} of {samples} samples within {Timings.Dark.TotalSeconds:0} s the screen was off, the phone awake and the desktop open"));
        Measured(moved is null ? "no window was moved during this time" : $"while the screen was off, {moved}");
        return good == samples && await AskAsync("Look at the desktop", "Did it react to keyboard and trackpad all the time?", cancellationToken).ConfigureAwait(false)
            ? AcceptanceOutcome.Passed
            : AcceptanceOutcome.Failed;
    }

    private async Task<AcceptanceOutcome> CheckPanelOnAsync(CancellationToken cancellationToken)
    {
        guide.Tell("Switching the phone's screen on", "Look at the phone.");
        return await SwitchPanelAsync(DisplayPower.On, cancellationToken).ConfigureAwait(false)
            && await AskAsync("Look at the phone", "Is its screen on again, and does it react when you touch it?", cancellationToken).ConfigureAwait(false)
            ? AcceptanceOutcome.Passed
            : AcceptanceOutcome.Failed;
    }

    private async Task<AcceptanceOutcome> CheckCableAsync(CancellationToken cancellationToken)
    {
        // With the screen off there is something to restore.
        await SwitchPanelAsync(DisplayPower.Off, cancellationToken).ConfigureAwait(false);
        DesktopSession session = Session;
        int reconnections = session.State.Reconnections;
        IReadOnlyList<AppWindow> before = await ReadFloatingAsync(cancellationToken).ConfigureAwait(false);
        guide.Tell("Pull the USB cable now", "Watch the phone's screen. It is off at the moment.");
        if (!await UntilAsync(() => Task.FromResult(session.State.Phase is SessionPhase.Reconnecting or SessionPhase.Ended), Timings.Cable, cancellationToken).ConfigureAwait(false))
        {
            Measured("the cable was not pulled");
            return AcceptanceOutcome.Open;
        }

        Measured("the connection is gone, the session is " + session.State.Phase);
        bool isRestored = await AskAsync(
            "Look at the phone",
            "Did its screen come on again by itself, and does the phone work as usual?",
            cancellationToken).ConfigureAwait(false);

        long start = Stopwatch.GetTimestamp();
        guide.Tell("Plug the cable in again", "The desktop opens again by itself.");
        if (await UntilAsync(
                () => Task.FromResult(session.State.Phase == SessionPhase.Ended || (session.State.Phase == SessionPhase.Running && session.State.Reconnections > reconnections)),
                Timings.Cable,
                cancellationToken).ConfigureAwait(false)
            && session.State.Phase == SessionPhase.Running)
        {
            Measured(Invariant($"the desktop was open again {Stopwatch.GetElapsedTime(start).TotalSeconds:0} s later"));
            Measured("windows before: " + Describe(before));
            Measured("windows now: " + Describe(await ReadSettledAsync(cancellationToken).ConfigureAwait(false)));
        }
        else
        {
            Measured("the desktop did not open again");
        }

        await bridge.StopDesktopAsync().ConfigureAwait(false);
        if (bridge.State.Phone is { IsConnected: true } phone)
        {
            PhoneStatus status = new();
            isRestored &= await UntilAsync(
                async () => (status = await shell.GetStatusAsync(phone.Device.Serial, cancellationToken).ConfigureAwait(false)) is { Displays.Count: 1, Panel.CommittedState: DisplayPower.On },
                Timings.Reaction,
                cancellationToken).ConfigureAwait(false);
            Measured(Invariant($"after closing the desktop: screen {status.Panel?.CommittedState}, displays: {status.Displays.Count}"));
        }

        return isRestored ? AcceptanceOutcome.Passed : AcceptanceOutcome.Failed;
    }

    private async Task<AcceptanceOutcome> CheckEaseAsync(CancellationToken cancellationToken) =>
        await AskAsync(
            "Installing and starting",
            "Could you install PixelDesktopBridge and open the desktop without typing any commands?",
            cancellationToken).ConfigureAwait(false)
            ? AcceptanceOutcome.Passed
            : AcceptanceOutcome.Failed;

    private async Task<bool> SwitchPanelAsync(DisplayPower wanted, CancellationToken cancellationToken)
    {
        await Session.SetPanelAsync(wanted == DisplayPower.On, cancellationToken).ConfigureAwait(false);
        DisplayPower? state = null;
        bool hasFollowed = await UntilAsync(
            async () => (state = (await shell.GetStatusAsync(Serial, cancellationToken).ConfigureAwait(false)).Panel?.CommittedState) == wanted,
            Timings.Reaction,
            cancellationToken).ConfigureAwait(false);
        Measured($"Android reports the phone's screen as {state}");
        return hasFollowed;
    }

    private async Task<(PhoneDisplay Display, DisplayWindows Windows)> ReadDesktopAsync(CancellationToken cancellationToken)
    {
        PhoneStatus status = await shell.GetStatusAsync(Serial, cancellationToken).ConfigureAwait(false);
        return Session.State.Desktop is { } desktop && status.FindDisplay(desktop.Id) is { } display && status.FindWindows(desktop.Id) is { } windows
            ? (display, windows)
            : throw new TestStoppedException("Android does not list the desktop's display.");
    }

    private async Task<IReadOnlyList<AppWindow>> ReadFloatingAsync(CancellationToken cancellationToken) =>
        [.. (await ReadDesktopAsync(cancellationToken).ConfigureAwait(false)).Windows.Windows.Where(w => w.IsFreeform && w.DeskId is not null)];

    /// <summary>
    /// Android arranges new windows itself for a moment. Waits until that is over, so that it is not mistaken for something that the
    /// person has done.
    /// </summary>
    private async Task<IReadOnlyList<AppWindow>> ReadSettledAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<AppWindow> windows = await ReadFloatingAsync(cancellationToken).ConfigureAwait(false);
        await UntilAsync(
            async () =>
            {
                IReadOnlyList<AppWindow> earlier = windows;
                await Task.Delay(Timings.Settle, cancellationToken).ConfigureAwait(false);
                windows = await ReadFloatingAsync(cancellationToken).ConfigureAwait(false);
                return windows.SequenceEqual(earlier);
            },
            Timings.Reaction,
            cancellationToken).ConfigureAwait(false);
        return windows;
    }

    private async Task<bool> AskAsync(string title, string text, CancellationToken cancellationToken, string yes = "Yes", string no = "No")
    {
        bool answer = await guide.AskAsync(new AcceptanceQuestion(title, text, yes, no), cancellationToken).ConfigureAwait(false);
        _evidence.Add(string.Format(CultureInfo.InvariantCulture, _answered, Time.GetLocalNow(), text, answer ? yes : no));
        return answer;
    }

    private void Measured(string what) => _evidence.Add(string.Format(CultureInfo.InvariantCulture, _measured, Time.GetLocalNow(), what));

    private static async Task<bool> UntilAsync(Func<Task<bool>> condition, TimeSpan patience, CancellationToken cancellationToken)
    {
        long start = Stopwatch.GetTimestamp();
        while (!await condition().ConfigureAwait(false))
        {
            if (Stopwatch.GetElapsedTime(start) > patience)
            {
                return false;
            }

            await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private static string? FindMoved(IReadOnlyList<AppWindow> before, IReadOnlyList<AppWindow> after)
    {
        foreach (AppWindow now in after.Where(w => w.IsFreeform))
        {
            if (before.FirstOrDefault(w => w.TaskId == now.TaskId) is { } then && (then.Left, then.Top) != (now.Left, now.Top))
            {
                return Invariant($"{Name(now)} moved from {then.Left},{then.Top} to {now.Left},{now.Top}");
            }
        }

        return null;
    }

    private static string Describe(IReadOnlyList<AppWindow> windows) => windows.Count == 0
        ? "none"
        : string.Join(", ", windows.Select(w => Invariant($"{Name(w)} [{w.Left},{w.Top}][{w.Right},{w.Bottom}]")));

    /// <summary>The report may be shown to others. It names the two apps the test opens itself, and no other.</summary>
    private static string Name(AppWindow window) =>
        window.Package.EndsWith(".settings", StringComparison.Ordinal) || window.Package.EndsWith(".documentsui", StringComparison.Ordinal) ? window.Package : "another app";

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    /// <summary>A step cannot go on.</summary>
    private sealed class TestStoppedException(string message) : Exception(message);
}
