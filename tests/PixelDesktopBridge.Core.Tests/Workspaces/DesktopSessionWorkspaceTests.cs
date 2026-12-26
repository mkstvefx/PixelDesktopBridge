using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Tests.Session;
using PixelDesktopBridge.Core.Wallpapers;
using PixelDesktopBridge.Core.Workspaces;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Workspaces;

/// <summary>The phone keeps the desktop, and gives it back.</summary>
public class DesktopSessionWorkspaceTests : SessionTest
{
    private static readonly SavedWorkspace Yesterday = new()
    {
        Width = 1920,
        Height = 1080,
        Density = 160,
        Windows =
        [
            new SavedWindow("com.a.active", 11, SavedWindowState.Normal, 300, 200, 1100, 800) { IsActive = true },
            new SavedWindow("com.b.film", 12, SavedWindowState.Fullscreen, 0, 0, 1920, 1080),
            new SavedWindow("com.c.lowest", 13, SavedWindowState.Normal, 40, 50, 900, 700),
        ],
    };

    [Fact]
    public async Task Every_change_is_saved_on_the_phone_and_nothing_else_is()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        await Task.Delay(200, Token);
        Assert.Equal(0, Phone.Saves); // an empty desktop that has never had an app

        Phone.Open(51, "com.example.app");
        await UntilSavedAsync(w => w.Count == 1);
        Phone.Open(52, "com.example.other");
        await UntilSavedAsync(w => w is [{ Task: 52, IsActive: true }, { Task: 51, IsActive: false }]);
        Phone.Drag("com.example.app", 100, 30);
        await UntilSavedAsync(w => w.Any(x => x is { Task: 51, Left: 110, Top: 50, Right: 910, Bottom: 650 }));
        int saves = Phone.Saves;
        await Task.Delay(300, Token);

