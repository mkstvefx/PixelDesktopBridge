using System.Globalization;

namespace PixelDesktopBridge.Core.Client;

/// <summary>Translates options into scrcpy's command line.</summary>
internal static class ClientArguments
{
    /// <summary>Name of the display on the phone. Android remembers settings for a display by its name.</summary>
    public const string DisplayName = "PixelDesktopBridge";

    /// <summary>The window with Android's desktop.</summary>
    public static IReadOnlyList<string> ForDesktop(string serial, ClientOptions options)
    {
        // A desktop that follows the window determines the window's first size. scrcpy refuses to be told both.
        (int width, int height) = options is { FollowsWindow: true, Placement: { } window } ? (window.Width, window.Height) : (options.Width, options.Height);


        // Where the desktop follows the window, the part of scrcpy on the phone limits the density whenever the size changes.
        int density = options.FollowsWindow ? options.Density : ClientOptions.LimitDensity(options.Density, width, height);
        var arguments = new List<string>
        {
            $"--serial={serial}",
            Invariant($"--new-display={width}x{height}/{density}"),
            "--vd-desktop-mode",
            $"--vd-name={DisplayName}",

            // When the connection breaks, open apps move to the phone's own screen instead of being closed.
            "--no-vd-destroy-content",
            "--display-ime-policy=local",
            "--keep-active",

            // Waking the phone is decided by the session, not by the client.
            "--no-power-on",
            Invariant($"--max-fps={options.FramesPerSecond}"),
            Invariant($"--video-bit-rate={options.MegabitsPerSecond}M"),
            "--video-codec=" + options.Codec switch
            {
                VideoCodec.H265 => "h265",
                VideoCodec.Av1 => "av1",
                _ => "h264",
            },
            options.UseHardwareDecoding ? "--hwdec=auto" : "--hwdec=disabled",
            options.KeyboardMode == KeyboardMode.Hardware ? "--keyboard=uhid" : "--keyboard=sdk",
            "--shortcut-mod=" + options.ClientKey switch
            {
                ClientKey.RightAlt => "ralt",
                ClientKey.LeftAlt => "lalt",
                ClientKey.LeftWindows => "lsuper",
                ClientKey.RightWindows => "rsuper",
                _ => "rctrl",
            },
            "--no-window-aspect-ratio-lock",
            "--print-fps",
            "--no-terminal-title",
            $"--window-title={options.Title}",
        };

        if (options.FollowsWindow)
        {
            arguments.Add("--flex-display");
        }

        if (options.PointerMode == PointerMode.Captured)
        {
            arguments.Add("--mouse=uhid");
        }
        else
        {
            // Without the second option the client keeps the other buttons for itself: right-click would mean "back".
            arguments.AddRange(["--mouse=sdk", "--mouse-bind=++++"]);
        }

        switch (options.Audio)
        {
            case AudioTarget.Phone:
                arguments.Add("--no-audio");
                break;
            case AudioTarget.Both:
                arguments.AddRange(["--audio-source=playback", "--audio-dup"]);
                break;
            default:
                arguments.Add("--audio-source=output");
                if (!options.SmartSound)
                {
                    // Not an option of a codec, but of our part on the phone. The client passes these on as they are.
                    arguments.Add("--audio-codec-options=pixeldesktopbridge-keep-sound=1");
                }

                break;
        }

        if (!options.SyncClipboard)
        {
            arguments.Add("--no-clipboard-autosync");
        }

        if (options.Placement is { } placement)
        {
            arguments.AddRange([Invariant($"--window-x={placement.X}"), Invariant($"--window-y={placement.Y}")]);
            if (!options.FollowsWindow)
            {
                arguments.AddRange([Invariant($"--window-width={placement.Width}"), Invariant($"--window-height={placement.Height}")]);
            }
        }

        if (options.Fullscreen)
        {
            arguments.Add("--fullscreen");
        }

        return arguments;
    }

    /// <summary>
    /// A small window with the phone's own screen, for unlocking the phone from the computer. Its keyboard has to be the text
    /// kind: a hardware keyboard would type into whichever display has the focus.
    /// </summary>
    public static IReadOnlyList<string> ForPhoneScreen(string serial, string title) =>
    [
        $"--serial={serial}",
        "--display-id=0",
        "--max-size=1000",
        "--video-bit-rate=4M",
        "--no-audio",
        "--no-clipboard-autosync",
        "--keyboard=sdk",
        "--mouse=sdk",
        "--always-on-top",
        "--no-terminal-title",
        $"--window-title={title}",
    ];

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
