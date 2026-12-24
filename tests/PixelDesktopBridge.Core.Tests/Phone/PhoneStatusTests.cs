using PixelDesktopBridge.Core.Phone;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Phone;

public sealed class PhoneStatusTests
{
    private const string Awake = """
          mWakefulness=Awake
          Wakefulness Session Power Group powerGroupId: 0
            current screen policy: 3
        """;

    [Theory]
    [InlineData("37.0", 0)]
    [InlineData("37.2", 1)]
    public void Reads_displays(string release, int desktopGroup)
    {
        IReadOnlyList<PhoneDisplay> displays = PhoneDisplay.ParseList(Sample.Read($"displays-{release}.txt"));

        Assert.Equal(2, displays.Count);
        PhoneDisplay panel = displays[0];
        Assert.Equal((0, "Built-in Screen", "INTERNAL"), (panel.Id, panel.Name, panel.Type));
        Assert.Equal((720, 1600), (panel.Width, panel.Height));
        Assert.Equal((DisplayPower.On, DisplayPower.On), (panel.State, panel.CommittedState));
        PhoneDisplay desktop = displays[1];
        Assert.Equal((2, "scrcpy", "VIRTUAL", desktopGroup), (desktop.Id, desktop.Name, desktop.Type, desktop.GroupId));
        Assert.Equal((1920, 1080, 160), (desktop.Width, desktop.Height, desktop.Density));
        Assert.True(desktop.CanHostTasks);
        Assert.True(desktop.AllowsDesktop);
    }

    [Theory]
    [InlineData("OFF", DisplayPower.Off)]
    [InlineData("DOZE_SUSPEND", DisplayPower.Doze)]
    [InlineData("UNKNOWN", DisplayPower.Unknown)]
    public void Tells_the_confirmed_state_of_the_panel_from_the_requested_one(string committed, DisplayPower expected)
    {
        string text = Sample.Read("displays-37.2.txt").Replace("committedState ON", "committedState " + committed, StringComparison.Ordinal);

        PhoneDisplay panel = PhoneDisplay.ParseList(text)[0];

        Assert.Equal(DisplayPower.On, panel.State);
        Assert.Equal(expected, panel.CommittedState);
    }

    [Fact]
    public void Reads_the_windows_of_a_desktop()
    {
        IReadOnlyList<DisplayWindows> displays = DisplayWindows.Parse(Sample.Read("containers-37.2.txt"));

        Assert.Equal([2, 0], displays.Select(d => d.DisplayId));
        DisplayWindows desktop = displays[0];
        Assert.True(desktop.IsDesktop);
        Assert.Equal(11, desktop.DeskId);
        Assert.Equal([17, 16, 13], desktop.Windows.Select(w => w.TaskId));
        Assert.All(desktop.Windows, w => Assert.True(w.IsFreeform));
        AppWindow last = desktop.Windows[2];
        Assert.Equal("com.android.settings", last.Package);
        Assert.Equal((269, 107, 1651, 884), (last.Left, last.Top, last.Right, last.Bottom));

        DisplayWindows phone = displays[1];
        Assert.False(phone.IsDesktop);
        Assert.Null(phone.DeskId);
        Assert.Empty(phone.Windows);
    }

    [Fact]
    public void A_window_is_named_after_the_activity_on_top()
    {
        DisplayWindows desktop = DisplayWindows.Parse(Sample.Read("containers-37.0.txt"))[0];

        Assert.Equal("com.google.android.permissioncontroller", desktop.Windows[0].Package);
        Assert.Equal("com.google.android.deskclock/com.android.deskclock.DeskClock", desktop.Windows[1].Component);
        Assert.Equal(3, desktop.Windows.Count);
    }

    [Fact]
    public void Reads_everything_in_one_go()
    {
        string output = Sample.Read("displays-37.2.txt") + "#power\n" + Awake + "\n#keyguard\n    KeyguardServiceDelegate\n      showing=true\n#windows\n"
            + Sample.Read("containers-37.2.txt");

        PhoneStatus status = PhoneStatus.Parse(output);

        Assert.Equal(DisplayPower.On, status.Panel?.CommittedState);
        Assert.True(status.IsLocked);
        Assert.False(status.IsAsleep);
        Assert.Equal(1920, status.FindDisplay(2)?.Width);
        Assert.True(status.FindWindows(2)?.IsDesktop);
        Assert.Null(status.FindDisplay(7));
        Assert.Null(status.FindWindows(7));
    }

    [Fact]
    public void Missing_parts_do_not_invent_anything()
    {
        PhoneStatus status = PhoneStatus.Parse("");

        Assert.Empty(status.Displays);
        Assert.Empty(status.Windows);
        Assert.Null(status.Panel);
        Assert.False(status.IsLocked);
        Assert.False(status.IsAsleep);
    }

    [Theory]
    // Android 17.2: the phone sleeps, the desktop's own group stays awake.
    [InlineData("  mWakefulness=Awake\n powerGroupId: 0\n  current screen policy: 0\n powerGroupId: 1\n  current screen policy: 2", new[] { 0 })]
    // Android 17.0: one group for everything.
    [InlineData("  mWakefulness=Asleep\n powerGroupId: 0\n  current screen policy: 1", new[] { 0 })]
    [InlineData("  mWakefulness=Awake\n powerGroupId: 0\n  current screen policy: 3", new int[0])]
    // No record per group.
    [InlineData("  mWakefulness=Dozing", new[] { 0 })]
    [InlineData("  mWakefulness=Awake", new int[0])]
    public void Tells_which_displays_sleep(string power, int[] expected)
    {
        PhoneStatus status = PhoneStatus.Parse("#power\n" + power + "\n#keyguard\n#windows\n");

        Assert.Equal(expected, status.SleepingGroups.Order());
        Assert.Equal(expected.Contains(0), status.IsAsleep);
    }
}