        Assert.Equal(saves, Phone.Saves);
        Assert.NotNull(session.State.WorkspaceSavedAt);
    }

    [Fact]
    public async Task The_last_change_is_saved_before_the_desktop_closes()
    {
        DesktopSession session = await StartAsync(timings: Fast with { Watch = TimeSpan.FromMinutes(1) });
        await UntilAsync(session, s => s.Desktop is not null && s.Phase == SessionPhase.Running);
        await Task.Delay(200, Token);
        Phone.Open(51, "com.example.app");

        await session.StopAsync();

        Assert.Equal("com.example.app", Assert.Single((await LoadAsync())!.Windows).Package);
        Assert.Contains("com.example.app", Phone.AppsOn(0)); // still running
    }

    [Fact]
    public async Task A_saved_desktop_is_built_up_again()
    {
        Phone.Recent.UnionWith([11, 12]);

        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        SessionState state = await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });

        Assert.Equal(["com.a.active", "com.b.film", "com.c.lowest"], Phone.AppsOn(2));
        Assert.Equal(
            ["place 2 13 com.c.lowest 5 40 50 900 700", "place 2 12 com.b.film 1 0 0 1920 1080", "place 2 11 com.a.active 5 300 200 1100 800"],
            Phone.Placed);
        Assert.Equal(
            [new RestoredApp("App com.c.lowest", RestoredHow.OpenedAnew), new RestoredApp("App com.b.film", RestoredHow.Kept), new RestoredApp("App com.a.active", RestoredHow.Kept)],
            state.Restored);
        await Task.Delay(200, Token);
        Assert.Contains(session.State.Windows, w => w is { Package: "com.b.film", IsFullscreen: true });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Minimized_apps_are_minimized_again(bool ignoresShortcut)
    {
        Phone.IgnoresShortcuts = ignoresShortcut;
        SavedWorkspace saved = Yesterday with { Windows = [Yesterday.Windows[0], Yesterday.Windows[2] with { State = SavedWindowState.Minimized }] };

        DesktopSession session = await StartAsync(Options with { Workspace = saved });
        await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 2 });
        await UntilSavedAsync(w => w is [{ Package: "com.a.active", State: SavedWindowState.Normal }, { Package: "com.c.lowest", State: SavedWindowState.Minimized }]);

        Assert.Equal(ignoresShortcut, Phone.Log.Any(l => l.StartsWith("input mouse", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(99, false)] // Then it stays where Android wants it, and nothing hangs.
    public async Task Windows_that_Android_puts_somewhere_else_are_put_back(int times, bool succeeds)
    {
        Phone.Recent.UnionWith([11, 13]);
        Phone.OwnPlaces = times;
        SavedWorkspace saved = Yesterday with { Windows = [Yesterday.Windows[0]] };

        DesktopSession session = await StartAsync(Options with { Workspace = saved });
        await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 1 });
        await UntilSavedAsync(w => w is [{ Task: 11 }]);

        SavedWindow now = (await LoadAsync())!.Windows[0];
        Assert.Equal(succeeds, now == saved.Windows[0]);
        Assert.InRange(Phone.Resized.Count(l => l == "resize 11 300 200 1100 800"), 1, 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // Then only the place is lost, and the rest of the desktop still comes back.
    public async Task A_window_that_reaches_over_the_edge_of_the_desktop_is_put_back(bool refuses)
    {
        Phone.Recent.UnionWith([11, 13]);
        Phone.OwnPlaces = 1;
        Phone.RefusesResize = refuses;
        SavedWorkspace saved = Yesterday with { Windows = [Yesterday.Windows[2] with { IsActive = true }, Yesterday.Windows[0] with { Left = -90, Right = 710, IsActive = false }] };

        DesktopSession session = await StartAsync(Options with { Workspace = saved });
        await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 2 });
        await UntilSavedAsync(w => w is [{ Task: 13 }, { Task: 11 }]);

        Assert.Equal(!refuses, (await LoadAsync())!.Windows[1] == saved.Windows[1]);
        Assert.Contains("resize 11 -90 200 710 800", Phone.Resized);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Windows_of_an_earlier_desktop_that_Android_brings_along_are_minimized(bool isEmpty)
    {
        SessionOptions options = isEmpty ? Options with { StartsEmpty = true } : Options with { Workspace = Yesterday };
        Phone.OnDesktop = () =>
        {
            Phone.Open(71, "com.old.one");
            Phone.Open(72, "com.old.two");
            Phone.Open(73, "com.a.active"); // an app of the saved desktop, but another window of it
        };

        DesktopSession session = await StartAsync(options);
        await UntilSavedAsync(w => w.Count == (isEmpty ? 3 : 6) && w.Count(x => x.State == SavedWindowState.Minimized) == 3);

        SavedWorkspace saved = (await LoadAsync())!;
        Assert.Equal([71, 72, 73], saved.Windows.Where(w => w.State == SavedWindowState.Minimized).Select(w => w.Task).Order());
        Assert.Equal(isEmpty ? [] : ["com.a.active", "com.b.film", "com.c.lowest"], saved.Windows.Where(w => w.State != SavedWindowState.Minimized).Select(w => w.Package));
        Assert.NotEqual(SessionPhase.Ended, session.State.Phase);
    }

    [Fact]
    public async Task A_window_that_was_minimized_by_mistake_is_opened_again_and_the_order_stays_the_same()
    {
        Phone.Recent.UnionWith([11, 12, 13]);
        Phone.MinimizesLate = true;

        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });
        await UntilSavedAsync(w => w.Count == 3 && w.All(x => x.State != SavedWindowState.Minimized));

        Assert.False(Phone.MinimizesLate);
        Assert.Equal(["com.a.active", "com.b.film", "com.c.lowest"], (await LoadAsync())!.Windows.Select(w => w.Package));
    }

    [Fact]
    public async Task No_window_is_opened_while_Android_is_still_busy_with_the_one_before()
    {
        Phone.Recent.UnionWith([11, 13]);
        Phone.OnDesktop = () => Phone.Open(71, "com.old.one");

        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });

        Assert.True(Phone.Placed.Count >= 3);
        Assert.Equal(0, Phone.PlacedTooEarly);
    }

    [Fact]
    public async Task A_window_that_the_app_itself_replaces_gets_the_place_all_the_same()
    {
        Phone.Replacing.UnionWith(["com.a.active", "com.c.lowest"]);

        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });
        await UntilSavedAsync(w => w is
        [
            { Package: "com.a.active", Left: 300, Top: 200, Right: 1100, Bottom: 800 },
            { Package: "com.b.film" },
            { Package: "com.c.lowest", Left: 40, Top: 50, Right: 900, Bottom: 700 },
        ]);
    }

    [Fact]
    public async Task An_app_that_replaces_its_window_is_minimized_all_the_same()
    {
        Phone.Replacing.Add("com.c.lowest");
        SavedWorkspace saved = Yesterday with { Windows = [Yesterday.Windows[0], Yesterday.Windows[2] with { State = SavedWindowState.Minimized }] };

        DesktopSession session = await StartAsync(Options with { Workspace = saved });
        await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 2 });

        await UntilSavedAsync(w => w is [{ Package: "com.a.active", State: SavedWindowState.Normal }, { Package: "com.c.lowest", State: SavedWindowState.Minimized }]);
    }

    [Fact]
    public async Task Windows_that_the_window_shell_does_not_know_leave_the_desktop_and_come_back()
    {
        Phone.Recent.UnionWith([12, 13]);
        Phone.Unheard.UnionWith([11, 71]);
        Phone.OnDesktop = () =>
        {
            Phone.Open(71, "com.old.one");
            Phone.Open(11, "com.a.active");
        };

        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        SessionState state = await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });

        Assert.All(state.Restored, r => Assert.Equal(RestoredHow.Kept, r.How));
        Assert.Empty(Phone.Unheard);
        Assert.Contains("com.old.one", Phone.AppsOn(0)); // off the desktop, and still running
        Assert.Contains("am start --display 0 -a android.intent.action.MAIN -c android.intent.category.HOME", Phone.Log);
        Assert.DoesNotContain(Phone.Log, l => l.EndsWith(" keyevent 3", StringComparison.Ordinal)); // Android would close an app that isn't responding
        await UntilSavedAsync(w => w is [{ Task: 11, Left: 300, Top: 200 }, { Task: 12 }, { Task: 13 }]);
    }

    [Fact]
    public async Task A_window_that_stays_unknown_to_the_window_shell_is_opened_anew()
    {
        Phone.Recent.UnionWith([12, 13]);
        Phone.Unheard.Add(11);
        Phone.StaysUnheard.Add("com.a.active");
        Phone.OnDesktop = () => Phone.Open(11, "com.a.active");

        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        SessionState state = await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });

        Assert.Equal([RestoredHow.Kept, RestoredHow.Kept, RestoredHow.OpenedAnew], state.Restored.Select(r => r.How));
        await UntilSavedAsync(w => w is [{ Package: "com.a.active", Task: not 11, Left: 300, Top: 200 }, { Task: 12 }, { Task: 13 }]);
    }

    [Fact]
    public async Task An_empty_desktop_opens_even_if_windows_of_an_earlier_one_cannot_be_minimized()
    {
        Phone.OnDesktop = () => Phone.Open(71, "com.old.one");
        Phone.RefusesWorkspaces = true;

        DesktopSession session = await StartAsync(Options with { StartsEmpty = true });
        await UntilSavedAsync(w => w is [{ Task: 71, State: SavedWindowState.Normal }]);

        Assert.Equal(SessionPhase.Running, session.State.Phase);
    }

    [Fact]
    public async Task An_app_with_a_single_window_that_is_there_already_counts_as_restored()
    {
        Phone.OnDesktop = () => Phone.Open(71, "com.a.active");
        Phone.SingleWindow.Add("com.a.active");

        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        SessionState state = await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });

        Assert.All(state.Restored, r => Assert.Equal(RestoredHow.OpenedAnew, r.How));
        await UntilAsync(session, s => s.Windows.Any(w => w is { TaskId: 71, Left: 300, Top: 200 }));
    }

    [Fact]
    public async Task An_app_whose_window_closes_at_once_is_opened_anew()
    {
        Phone.Recent.UnionWith([11, 12, 13]);
        Phone.Fleeting.Add("com.c.lowest");

        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        SessionState state = await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });

        Assert.Equal(RestoredHow.OpenedAnew, state.Restored[0].How);
        Assert.Equal(["com.a.active", "com.b.film", "com.c.lowest"], Phone.AppsOn(2));
    }

    [Fact]
    public async Task An_app_that_is_missing_is_reported_and_tried_again_the_next_time()
    {
        Phone.MissingApps.Add("com.b.film");

        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        SessionState state = await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });
        await UntilSavedAsync(w => w.Count == 3);

        Assert.Equal(new RestoredHow[] { RestoredHow.OpenedAnew, RestoredHow.Failed, RestoredHow.OpenedAnew }, state.Restored.Select(r => r.How));
        Assert.Equal(new SavedWindow("com.b.film", 12, SavedWindowState.Fullscreen, 0, 0, 1920, 1080) { IsWaiting = true }, (await LoadAsync())!.Windows[^1]);
    }

    [Fact]
    public async Task What_was_saved_stays_as_it_is_when_the_cable_is_pulled_while_it_is_restored()
    {
        await Workspaces.SaveAsync(FakePhone.Serial, Yesterday, cancellationToken: Token);
        var reached = new TaskCompletionSource();
        var goOn = new TaskCompletionSource();
        Phone.OnPlace = package =>
        {
            reached.TrySetResult();
            return package == "com.b.film" ? goOn.Task : Task.CompletedTask;
        };
        DesktopSession session = await StartAsync(Options with { Workspace = Yesterday });
        await reached.Task.WaitAsync(Token);
        await UntilAsync(session, s => s.Restored.Count == 1);

        await Phone.UnplugAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Reconnecting);
        goOn.SetResult();
        Assert.True(Yesterday.IsSameAs((await ReadFileAsync())!));

        Phone.OnPlace = null;
        await Phone.PlugInAsync();
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Restoring: null, Restored.Count: 3 });
        Assert.Equal(["com.a.active", "com.b.film", "com.c.lowest"], Phone.AppsOn(3));
    }

    [Fact]
    public async Task Apps_come_back_after_the_phone_was_restarted_during_a_session()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.app");
        await UntilSavedAsync(w => w.Count == 1);

        await Phone.UnplugAsync();
        Phone.Restart();
        await Phone.PlugInAsync();
        Phone.IsStarted = true;
        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Restored.Count: 1 });

        Assert.Equal(["com.example.app"], Phone.AppsOn(3));
    }

    [Fact]
    public async Task A_desktop_goes_on_when_the_phone_has_no_room_left()
    {
        Phone.IsFull = true;
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.app");

        await UntilAsync(session, s => s.IsWorkspaceUnsaved);
        Phone.IsFull = false;
        await UntilAsync(session, s => s is { IsWorkspaceUnsaved: false, WorkspaceSavedAt: not null });
    }

    [Fact]
    public async Task The_wallpaper_is_kept_with_it_and_comes_back_on_another_computer()
    {
        Wallpaper.Choose(FakePhone.FileOf(3));
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        Phone.Open(51, "com.example.app");
        await UntilSavedAsync(w => w.Count == 1);
        Wallpaper.Choose(FakePhone.FileOf(4));
        await UntilAsync(async () => (await ReadFileAsync())?.Wallpaper == WallpaperStore.ChecksumOf(FakePhone.FileOf(4)));
        await session.StopAsync();
        SavedWorkspace saved = (await LoadAsync())!;
        Assert.Equal(FakePhone.FileOf(4), Phone.Files[$"default/wallpaper-{saved.Wallpaper}.jpg"]);

        ForgetWallpaper(); // a computer on which nobody has ever chosen one
        await StartAsync(Options with { Workspace = saved });
        await UntilAsync(() => Phone.DesktopPicture?.SequenceEqual(FakePhone.FileOf(4)) == true);

        Assert.Equal(FakePhone.FileOf(4), Wallpaper.Read());
        Assert.Equal("the phone's own", Phone.Wallpaper);
    }

    [Fact]
    public async Task A_wallpaper_that_was_chosen_later_on_this_computer_counts()
    {
        string old = await Workspaces.SaveWallpaperAsync(FakePhone.Serial, FakePhone.FileOf(3), cancellationToken: Token);
        SavedWorkspace saved = Yesterday with { Wallpaper = old, SavedAt = DateTimeOffset.Now.AddDays(-1) };
        await Workspaces.SaveAsync(FakePhone.Serial, saved, cancellationToken: Token);
        Wallpaper.Choose(FakePhone.FileOf(5));

        DesktopSession session = await StartAsync(Options with { Workspace = saved });
        await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });
        await UntilAsync(async () => (await ReadFileAsync())?.Wallpaper == WallpaperStore.ChecksumOf(FakePhone.FileOf(5)));

        Assert.True(Phone.DesktopPicture!.SequenceEqual(FakePhone.FileOf(5)));
        Assert.Contains($"default/wallpaper-{old}.jpg", Phone.Files.Keys); // the one before still needs it
    }

    [Fact]
    public async Task A_wallpaper_that_is_missing_on_the_phone_does_no_harm()
    {
        Wallpaper.Choose(FakePhone.FileOf(5));
        SavedWorkspace saved = Yesterday with { Wallpaper = new string('a', 64), SavedAt = DateTimeOffset.Now.AddDays(1) };

        await StartAsync(Options with { Workspace = saved });

        await UntilAsync(() => Phone.DesktopPicture?.SequenceEqual(FakePhone.FileOf(5)) == true);
    }

    [Fact]
    public async Task A_desktop_of_another_size_gets_the_same_arrangement()
    {
        SessionOptions options = Options with { Workspace = Yesterday, Client = Options.Client with { Width = 960, Height = 540 } };

        DesktopSession session = await StartAsync(options);
        await UntilAsync(session, s => s is { Restoring: null, Restored.Count: 3 });

        Assert.Contains("place 2 11 com.a.active 5 150 100 550 400", Phone.Placed);
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        while (!await condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private Task<SavedWorkspace?> LoadAsync() => Workspaces.LoadAsync(FakePhone.Serial, cancellationToken: Token);

    private Task<SavedWorkspace?> ReadFileAsync() => Task.FromResult(Phone.Files.TryGetValue("default/session.json", out byte[]? json) ? SavedWorkspace.Parse(json) : null);

    private async Task UntilSavedAsync(Func<IReadOnlyList<SavedWindow>, bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        while (await ReadFileAsync() is not { } saved || !condition(saved.Windows))
        {
            await Task.Delay(10, timeout.Token);
        }
    }
}
