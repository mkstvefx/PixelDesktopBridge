using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Settings;
using PixelDesktopBridge.Core.Workspaces;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Settings;

public sealed class DesktopGeometryTests
{
    /// <summary>A common laptop: 1920x1200 at 125 %, taskbar of 60 pixels at the bottom.</summary>
    private static readonly Screen _laptop = new(new(0, 0, 1920, 1200), new(0, 0, 1920, 1140), 1.25);

    /// <summary>A 4K monitor to the right of it at 150 %.</summary>
    private static readonly Screen _monitor = new(new(1920, 0, 3840, 2160), new(1920, 0, 3840, 2088), 1.5);

    [Fact]
    public void First_desktop_has_the_size_of_its_window_and_the_scale_of_Windows()
    {
        ClientOptions client = Arrange(new AppSettings()).Client;

        Assert.True(client.FollowsWindow);
        Assert.Equal((client.Placement!.Width, client.Placement.Height), (client.Width, client.Height));
        Assert.Equal(200, client.Density); // 125 %
        AssertVisible(client.Placement, _laptop);
        Assert.InRange(client.Width, 1600, 1700);
    }

    [Fact]
    public void Window_opens_where_it_was_last()
    {
        var last = new WindowPlacement(2500, 300, 1700, 1000);

        ClientOptions client = Arrange(new AppSettings { Placement = last }, _laptop, _monitor).Client;

        Assert.Equal(last, client.Placement);
        Assert.Equal((1700, 1000), (client.Width, client.Height));
        Assert.Equal(240, client.Density); // the monitor's 150 %, not the laptop's
    }

    [Fact]
    public void Window_of_a_monitor_that_is_gone_opens_on_the_laptop()
    {
        ClientOptions client = Arrange(new AppSettings { Placement = new(2500, 300, 1700, 1000) }, _laptop).Client;

        AssertVisible(client.Placement!, _laptop);
        Assert.Equal(200, client.Density);
    }

    [Fact]
    public void Window_that_no_longer_fits_is_made_smaller()
    {
        ClientOptions client = Arrange(new AppSettings { Placement = new(-200, -100, 2400, 1500) }, _laptop).Client;

        AssertVisible(client.Placement!, _laptop);
        Assert.Equal((client.Placement!.Width, client.Placement.Height), (client.Width, client.Height));
    }

    [Theory]
    [InlineData(DesktopResolution.Hd720, 1280, 720)]
    [InlineData(DesktopResolution.FullHd1080, 1920, 1080)]
    [InlineData(DesktopResolution.QuadHd1440, 2560, 1440)]
    [InlineData(DesktopResolution.UltraHd2160, 3840, 2160)]
    public void Fixed_resolution_keeps_its_proportions_and_fits_the_monitor(DesktopResolution resolution, int width, int height)
    {
        ClientOptions client = Arrange(new AppSettings { Resolution = resolution }).Client;

        Assert.Equal((width, height), (client.Width, client.Height));
        Assert.False(client.FollowsWindow);
        WindowPlacement placement = client.Placement!;
        AssertVisible(placement, _laptop);
        Assert.Equal((double)width / height, (double)placement.Width / placement.Height, 0.01);
        Assert.True(placement.Width <= width, "never enlarged by itself");
    }

    [Fact]
    public void Smaller_resolution_than_the_monitor_is_shown_pixel_by_pixel()
    {
        ClientOptions client = Arrange(new AppSettings { Resolution = DesktopResolution.Hd720 }).Client;

        Assert.Equal((1280, 720), (client.Placement!.Width, client.Placement.Height));
        Assert.Equal(200, client.Density); // 125 %, for which there is no room, see LimitDensity
    }

    [Fact]
    public void Larger_resolution_than_the_monitor_is_scaled_so_that_text_stays_readable()
    {
        ClientOptions client = Arrange(new AppSettings { Resolution = DesktopResolution.UltraHd2160 }).Client;

        // The picture is shown at a bit less than half its size, so things have to be a bit more than twice as large.
        double shown = (double)client.Placement!.Width / client.Width;
        Assert.Equal(160 * 1.25 / shown, client.Density, 1.0);
    }

    [Fact]
    public void Fullscreen_uses_all_of_the_monitor()
    {
        ClientOptions match = Arrange(new AppSettings { StartsFullscreen = true }).Client;
        Assert.Equal((1920, 1200, 200, true), (match.Width, match.Height, match.Density, match.Fullscreen));

        ClientOptions fixedSize = Arrange(new AppSettings { StartsFullscreen = true, Resolution = DesktopResolution.Hd720 }).Client;
        Assert.Equal(133, fixedSize.Density); // enlarged by 1.5, so Android draws smaller
    }

    [Theory]
    [InlineData(75, 120)]
    [InlineData(100, 160)]
    [InlineData(175, 280)]
    [InlineData(300, 480)]
    public void Chosen_scale_is_used_as_it_is(int percent, int density) =>
        Assert.Equal(density, Arrange(new AppSettings { ScalePercent = percent }).Client.Density);

