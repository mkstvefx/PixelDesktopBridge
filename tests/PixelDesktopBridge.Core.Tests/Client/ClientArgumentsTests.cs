using PixelDesktopBridge.Core.Client;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Client;

public sealed class ClientArgumentsTests
{
    private const string Serial = "3A111FDJH000AB";

    private static readonly ClientOptions Options = new() { Width = 1920, Height = 1080, Density = 160 };

    [Fact]
    public void The_default_is_a_native_desktop_with_hardware_keyboard_and_pointer()
    {
        IReadOnlyList<string> arguments = ClientArguments.ForDesktop(Serial, Options);

        Assert.Equal(
            [
                "--serial=3A111FDJH000AB", "--new-display=1920x1080/160", "--vd-desktop-mode", "--vd-name=PixelDesktopBridge", "--no-vd-destroy-content",
                "--display-ime-policy=local", "--keep-active", "--no-power-on", "--max-fps=60", "--video-bit-rate=20M", "--video-codec=h264", "--hwdec=auto",
                "--keyboard=uhid", "--shortcut-mod=rctrl", "--no-window-aspect-ratio-lock", "--print-fps", "--no-terminal-title", "--window-title=Pixel desktop",
                "--mouse=sdk", "--mouse-bind=++++", "--audio-source=output",
            ],
            arguments);
    }

    [Fact]
    public void Nothing_opens_the_phone_to_the_network()
    {
        IEnumerable<string> all = ClientArguments.ForDesktop(Serial, Options).Concat(ClientArguments.ForPhoneScreen(Serial, "x"));

        Assert.DoesNotContain(all, a => a.Contains("tcpip", StringComparison.Ordinal) || a.Contains("tunnel", StringComparison.Ordinal) || a.Contains("port", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_choice_has_its_argument()
    {
        ClientOptions options = Options with
        {
            Width = 3840,
            Height = 2160,
            Density = 240,
            FramesPerSecond = 30,
            MegabitsPerSecond = 80,
            Codec = VideoCodec.H265,
            UseHardwareDecoding = false,
            SyncClipboard = false,
            KeyboardMode = KeyboardMode.Text,
            PointerMode = PointerMode.Captured,
            ClientKey = ClientKey.RightWindows,
            Fullscreen = true,
            Placement = new WindowPlacement(-1900, 40, 1280, 720),
            Title = "Mein Pixel",
        };

        IReadOnlyList<string> arguments = ClientArguments.ForDesktop(Serial, options);

        string[] expected =
        [
            "--new-display=3840x2160/240", "--max-fps=30", "--video-bit-rate=80M", "--video-codec=h265", "--hwdec=disabled",
            "--no-clipboard-autosync", "--keyboard=sdk", "--mouse=uhid", "--shortcut-mod=rsuper", "--fullscreen", "--window-x=-1900", "--window-y=40",
            "--window-width=1280", "--window-height=720", "--window-title=Mein Pixel",
        ];
        Assert.Empty(expected.Except(arguments));
        Assert.DoesNotContain("--mouse=sdk", arguments);
    }

    [Theory]
    [InlineData(1280, 720, 200, 192)]
    [InlineData(1650, 842, 200, 200)]
    [InlineData(1300, 749, 200, 199)] // 199.7: rounded up it would be 599 units high, and a phone
    [InlineData(900, 500, 200, 133)]
    [InlineData(500, 900, 200, 133)]
    [InlineData(300, 200, 200, 72)]
    public void A_density_leaves_room_for_a_desktop(int width, int height, int wanted, int expected)
    {
        Assert.Equal(expected, ClientOptions.LimitDensity(wanted, width, height));

        ClientOptions options = Options with { Width = width, Height = height, Density = wanted };
        Assert.Contains($"--new-display={width}x{height}/{expected}", ClientArguments.ForDesktop(Serial, options));
        Assert.Contains($"--new-display={width}x{height}/{wanted}", ClientArguments.ForDesktop(Serial, options with { FollowsWindow = true }));
    }

    [Fact]
    public void A_desktop_that_follows_the_window_starts_with_its_size()
    {
        IReadOnlyList<string> arguments = ClientArguments.ForDesktop(Serial, Options with { FollowsWindow = true, Placement = new WindowPlacement(10, 40, 1280, 700) });

        Assert.Empty(new[] { "--new-display=1280x700/160", "--flex-display", "--window-x=10", "--window-y=40" }.Except(arguments));
        Assert.DoesNotContain(arguments, a => a.StartsWith("--window-width", StringComparison.Ordinal) || a.StartsWith("--window-height", StringComparison.Ordinal));
        Assert.Contains("--new-display=1920x1080/160", ClientArguments.ForDesktop(Serial, Options with { FollowsWindow = true }));
    }

    [Theory]
    [InlineData(AudioTarget.Computer, "--audio-source=output")]
    [InlineData(AudioTarget.Both, "--audio-source=playback --audio-dup")]
    [InlineData(AudioTarget.Phone, "--no-audio")]
    public void Sound_goes_where_it_should(AudioTarget target, string expected) =>
        Assert.Equal(expected, string.Join(' ', ClientArguments.ForDesktop(Serial, Options with { Audio = target }).Where(a => a.Contains("audio", StringComparison.Ordinal))));

    [Fact]
    public void Sound_can_be_kept_on_the_computer_whatever_is_connected_to_the_phone()
    {
        const string Option = "--audio-codec-options=pixeldesktopbridge-keep-sound=1";
        Assert.Contains(Option, ClientArguments.ForDesktop(Serial, Options with { SmartSound = false }));
        Assert.DoesNotContain(Option, ClientArguments.ForDesktop(Serial, Options with { SmartSound = false, Audio = AudioTarget.Both }));
    }

    [Fact]
    public void Numbers_are_written_the_same_in_every_language()
    {
        System.Globalization.CultureInfo before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("sv-SE"); // writes a different minus sign
            Assert.Contains("--window-x=-5", ClientArguments.ForDesktop(Serial, Options with { Placement = new WindowPlacement(-5, 0, 1600, 900) }));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }
}
