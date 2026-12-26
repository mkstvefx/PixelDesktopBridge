using System.Text;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Workspaces;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Workspaces;

public class SavedWorkspaceTests
{
    private static readonly PhoneDisplay Desktop = new() { Id = 5, Name = "x", Type = "VIRTUAL", Width = 1920, Height = 1080, Density = 160 };

    [Fact]
    public void Everything_that_makes_up_a_desktop_is_captured()
    {
        SavedWorkspace saved = Capture(
            Window(1, "com.a.maximized", 0, 40, 1920, 1020),
            Window(2, "com.b.minimized", 100, 100, 900, 700) with { DeskId = null, IsMinimized = true },
            Window(3, "com.c.window", 300, 200, 1100, 800),
            Window(4, "com.d.film", 0, 0, 1920, 1080) with { WindowingMode = "fullscreen" });

        Assert.Equal((1920, 1080, 160), (saved.Width, saved.Height, saved.Density));
        Assert.Equal(
            [
                new SavedWindow("com.a.maximized", 1, SavedWindowState.Maximized, 0, 40, 1920, 1020) { IsActive = true },
                new SavedWindow("com.c.window", 3, SavedWindowState.Normal, 300, 200, 1100, 800),
                new SavedWindow("com.d.film", 4, SavedWindowState.Fullscreen, 0, 0, 1920, 1080),
                new SavedWindow("com.b.minimized", 2, SavedWindowState.Minimized, 100, 100, 900, 700),
            ],
            saved.Windows);
    }

    [Fact]
    public void No_window_is_active_when_all_are_minimized() =>
        Assert.False(Assert.Single(Capture(Window(1, "com.a.b", 1, 2, 3, 4) with { IsMinimized = true }).Windows).IsActive);

    [Fact]
    public void The_small_picture_of_a_video_is_left_out() =>
        Assert.Empty(Capture(Window(1, "com.a.b", 1, 2, 300, 200) with { WindowingMode = "pinned" }).Windows);

    [Fact]
    public void It_is_the_same_after_saving_and_reading()
    {
        SavedWorkspace saved = Capture(Window(1, "com.a.b", -10, 40, 900, 1020), Window(2, "com.c.d", 0, 0, 1920, 1080)) with
        {
            SavedAt = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero),
            BootCount = 7,
            Wallpaper = new string('a', 64),
            Resolution = "MatchWindow",
            ScalePercent = 125,
        };

        SavedWorkspace? read = SavedWorkspace.Parse(Encoding.UTF8.GetBytes(saved.ToJson()));

        Assert.True(saved.IsSameAs(read!));
        Assert.Equal(saved.SavedAt, read!.SavedAt);
    }

    [Fact]
    public void Only_the_time_is_no_change()
    {
        SavedWorkspace saved = Capture(Window(1, "com.a.b", 10, 40, 900, 1020));

        Assert.True(saved.IsSameAs(saved with { SavedAt = DateTimeOffset.UnixEpoch }));
        Assert.False(saved.IsSameAs(saved with { Density = 200 }));
        Assert.False(saved.IsSameAs(saved with { Windows = [saved.Windows[0] with { Left = 11 }] }));
    }

    [Fact]
    public void A_desktop_of_another_size_gets_the_same_arrangement()
    {
        SavedWorkspace saved = Capture(Window(1, "com.a.b", 960, 540, 1920, 1080), Window(2, "com.a.maximized", 0, 40, 1920, 1020));
        PhoneDisplay small = Desktop with { Width = 1280, Height = 720 };

        Assert.Equal(saved.Windows[0] with { Left = 640, Top = 360, Right = 1280, Bottom = 720 }, saved.Fit(saved.Windows[0], small));
        Assert.Same(saved.Windows[0], saved.Fit(saved.Windows[0], Desktop));

        // Between Android's bars, which do not shrink with the desktop but follow the scale.
        Assert.Equal(saved.Windows[1] with { Right = 1280, Bottom = 660 }, saved.Fit(saved.Windows[1], small));
        Assert.Equal(saved.Windows[1] with { Right = 1280, Top = 80, Bottom = 600 }, saved.Fit(saved.Windows[1], small with { Density = 320 }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"version":1,"width":1920,"height":1080""")]
    [InlineData("""{"version":2,"width":1920,"height":1080,"density":160,"windows":[]}""")]
    [InlineData("""{"version":1,"width":0,"height":1080,"density":160,"windows":[]}""")]
    [InlineData("""{"version":1,"width":1920,"height":1080,"density":160,"windows":null}""")]
    [InlineData("""{"version":1,"width":1920,"height":1080,"density":160,"windows":[null]}""")]
    [InlineData("""{"version":1,"width":1920,"height":1080,"density":160,"windows":[{"package":"com.a; reboot","task":1,"left":1,"top":1,"right":9,"bottom":9}]}""")]
    [InlineData("""{"version":1,"width":1920,"height":1080,"density":160,"windows":[{"package":"com.a","task":-1,"left":1,"top":1,"right":9,"bottom":9}]}""")]
    [InlineData("""{"version":1,"width":1920,"height":1080,"density":160,"windows":[{"package":"com.a","task":1,"left":9,"top":1,"right":9,"bottom":9}]}""")]
    [InlineData("""{"version":1,"width":1920,"height":1080,"density":160,"windows":[{"package":"com.a","task":1,"state":"Sideways","left":1,"top":1,"right":9,"bottom":9}]}""")]
    public void What_is_damaged_or_dangerous_is_not_used(string json) => Assert.Null(SavedWorkspace.Parse(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Entries_of_a_later_version_do_no_harm() =>
        Assert.NotNull(SavedWorkspace.Parse("""{"version":1,"width":1920,"height":1080,"density":160,"later":{"x":1},"windows":[{"package":"com.a","task":1,"left":1,"top":1,"right":9,"bottom":9,"later":2}]}"""u8));

    private static SavedWorkspace Capture(params AppWindow[] windows) => SavedWorkspace.Capture(Windows(windows), Desktop);

    private static DisplayWindows Windows(params AppWindow[] windows) => new() { DisplayId = 5, DeskId = 8, DefaultWindowingMode = "freeform", Windows = windows };

    private static AppWindow Window(int task, string package, int left, int top, int right, int bottom) =>
        new(task, package + "/.Main", "freeform", left, top, right, bottom) { DeskId = 8 };
}
