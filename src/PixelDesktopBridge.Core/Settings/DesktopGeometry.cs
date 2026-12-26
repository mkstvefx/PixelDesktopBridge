using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Workspaces;

namespace PixelDesktopBridge.Core.Settings;

/// <summary>A rectangle on the computer's desktop, in physical pixels.</summary>
public readonly record struct ScreenArea(int X, int Y, int Width, int Height)
{
    public bool Contains(int x, int y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
}

/// <summary>A monitor of this computer.</summary>
/// <param name="Bounds">All of it.</param>
/// <param name="WorkArea">Without the taskbar.</param>
/// <param name="Scale">The scale set in Windows, 1.25 for 125 %.</param>
/// <param name="RefreshRate">Pictures it shows per second.</param>
public sealed record Screen(ScreenArea Bounds, ScreenArea WorkArea, double Scale, int RefreshRate = 60);

/// <summary>Turns the settings into the exact size, density and place of the desktop.</summary>
public static class DesktopGeometry
{
    /// <summary>Density at which one of Android's units is one pixel, that is 100 %.</summary>
    private const int BaseDensity = 160;

    /// <summary>Height of a window's title bar at 100 %.</summary>
    private const int TitleBar = 32;

    /// <summary>Share of the monitor a window takes that is opened for the first time.</summary>
    private const double FirstWindowShare = 0.86;

    /// <summary>A saved desktop that is smaller than this in either direction was not one that somebody worked with.</summary>
    private const int SmallestEdge = 320;

    /// <param name="settings">What the person has chosen.</param>
    /// <param name="screens">The monitors of this computer. The first is used unless the last window was on another one.</param>
    /// <param name="saved">
    /// The saved desktop that is to come back. If the size follows the window and there is room, the window gets its size, so that everything is where it was.
    /// </param>
    public static SessionOptions Arrange(AppSettings settings, IReadOnlyList<Screen> screens, SavedWorkspace? saved = null)
    {
        WindowPlacement? last = settings.Placement;
        Screen? lastScreen = last is null ? null : screens.FirstOrDefault(s => s.WorkArea.Contains(last.X + (last.Width / 2), last.Y + (last.Height / 2)));
        Screen screen = lastScreen ?? screens[0];
        bool followsWindow = settings.Resolution == DesktopResolution.MatchWindow;
        ScreenArea room = RoomForPicture(screen);
        WindowPlacement placement = lastScreen is not null
            ? Limit(last!, room)
            : Centre(room, (int)(room.Width * FirstWindowShare), (int)(room.Height * FirstWindowShare));

        if (followsWindow && saved is { Width: >= SmallestEdge, Height: >= SmallestEdge } && saved.Width <= room.Width && saved.Height <= room.Height)
        {
            placement = lastScreen is not null
                ? Limit(placement with { Width = saved.Width, Height = saved.Height }, room)
                : Centre(room, saved.Width, saved.Height);
        }

        int width;
        int height;
        if (followsWindow)
        {
            (width, height) = settings.StartsFullscreen ? (screen.Bounds.Width, screen.Bounds.Height) : (placement.Width, placement.Height);
        }
        else
        {
            (width, height) = SizeOf(settings.Resolution);
            placement = Shape(placement, room, width, height, mayEnlarge: lastScreen is not null);
        }

        int frameRate = settings.FrameRate == AppSettings.AutomaticFrameRate ? FrameRateFor(screen) : settings.FrameRate;

        // How large one pixel of Android's desktop is on this computer's monitor.
        double magnification = settings switch
        {
            _ when followsWindow => 1,
            { StartsFullscreen: true } => Math.Min((double)screen.Bounds.Width / width, (double)screen.Bounds.Height / height),
            _ => (double)placement.Width / width,
        };
        return new SessionOptions
        {
            StartsWithPanelOff = settings.StartsWithPanelOff,
            LocksPhoneAtEnd = settings.LocksPhoneAtEnd,
            PowerButtonKeepsDesktop = settings.PowerButtonKeepsDesktop,
            ShowsOnScreenKeyboard = settings.ShowsOnScreenKeyboard,
            MaximizesToFullscreen = settings.MaximizesToFullscreen,
            Resolution = settings.Resolution.ToString(),
            ScalePercent = settings.ScalePercent,
            Client = new ClientOptions
            {
                Width = width,
                Height = height,
                Density = DensityFor(settings.ScalePercent, screen.Scale / magnification),
                FollowsWindow = followsWindow,
                FramesPerSecond = frameRate,
                MegabitsPerSecond = BitRateFor(settings.Quality, width, height, frameRate),
                Codec = settings.Codec,
                UseHardwareDecoding = settings.UseHardwareDecoding,
                Audio = settings.Audio,
                SmartSound = settings.SmartSound,
                SyncClipboard = settings.SyncClipboard,
                KeyboardMode = settings.KeyboardMode,
                PointerMode = settings.PointerMode,
                ClientKey = settings.ClientKey,
                Fullscreen = settings.StartsFullscreen,
                Placement = placement,
            },
        };
    }

    public static (int Width, int Height) SizeOf(DesktopResolution resolution) => resolution switch
    {
        DesktopResolution.Hd720 => (1280, 720),
        DesktopResolution.QuadHd1440 => (2560, 1440),
        DesktopResolution.UltraHd2160 => (3840, 2160),
        _ => (1920, 1080),
    };

    /// <param name="percent">What the person has chosen.</param>
    /// <param name="automatic">The scale at which things on the desktop are as large as in Windows.</param>
    private static int DensityFor(int percent, double automatic)
    {
        if (percent != AppSettings.AutomaticScale)
        {
            return BaseDensity * percent / 100;
        }

        return (int)Math.Round(BaseDensity * Math.Clamp(automatic, AppSettings.Scales[0] / 100.0, AppSettings.Scales[^1] / 100.0));
    }

    /// <summary>The next one Android can keep up evenly. A few monitors report 59 or 75, which 60 is good enough for.</summary>
    private static int FrameRateFor(Screen screen) => screen.RefreshRate > 75 ? 120 : 60;

    /// <summary>In proportion to the number of pixels, so that every resolution looks equally good.</summary>
    private static int BitRateFor(VideoQuality quality, int width, int height, int frameRate)
    {
        int atFullHd = quality switch { VideoQuality.Economical => 8, VideoQuality.Best => 40, _ => 20 };
        double pixels = (double)width * height / (1920 * 1080);

        // The more pictures, the less they differ from one another: twice as many take half as much again.
        double pictures = frameRate <= 60 ? frameRate / 60.0 : (frameRate + 60) / 120.0;
        return (int)Math.Clamp(Math.Round(atFullHd * pixels * pictures), 4, 120);
    }

    private static ScreenArea RoomForPicture(Screen screen)
    {
        int titleBar = (int)Math.Ceiling(TitleBar * screen.Scale);
        ScreenArea area = screen.WorkArea;
        return new ScreenArea(area.X, area.Y + titleBar, area.Width, area.Height - titleBar);
    }

    private static WindowPlacement Limit(WindowPlacement placement, ScreenArea room)
    {
        int width = Math.Min(placement.Width, room.Width);
        int height = Math.Min(placement.Height, room.Height);
        return new WindowPlacement(
            Math.Clamp(placement.X, room.X, room.X + room.Width - width),
            Math.Clamp(placement.Y, room.Y, room.Y + room.Height - height),
            width,
            height);
    }

    private static WindowPlacement Centre(ScreenArea room, int width, int height) =>
        new(room.X + ((room.Width - width) / 2), room.Y + ((room.Height - height) / 2), width, height);

    /// <summary>
    /// Gives the window the proportions of the desktop. The first window shows the desktop pixel by pixel where the monitor has
    /// room for it, and never larger.
    /// </summary>
    private static WindowPlacement Shape(WindowPlacement placement, ScreenArea room, int width, int height, bool mayEnlarge)
    {
        double scale = mayEnlarge
            ? Math.Min((double)placement.Width / width, (double)room.Height / height)
            : Math.Min(1, Math.Min((double)room.Width / width, (double)room.Height / height));
        int shownWidth = (int)Math.Round(width * scale);
        int shownHeight = (int)Math.Round(height * scale);
        return mayEnlarge
            ? Limit(placement with { Width = shownWidth, Height = shownHeight }, room)
            : Centre(room, shownWidth, shownHeight);
    }
}