    [Theory]
    [InlineData(VideoQuality.Balanced, DesktopResolution.FullHd1080, 60, 20)]
    [InlineData(VideoQuality.Balanced, DesktopResolution.FullHd1080, 30, 10)]
    [InlineData(VideoQuality.Balanced, DesktopResolution.UltraHd2160, 60, 80)]
    [InlineData(VideoQuality.Best, DesktopResolution.UltraHd2160, 60, 120)]
    [InlineData(VideoQuality.Economical, DesktopResolution.Hd720, 30, 4)]
    [InlineData(VideoQuality.Balanced, DesktopResolution.FullHd1080, 120, 30)]
    public void Bit_rate_grows_with_the_picture(VideoQuality quality, DesktopResolution resolution, int fps, int expected) =>
        Assert.Equal(expected, Arrange(new AppSettings { Quality = quality, Resolution = resolution, FrameRate = fps }).Client.MegabitsPerSecond);

    [Theory]
    [InlineData(AppSettings.AutomaticFrameRate, 60, 60)]
    [InlineData(AppSettings.AutomaticFrameRate, 75, 60)]
    [InlineData(AppSettings.AutomaticFrameRate, 90, 120)]
    [InlineData(AppSettings.AutomaticFrameRate, 165, 120)]
    [InlineData(30, 165, 30)]
    [InlineData(120, 60, 120)]
    public void Automatic_frame_rate_follows_the_monitor(int chosen, int monitor, int expected)
    {
        var screen = new Screen(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1, monitor);
        Assert.Equal(expected, DesktopGeometry.Arrange(new AppSettings { FrameRate = chosen }, [screen]).Client.FramesPerSecond);
    }

    [Fact]
    public void Everything_else_is_passed_on()
    {
        SessionOptions options = Arrange(new AppSettings
        {
            StartsWithPanelOff = true,
            LocksPhoneAtEnd = true,
            PowerButtonKeepsDesktop = true,
            ShowsOnScreenKeyboard = true,
            Codec = VideoCodec.H265,
            UseHardwareDecoding = false,
            Audio = AudioTarget.Phone,
            SmartSound = false,
            SyncClipboard = false,
            KeyboardMode = KeyboardMode.Text,
            PointerMode = PointerMode.Captured,
            ClientKey = ClientKey.LeftAlt,
        });

        Assert.True(options.StartsWithPanelOff && options.LocksPhoneAtEnd && options.PowerButtonKeepsDesktop && options.ShowsOnScreenKeyboard);
        ClientOptions client = options.Client;
        Assert.False(client.SmartSound);
        Assert.Equal((VideoCodec.H265, false, AudioTarget.Phone, false), (client.Codec, client.UseHardwareDecoding, client.Audio, client.SyncClipboard));
        Assert.Equal((KeyboardMode.Text, PointerMode.Captured, ClientKey.LeftAlt), (client.KeyboardMode, client.PointerMode, client.ClientKey));
    }

    [Theory]
    [InlineData(1500, 900, true)]
    [InlineData(1920, 1200, false)] // was in fullscreen, which is no size for a window
    [InlineData(3000, 1500, false)] // from a larger monitor
    [InlineData(200, 100, false)]
    public void A_desktop_that_comes_back_has_its_former_size_if_there_is_room(int width, int height, bool isTaken)
    {
        var saved = new SavedWorkspace { Width = width, Height = height, Density = 200 };
        var last = new WindowPlacement(500, 200, 1000, 700);

        ClientOptions known = DesktopGeometry.Arrange(new AppSettings { Placement = last }, [_laptop], saved).Client;
        ClientOptions first = DesktopGeometry.Arrange(new AppSettings(), [_laptop], saved).Client;
        ClientOptions other = DesktopGeometry.Arrange(new AppSettings { Resolution = DesktopResolution.Hd720 }, [_laptop], saved).Client;

        Assert.Equal(isTaken ? (width, height) : (1000, 700), (known.Width, known.Height));
        Assert.Equal((known.Width, known.Height), (known.Placement!.Width, known.Placement.Height));
        AssertVisible(known.Placement, _laptop);
        Assert.Equal(isTaken, (first.Width, first.Height) == (width, height));
        AssertVisible(first.Placement!, _laptop);
        Assert.Equal((1280, 720), (other.Width, other.Height));
    }

    private static SessionOptions Arrange(AppSettings settings, params Screen[] screens) =>
        DesktopGeometry.Arrange(settings, screens.Length == 0 ? [_laptop] : screens);

    /// <summary>All of the picture and the title bar above it are on the monitor.</summary>
    private static void AssertVisible(WindowPlacement window, Screen screen)
    {
        Assert.True(window.X >= screen.WorkArea.X && window.X + window.Width <= screen.WorkArea.X + screen.WorkArea.Width, $"{window}");
        Assert.True(window.Y >= screen.WorkArea.Y + 40 && window.Y + window.Height <= screen.WorkArea.Y + screen.WorkArea.Height, $"{window}");
    }
}
