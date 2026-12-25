using System.Text.RegularExpressions;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Tests.Session;
using PixelDesktopBridge.Core.Wallpapers;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Wallpapers;

/// <summary>The wallpaper of the phone and that of the desktop have nothing to do with each other.</summary>
public sealed partial class SeparationTests : SessionTest
{
    private static readonly byte[] Usual = WallpaperStore.ReadDefault();

    [Fact]
    public async Task Another_wallpaper_on_the_phone_changes_nothing_on_the_desktop()
    {
        Wallpaper.Choose(FakePhone.FileOf(1));
        await OpenDesktopAsync();
        Assert.Equal(FakePhone.FileOf(1), Phone.DesktopPicture);

        Phone.Wallpaper = "another one";
        await Task.Delay(Fast.Watch * 3, Token);

        Assert.Equal(FakePhone.FileOf(1), Phone.DesktopPicture);
        Assert.Equal(FakePhone.FileOf(1), Wallpaper.Read());
    }

    [Fact]
    public async Task Another_wallpaper_on_the_desktop_changes_nothing_on_the_phone()
    {
        DesktopSession session = await OpenDesktopAsync();
        Assert.Equal(Usual, Phone.DesktopPicture);
        string[] before = [.. Phone.Log];

        Wallpaper.Choose(FakePhone.FileOf(2));
        await UntilAsync(() => Phone.DesktopPicture?.SequenceEqual(FakePhone.FileOf(2)) == true);
        Wallpaper.Reset();
        await UntilAsync(() => Phone.DesktopPicture?.SequenceEqual(Usual) == true);

        // Nobody has asked the phone for anything else, and the desktop did not even have to open again.
        Assert.Equal("the phone's own", Phone.Wallpaper);
        Assert.DoesNotContain(Phone.Log.Skip(before.Length), l => l.Contains("wallpaper", StringComparison.OrdinalIgnoreCase));
        Assert.Single(Phone.Clients);
        Assert.False(session.State.IsWallpaperMissing);
    }

    [Fact]
    public async Task Is_back_after_the_cable_was_pulled()
    {
        Wallpaper.Choose(FakePhone.FileOf(3));
        DesktopSession session = await OpenDesktopAsync();

        await Phone.UnplugAsync();
        await UntilAsync(() => Phone.DesktopPicture is null); // nothing stays on the phone
        await Phone.PlugInAsync();

        await UntilAsync(session, s => s is { Phase: SessionPhase.Running, Reconnections: > 0 });
        await UntilAsync(() => Phone.DesktopPicture?.SequenceEqual(FakePhone.FileOf(3)) == true);
    }

    [Fact]
    public async Task Is_gone_from_the_phone_when_the_desktop_closes()
    {
        DesktopSession session = await OpenDesktopAsync();

        await session.StopAsync();

        await UntilAsync(() => Phone.DesktopPicture is null);
    }

    [Fact]
    public async Task A_phone_that_does_not_show_it_still_gets_a_desktop()
    {
        Phone.RefusesDesktopPicture = "java.lang.IllegalStateException: the display has no place for a wallpaper";
        DesktopSession session = await StartAsync();

        SessionState state = await UntilAsync(session, s => s is { Phase: SessionPhase.Running, IsWallpaperMissing: true });

        Assert.Equal(0, state.Reconnections);
        Assert.Contains(Log.Lines, l => l.Contains("no place for a wallpaper", StringComparison.Ordinal));
    }

    /// <summary>Nothing that is delivered may even know how to set a wallpaper of Android.</summary>
    [Fact]
    public void Nothing_in_the_application_can_change_the_wallpaper_of_the_phone()
    {
        string root = FindRepository();
        string[] files =
        [
            .. new[] { "src", "packaging" }.SelectMany(f => Directory.EnumerateFiles(Path.Combine(root, f), "*", SearchOption.AllDirectories))
                .Where(f => f.Split(Path.DirectorySeparatorChar) is var parts && !parts.Contains("bin") && !parts.Contains("obj"))
                .Where(f => Path.GetExtension(f) is ".cs" or ".xaml" or ".sh" or ".java" or ".patch" or ".ps1"),
        ];

        Assert.True(files.Length > 60, $"Only {files.Length} files were found in {root}.");
        Assert.All(files, file => Assert.DoesNotMatch(SettingAWallpaper(), File.ReadAllText(file)));
        Assert.Matches(SettingAWallpaper(), "WallpaperManager.getInstance(context)");
        Assert.Matches(SettingAWallpaper(), "manager.setWallpaper(stream)");
        Assert.Matches(SettingAWallpaper(), "cmd wallpaper set-dim-amount 0.5");
        Assert.Matches(SettingAWallpaper(), "am start -a android.intent.action.SET_WALLPAPER");
    }

    private static string FindRepository()
    {
        string folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "global.json")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("The tests do not run inside the repository.");
        }

        return folder;
    }

    [GeneratedRegex(@"WallpaperManager|\bcmd wallpaper|service call wallpaper|SET_WALLPAPER|ATTACH_DATA|CROP_AND_SET|lockscreen_wallpaper|\bsetWallpaper", RegexOptions.IgnoreCase)]
    private static partial Regex SettingAWallpaper();

    private async Task<DesktopSession> OpenDesktopAsync()
    {
        DesktopSession session = await StartAsync();
        await UntilAsync(session, s => s.Phase == SessionPhase.Running);
        await UntilAsync(() => Phone.DesktopPicture is not null);
        return session;
    }
}
