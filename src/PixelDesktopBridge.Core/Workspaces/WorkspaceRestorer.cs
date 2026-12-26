using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Wallpapers;

namespace PixelDesktopBridge.Core.Workspaces;

public enum RestoredHow
{
    /// <summary>Android still knew the app's window, and the app got the state back that it had saved with Android.</summary>
    Kept,

    /// <summary>The app had to be opened anew. It may not show what was open in it.</summary>
    OpenedAnew,

    /// <summary>The app is not on the desktop.</summary>
    Failed,
}

/// <param name="App">Its name as the phone shows it.</param>
/// <param name="How">What became of it.</param>
/// <param name="Reason">Why it is not there, for the log.</param>
public sealed record RestoredApp(string App, RestoredHow How, string? Reason = null);

/// <summary>Builds a saved workspace up again: opens its apps in its windows, in the order in which they lay on top of each other.</summary>
internal sealed partial class WorkspaceRestorer(SessionServices services, string serial, ILogger logger)
{
    private const int PhoneScreen = 0;
    private const int Fullscreen = 1;
    private const int Freeform = 5;

    /// <summary>How often a window is told its place before the one that Android insists on is accepted.</summary>
    private const int Corrections = 3;

    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The program on the phone gives up earlier than this.</summary>
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The windows that belong to the desktop, by Android's numbers for them, from the lowest to the topmost.</summary>
    private readonly OrderedDictionary<int, SavedWindow> _placed = [];

    /// <summary>The windows that were there before anything was restored.</summary>
    private readonly HashSet<int> _earlier = [];

    /// <param name="workspace">What to restore.</param>
    /// <param name="display">The desktop's display.</param>
    /// <param name="onApp">Told about every app as soon as it is clear what became of it.</param>
    /// <param name="alive">Ends when the desktop is closed or the phone is gone. Then the saved workspace is as it was.</param>
    /// <returns>The windows that could not be brought back.</returns>
    public async Task<IReadOnlyList<SavedWindow>> RestoreAsync(SavedWorkspace workspace, int display, Action<RestoredApp> onApp, CancellationToken alive)
    {
        var failed = new List<SavedWindow>();
        PhoneDisplay desktop = await GetDesktopAsync(display, alive).ConfigureAwait(false);
        await using PhoneHelper helper = await StartHelperAsync(alive).ConfigureAwait(false);
        await FreeAsync(helper, display, alive).ConfigureAwait(false);
        _earlier.UnionWith((await GetWindowsAsync(display, alive).ConfigureAwait(false)).Select(w => w.TaskId));
        AppWindow[] strangers = await FindStrangersAsync(workspace.Windows, display, alive).ConfigureAwait(false);

        // First of all: a shortcut or a click that comes too late for one of them can then not meet a window that has its place already.
        await MinimizeAsync(helper, strangers, desktop, alive).ConfigureAwait(false);

        // From the lowest to the topmost, so that they end up in the same order and the last one is the active one.
        foreach (SavedWindow saved in workspace.Windows.Reverse())
        {
            SavedWindow window = workspace.Fit(saved, desktop);
            RestoredApp app = await PlaceAsync(helper, window, display, alive).ConfigureAwait(false);
            if (app.How != RestoredHow.Failed && window.State == SavedWindowState.Minimized)
            {
                await CorrectAsync(helper, display, alive).ConfigureAwait(false);
                if (_placed.FirstOrDefault(p => p.Value == window).Key is var task && !await MinimizeAsync(helper, task, desktop, alive).ConfigureAwait(false))
                {
                    LogNotMinimized(window.Package);
                }
            }

            LogApp(window.Package, app.How, app.Reason);
            onApp(app);
            if (app.How == RestoredHow.Failed)
            {
                failed.Insert(0, saved with { IsActive = false, IsWaiting = true });
            }
        }

        await SettleAsync(helper, alive).ConfigureAwait(false);
        await MinimizeAgainAsync(helper, desktop, alive).ConfigureAwait(false);
        await ReopenAsync(helper, display, alive).ConfigureAwait(false);
        await CorrectAsync(helper, display, alive).ConfigureAwait(false);
        return failed;
    }

