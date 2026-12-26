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
    private const int Fullscreen = 1;
    private const int Freeform = 5;

    /// <summary>How often a window is told its place before the one that Android insists on is accepted.</summary>
    private const int Corrections = 3;

    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The windows that belong to the desktop, by Android's numbers for them, from the lowest to the topmost.</summary>
    private readonly OrderedDictionary<int, SavedWindow> _placed = [];

    /// <param name="workspace">What to restore.</param>
    /// <param name="display">The desktop's display.</param>
    /// <param name="onApp">Told about every app as soon as it is clear what became of it.</param>
    /// <param name="alive">Ends when the desktop is closed or the phone is gone. Then the saved workspace is as it was.</param>
    /// <returns>The windows that could not be brought back.</returns>
    public async Task<IReadOnlyList<SavedWindow>> RestoreAsync(SavedWorkspace workspace, int display, Action<RestoredApp> onApp, CancellationToken alive)
    {
        var failed = new List<SavedWindow>();
        PhoneDisplay desktop = await GetDesktopAsync(display, alive).ConfigureAwait(false);
        AppWindow[] strangers = await FindStrangersAsync(workspace.Windows, display, alive).ConfigureAwait(false);
        await using PhoneHelper helper = await StartHelperAsync(alive).ConfigureAwait(false);

        // First of all: a shortcut or a click that comes too late for one of them can then not meet a window that has its place already.
        await MinimizeAsync(helper, strangers, desktop, alive).ConfigureAwait(false);

        // From the lowest to the topmost, so that they end up in the same order and the last one is the active one.
        foreach (SavedWindow saved in workspace.Windows.Reverse())
        {
            SavedWindow window = workspace.Fit(saved, desktop);
            RestoredApp app = await PlaceAsync(helper, window, display, alive).ConfigureAwait(false);
            if (app.How != RestoredHow.Failed && window.State == SavedWindowState.Minimized)
            {
                await CorrectAsync(display, alive).ConfigureAwait(false);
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

        await ReopenAsync(helper, display, alive).ConfigureAwait(false);
        await CorrectAsync(display, alive).ConfigureAwait(false);
        return failed;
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
            await MinimizeAsync(helper, strangers, await GetDesktopAsync(display, alive).ConfigureAwait(false), alive).ConfigureAwait(false);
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
    private async Task CorrectAsync(int display, CancellationToken alive)
    {
        for (int round = 0; ; round++)
        {
            await Task.Delay(services.Timings.Wait / 2, alive).ConfigureAwait(false);
            bool isRight = true;
            foreach (AppWindow window in await GetWindowsAsync(display, alive).ConfigureAwait(false))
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
                    await services.Shell.ResizeAsync(serial, window.TaskId, wanted.Left, wanted.Top, wanted.Right, wanted.Bottom, alive).ConfigureAwait(false);
                }
            }

            if (isRight || round == Corrections)
            {
                return;
            }
        }
    }

    private async Task<RestoredApp> PlaceAsync(PhoneHelper helper, SavedWindow window, int display, CancellationToken alive)
    {
        string name = window.Package;
        string reason = "it did not appear on the desktop";

        // Some apps leave behind a window that Android opens and that closes at once. Those are opened like from the list of apps.
        foreach (int task in window.Task > 0 ? new[] { window.Task, 0 } : [0])
        {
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
                return new RestoredApp(name, isKept ? RestoredHow.Kept : RestoredHow.OpenedAnew);
            }

            if (!isKept)
            {
                break;
            }
        }

        return new RestoredApp(name, RestoredHow.Failed, reason);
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

    [LoggerMessage(LogLevel.Information, "Opening {Package} once more, so that every window is where it was.")]
    private partial void LogReopened(string package);

    [LoggerMessage(LogLevel.Information, "Android has put {Package} onto the desktop, which does not belong to it. Minimizing it.")]
    private partial void LogStranger(string package);

    [LoggerMessage(LogLevel.Information, "{Package} is at {Place} and not at {Wanted}.")]
    private partial void LogElsewhere(string package, string place, string wanted);

    [LoggerMessage(LogLevel.Information, "Restoring {Package}: {How} {Reason}")]
    private partial void LogApp(string package, RestoredHow how, string? reason);
}
