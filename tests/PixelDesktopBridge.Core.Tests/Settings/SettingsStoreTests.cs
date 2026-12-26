using Microsoft.Extensions.Logging.Abstractions;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Settings;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"pdb-{Guid.NewGuid():N}");

    private string File => Path.Combine(_folder, "deeper", "settings.json");

    [Fact]
    public void Everything_survives_a_restart()
    {
        SettingsStore store = Open();
        AppSettings changed = new()
        {
            Resolution = DesktopResolution.QuadHd1440,
            ScalePercent = 150,
            FrameRate = 30,
            Quality = VideoQuality.Best,
            Codec = VideoCodec.Av1,
            UseHardwareDecoding = false,
            Audio = AudioTarget.Both,
            SyncClipboard = false,
            KeyboardMode = KeyboardMode.Text,
            PointerMode = PointerMode.Captured,
            ClientKey = ClientKey.RightAlt,
            ShowsOnScreenKeyboard = true,
            StartsAutomatically = true,
            StartsWithPanelOff = true,
            StartsFullscreen = true,
            LocksPhoneAtEnd = true,
            PowerButtonKeepsDesktop = false,
            SmartSound = false,
            Hotkeys = new HotkeySettings().With(HotkeyAction.StopDesktop, null),
            Placement = new(-1200, 40, 1100, 700),
        };

        store.Update(_ => changed);

        Assert.NotNull(store.Current.DesktopSizeChosenAt);
        Assert.Equal(store.Current, Open().Current);
        Assert.Equal(changed, store.Current with { DesktopSizeChosenAt = null });
        string text = System.IO.File.ReadAllText(File);
        Assert.Contains("\"resolution\": \"QuadHd1440\"", text, StringComparison.Ordinal);
        Assert.Contains("\"toggleFullscreen\": \"Ctrl\\u002BShift\\u002BF11\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_power_button_leaves_the_desktop_alone_unless_somebody_wants_it_otherwise()
    {
        Write("""{ "resolution": "FullHd1080" }"""); // from 1.0.1, which did not know this setting
        Assert.True(Open().Current.PowerButtonKeepsDesktop);
        Assert.True(Open().Current.SmartSound);

        Write("""{ "powerButtonKeepsDesktop": false }""");
        Assert.False(Open().Current.PowerButtonKeepsDesktop);
    }

    [Fact]
    public void Missing_file_means_defaults() => Assert.Equal(new AppSettings(), Open().Current);

    [Fact]
    public void File_of_another_version_is_read_as_far_as_it_goes()
    {
        Write("""{ "resolution": "FullHd1080", "somethingNew": { "a": 1 }, "hotkeys": { "stopDesktop": null }, /* mine */ }""");

        Assert.Equal(
            new AppSettings { Resolution = DesktopResolution.FullHd1080, Hotkeys = new HotkeySettings().With(HotkeyAction.StopDesktop, null) },
            Open().Current);
    }

    [Fact]
    public void Impossible_values_become_defaults()
    {
        Write("""{ "resolution": 77, "scalePercent": 5, "frameRate": 9000, "hotkeys": null, "placement": { "x": 0, "y": 0, "width": -3, "height": 5 } }""");

        Assert.Equal(new AppSettings(), Open().Current);
    }

    [Theory]
    [InlineData(60, AppSettings.AutomaticFrameRate)] // had been the default, so nobody has chosen it
    [InlineData(30, 30)]
    public void Frame_rate_of_version_1_0_1_is_taken_over(int before, int after)
    {
        Write($$"""{ "framesPerSecond": {{before}} }""");

        SettingsStore store = Open();
        Assert.Equal(new AppSettings { FrameRate = after }, store.Current);
        store.Update(s => s with { FrameRate = 120 });
        Assert.Equal(120, Open().Current.FrameRate);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{ "resolution": "Gigantic" }""")]
    [InlineData("[]")]
    public void Damaged_file_is_kept_aside_and_replaced_by_defaults(string content)
    {
        Write(content);

        SettingsStore store = Open();
        store.Update(s => s with { SyncClipboard = false });

        Assert.Equal(new AppSettings { SyncClipboard = false }, Open().Current);
        Assert.Equal(content, System.IO.File.ReadAllText(File + ".unreadable"));
    }

    [Fact]
    public void Change_is_announced_once()
    {
        SettingsStore store = Open();
        int count = 0;
        store.Changed += (_, _) => count++;

        store.Update(s => s with { StartsAutomatically = true });
        store.Update(s => s with { StartsAutomatically = true });

        Assert.Equal(1, count);
    }

    [Fact]
    public void Place_that_cannot_be_written_does_not_lose_the_settings()
    {
        Directory.CreateDirectory(_folder);
        System.IO.File.WriteAllText(Path.Combine(_folder, "deeper"), "a file where the folder should be");
        SettingsStore store = Open();

        store.Update(s => s with { StartsAutomatically = true });

        Assert.True(store.Current.StartsAutomatically);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private SettingsStore Open() => new(File, NullLogger<SettingsStore>.Instance);

    private void Write(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, content);
    }
}