    /// <summary>Minimizes windows that should be minimized and are not, for example because the app opened its window once more.</summary>
    private async Task MinimizeAgainAsync(PhoneHelper helper, PhoneDisplay desktop, CancellationToken alive)
    {
        IReadOnlyList<AppWindow> windows = await GetWindowsAsync(desktop.Id, alive).ConfigureAwait(false);
        FollowReplaced(windows);
        foreach (AppWindow window in windows.Where(w => !w.IsMinimized && _placed.TryGetValue(w.TaskId, out SavedWindow? saved) && saved.State == SavedWindowState.Minimized))
        {
            await MinimizeAsync(helper, window.TaskId, desktop, alive).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// After a restart of the phone, Android 17 puts windows of earlier desktops onto the new one, and its window shell sometimes never hears of
    /// them. Those are not drawn, or can be neither moved nor minimized. Once they have left the desktop, the shell takes notice of them again.
    /// </summary>
    private async Task FreeAsync(PhoneHelper helper, int display, CancellationToken alive)
    {
        await SettleAsync(helper, alive).ConfigureAwait(false);
        AppWindow[] unknown = await FindUnknownAsync(null, display, alive).ConfigureAwait(false);
        foreach (AppWindow window in unknown)
        {
            LogUnknown(window.Package);
            try
            {
                await helper.AskAsync(
                    string.Create(CultureInfo.InvariantCulture, $"place {PhoneScreen} {window.TaskId} {window.Package} {Fullscreen} 0 0 0 0"), OpenTimeout, null, alive).ConfigureAwait(false);
            }
            catch (AdbException e) when (e.Failure == AdbFailure.Rejected)
            {
                LogStays(window.Package, e.Message);
            }

            await SettleAsync(helper, alive).ConfigureAwait(false);
        }

        if (unknown.Length > 0)
        {
            await services.Shell.GoHomeAsync(serial, alive).ConfigureAwait(false);
        }
    }

    /// <summary>The windows on the desktop, or the one with this number, that Android's window shell does not know even after a while.</summary>
    private async Task<AppWindow[]> FindUnknownAsync(int? task, int display, CancellationToken alive)
    {
        long since = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            AppWindow[] windows =
                [.. (await GetWindowsAsync(display, alive).ConfigureAwait(false)).Where(w => w is { IsFreeform: true, IsMinimized: false, IsLost: false } && (task ?? w.TaskId) == w.TaskId)];
            if (windows.Length == 0 || await services.Shell.GetDeskTasksAsync(serial, alive).ConfigureAwait(false) is not { } known)
            {
                return [];
            }

            windows = [.. windows.Where(w => !known.Contains(w.TaskId))];
            if (windows.Length == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(since) >= services.Timings.Move)
            {
                return windows;
            }

            await Task.Delay(services.Timings.Wait / 2, alive).ConfigureAwait(false);
        }
    }

    /// <summary>Opens windows once more that were minimized by mistake, and those above them, so that the order stays the same.</summary>
    private async Task ReopenAsync(PhoneHelper helper, int display, CancellationToken alive)
    {
        HashSet<int> minimized = [.. (await GetWindowsAsync(display, alive).ConfigureAwait(false)).Where(w => w.IsMinimized).Select(w => w.TaskId)];
        foreach ((int task, SavedWindow window) in _placed.Where(p => p.Value.State != SavedWindowState.Minimized).SkipWhile(p => !minimized.Contains(p.Key)).ToArray())
        {
            LogReopened(window.Package);
            await PlaceAsync(helper, window with { Task = task }, display, alive).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// For a desktop that is to be empty: minimizes what Android has put onto it by itself. After a restart of the phone these are windows of earlier
    /// desktops. They may hold something that somebody still needs, so none is closed.
    /// </summary>
    public async Task TidyAsync(int display, CancellationToken alive)
    {
        AppWindow[] strangers = await FindStrangersAsync([], display, alive).ConfigureAwait(false);
        if (strangers.Length > 0)
        {
            await using PhoneHelper helper = await StartHelperAsync(alive).ConfigureAwait(false);
            await FreeAsync(helper, display, alive).ConfigureAwait(false);
            strangers = await FindStrangersAsync([], display, alive).ConfigureAwait(false);
            await MinimizeAsync(helper, strangers, await GetDesktopAsync(display, alive).ConfigureAwait(false), alive).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until Android has finished opening, moving and closing windows. Android 17 can leave windows invisible for good if it is asked for the
    /// next one while it is still busy, which takes many seconds after a restart of the phone.
    /// </summary>
    private async Task SettleAsync(PhoneHelper helper, CancellationToken alive)
    {
        try
        {
            if (await helper.AskAsync("settle", SettleTimeout, null, alive).ConfigureAwait(false) != "ok settled")
            {
                LogNotSettled();
            }
        }
        catch (AdbException e) when (e.Failure == AdbFailure.Rejected)
        {
            LogCannotSettle(e.Message);
        }
    }

    private Task<PhoneHelper> StartHelperAsync(CancellationToken alive) =>
        PhoneHelper.StartAsync(services.Adb, serial, services.Installation.ServerPath, "Workspace", null, alive);

    private async Task<AppWindow[]> FindStrangersAsync(IReadOnlyList<SavedWindow> belonging, int display, CancellationToken alive) =>
        [.. (await GetWindowsAsync(display, alive).ConfigureAwait(false)).Where(w => w is { IsMinimized: false, IsFreeform: true } && belonging.All(b => b.Task != w.TaskId))];

    private async Task MinimizeAsync(PhoneHelper helper, IEnumerable<AppWindow> strangers, PhoneDisplay desktop, CancellationToken alive)
    {
        foreach (AppWindow stranger in strangers)
        {
            LogStranger(stranger.Package);
            if (!await MinimizeAsync(helper, stranger.TaskId, desktop, alive).ConfigureAwait(false))
            {
                LogNotMinimized(stranger.Package);
            }
        }
    }

    private async Task<PhoneDisplay> GetDesktopAsync(int display, CancellationToken alive) =>
        (await services.Shell.GetStatusAsync(serial, alive).ConfigureAwait(false)).FindDisplay(display) is { Width: > 0, Height: > 0, Density: > 0 } desktop
            ? desktop
            : throw new AdbException(AdbFailure.Rejected, "The desktop is not there.");

    /// <summary>
    /// Android sometimes gives a window that it brings back a place of its own, and that only a moment after the window is there. So this looks at
    /// all of them until everyone is where it was.
    /// </summary>
    private async Task CorrectAsync(PhoneHelper helper, int display, CancellationToken alive)
    {
        for (int round = 0; ; round++)
        {
            await Task.Delay(services.Timings.Wait / 2, alive).ConfigureAwait(false);
            IReadOnlyList<AppWindow> windows = await GetWindowsAsync(display, alive).ConfigureAwait(false);
            bool isRight = FollowReplaced(windows);
            foreach (AppWindow window in windows)
            {
                if (window is not { IsFreeform: true, IsMinimized: false } || !_placed.TryGetValue(window.TaskId, out SavedWindow? wanted) || wanted.State == SavedWindowState.Fullscreen
                    || (window.Left, window.Top, window.Right, window.Bottom) == (wanted.Left, wanted.Top, wanted.Right, wanted.Bottom))
                {
                    continue;
                }

                isRight = false;
                LogElsewhere(wanted.Package, $"{window.Left},{window.Top},{window.Right},{window.Bottom}", $"{wanted.Left},{wanted.Top},{wanted.Right},{wanted.Bottom}");
                if (round < Corrections)
                {
                    try
                    {
                        await helper.AskAsync(
                            string.Create(CultureInfo.InvariantCulture, $"resize {window.TaskId} {wanted.Left} {wanted.Top} {wanted.Right} {wanted.Bottom}"),
                            OpenTimeout,
                            null,
                            alive).ConfigureAwait(false);
                    }
                    catch (AdbException e) when (e.Failure == AdbFailure.Rejected)
                    {
                        LogNotMoved(wanted.Package, e.Message);
                    }
                }
            }

            if (isRight || round == Corrections)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Some apps open a window only to replace it at once by another one, which Android puts wherever it likes. The other one is the one that counts.
    /// </summary>
    /// <returns>Whether every window that was placed is there.</returns>
    private bool FollowReplaced(IReadOnlyList<AppWindow> windows)
    {
        bool isComplete = true;
        for (int i = 0; i < _placed.Count; i++)
        {
            (int task, SavedWindow saved) = _placed.GetAt(i);
            if (windows.Any(w => w.TaskId == task))
            {
                continue;
            }

            if (windows.Where(w => w.Package == saved.Package && !_earlier.Contains(w.TaskId) && !_placed.ContainsKey(w.TaskId)).MinBy(w => w.TaskId) is { } other)
            {
                _placed.SetAt(i, other.TaskId, saved);
            }
            else
            {
                isComplete = false;
            }
        }

        return isComplete;
    }

    private async Task<RestoredApp> PlaceAsync(PhoneHelper helper, SavedWindow window, int display, CancellationToken alive)
    {
        string name = window.Package;
        string reason = "it did not appear on the desktop";

        // Some apps leave behind a window that Android opens and that closes at once. Those are opened like from the list of apps.
        foreach (int task in window.Task > 0 ? new[] { window.Task, 0 } : [0])
        {
            await SettleAsync(helper, alive).ConfigureAwait(false);
            HashSet<int> before = [.. (await GetWindowsAsync(display, alive).ConfigureAwait(false)).Select(w => w.TaskId)];
            string answer;
            try
            {
                int mode = window.State == SavedWindowState.Fullscreen ? Fullscreen : Freeform;
                answer = await helper.AskAsync(
                    string.Create(CultureInfo.InvariantCulture, $"place {display} {task} {window.Package} {mode} {window.Left} {window.Top} {window.Right} {window.Bottom}"),
                    OpenTimeout,
                    line => name = ReadName(line) ?? name,
                    alive).ConfigureAwait(false);
            }
            catch (AdbException e) when (e.Failure == AdbFailure.Rejected)
            {
                return new RestoredApp(name, RestoredHow.Failed, e.Message);
            }

            bool isKept = answer == "ok kept";
            if (await FindAsync(window, isKept ? task : null, before, display, alive).ConfigureAwait(false) is { } shown)
            {
                _placed[shown.TaskId] = window;
                await SettleAsync(helper, alive).ConfigureAwait(false);
                if (isKept && (await FindUnknownAsync(task, display, alive).ConfigureAwait(false)).Length > 0)
                {
                    // Nobody could see or use this window. What the app has stored stays, and it is reported as opened anew.
                    LogUseless(window.Package);
                    await helper.AskAsync(string.Create(CultureInfo.InvariantCulture, $"close {task} {window.Package}"), OpenTimeout, null, alive).ConfigureAwait(false);
                    _placed.Remove(task);
                    continue;
                }

                await WaitForReplacedAsync(display, alive).ConfigureAwait(false);
                return new RestoredApp(name, isKept ? RestoredHow.Kept : RestoredHow.OpenedAnew);
            }

            if (!isKept)
            {
                break;
            }
        }

        return new RestoredApp(name, RestoredHow.Failed, reason);
    }

    private async Task WaitForReplacedAsync(int display, CancellationToken alive)
    {
        long since = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!FollowReplaced(await GetWindowsAsync(display, alive).ConfigureAwait(false)) && System.Diagnostics.Stopwatch.GetElapsedTime(since) < services.Timings.Move)
        {
            await Task.Delay(services.Timings.Wait / 4, alive).ConfigureAwait(false);
        }
    }

    /// <summary>What Android answers says little about whether there is a window, so this looks.</summary>
    private async Task<AppWindow?> FindAsync(SavedWindow window, int? task, HashSet<int> before, int display, CancellationToken alive)
    {
        long since = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            IReadOnlyList<AppWindow> windows = await GetWindowsAsync(display, alive).ConfigureAwait(false);
            AppWindow? shown = windows.FirstOrDefault(w => task is { } known ? w.TaskId == known : w.Package == window.Package && !before.Contains(w.TaskId));

            // An app that has only one window brings the one to the front that was there already.
            if (task is null && shown is null && windows is [{ IsMinimized: false } top, ..] && top.Package == window.Package && !_placed.ContainsKey(top.TaskId))
            {
                shown = top;
            }

            if (shown is not null)
            {
                return shown;
            }

            if (System.Diagnostics.Stopwatch.GetElapsedTime(since) >= services.Timings.Move)
            {
                return null;
            }

            await Task.Delay(services.Timings.Wait / 4, alive).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Android has no command for this, so it is done as a person would do it: with Android's own shortcut, and if that does nothing with a click
    /// on the button. Both are for the topmost window, so another one is brought to the front first.
    /// </summary>
    /// <returns>Whether it is minimized, or gone.</returns>
    private async Task<bool> MinimizeAsync(PhoneHelper helper, int task, PhoneDisplay desktop, CancellationToken alive)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            await SettleAsync(helper, alive).ConfigureAwait(false);
            if (await FindOpenAsync().ConfigureAwait(false) is not { } window)
            {
                return true;
            }

            if (!window.IsTopmost)
            {
                AppWindow w = window.Window;
                try
                {
                    await helper.AskAsync(
                        string.Create(CultureInfo.InvariantCulture, $"place {desktop.Id} {task} {w.Package} {Freeform} {w.Left} {w.Top} {w.Right} {w.Bottom}"),
                        OpenTimeout,
                        null,
                        alive).ConfigureAwait(false);
                }
                catch (AdbException e) when (e.Failure == AdbFailure.Rejected)
                {
                    return false;
                }

                if (!await WaitAsync(now => now is null or { IsTopmost: true }).ConfigureAwait(false))
                {
                    continue;
                }
            }

            await (attempt % 2 == 0
                ? services.Shell.PressMinimizeAsync(serial, desktop.Id, alive)
                : services.Shell.ClickAsync(serial, desktop.Id, window.Window.Right - Units(146), window.Window.Top + Units(22), alive)).ConfigureAwait(false);
            if (await WaitAsync(now => now is null).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;

        int Units(int units) => units * desktop.Density / 160;

        async Task<bool> WaitAsync(Func<(AppWindow Window, bool IsTopmost)?, bool> condition)
        {
            long since = System.Diagnostics.Stopwatch.GetTimestamp();
            do
            {
                await Task.Delay(services.Timings.Wait / 4, alive).ConfigureAwait(false);
                if (condition(await FindOpenAsync().ConfigureAwait(false)))
                {
                    return true;
                }
            }
            while (System.Diagnostics.Stopwatch.GetElapsedTime(since) < services.Timings.Move);
            return false;
        }

        // The window as long as it is not minimized.
        async Task<(AppWindow Window, bool IsTopmost)?> FindOpenAsync()
        {
            AppWindow[] open = [.. (await GetWindowsAsync(desktop.Id, alive).ConfigureAwait(false)).Where(w => !w.IsMinimized)];
            int place = Array.FindIndex(open, w => w.TaskId == task);
            return place < 0 ? null : (open[place], place == 0);
        }
    }

    private async Task<IReadOnlyList<AppWindow>> GetWindowsAsync(int display, CancellationToken alive) =>
        (await services.Shell.GetStatusAsync(serial, alive).ConfigureAwait(false)).FindWindows(display)?.Windows ?? [];

    private static string? ReadName(string line)
    {
        const string Prefix = "name ";
        byte[] data = new byte[line.Length];
        return line.StartsWith(Prefix, StringComparison.Ordinal) && Convert.TryFromBase64String(line[Prefix.Length..], data, out int length) && length > 0
            ? Encoding.UTF8.GetString(data, 0, length)
            : null;
    }

    [LoggerMessage(LogLevel.Warning, "Android did not minimize {Package}. Its window stays open.")]
    private partial void LogNotMinimized(string package);

    [LoggerMessage(LogLevel.Information, "Android's window shell does not know the window of {Package}. Taking it off the desktop.")]
    private partial void LogUnknown(string package);

    [LoggerMessage(LogLevel.Warning, "The window of {Package} did not leave the desktop: {Reason}")]
    private partial void LogStays(string package, string reason);

    [LoggerMessage(LogLevel.Warning, "Android's window shell still does not know the window of {Package}. Opening the app anew.")]
    private partial void LogUseless(string package);

    [LoggerMessage(LogLevel.Information, "Android is still moving windows. Going on without waiting any longer.")]
    private partial void LogNotSettled();

    [LoggerMessage(LogLevel.Information, "Cannot wait until Android has finished moving windows: {Reason}")]
    private partial void LogCannotSettle(string reason);

    [LoggerMessage(LogLevel.Information, "Opening {Package} once more, so that every window is where it was.")]
    private partial void LogReopened(string package);

    [LoggerMessage(LogLevel.Information, "Android has put {Package} onto the desktop, which does not belong to it. Minimizing it.")]
    private partial void LogStranger(string package);

    [LoggerMessage(LogLevel.Information, "{Package} is at {Place} and not at {Wanted}.")]
    private partial void LogElsewhere(string package, string place, string wanted);

    [LoggerMessage(LogLevel.Warning, "Android did not put {Package} into its place: {Reason}")]
    private partial void LogNotMoved(string package, string reason);

    [LoggerMessage(LogLevel.Information, "Restoring {Package}: {How} {Reason}")]
    private partial void LogApp(string package, RestoredHow how, string? reason);
}
