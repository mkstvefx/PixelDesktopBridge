using System.Globalization;
using System.Text.RegularExpressions;

namespace PixelDesktopBridge.Core.Client;

/// <summary>Something the client reports on its standard output, reduced to what matters here.</summary>
internal abstract partial record ClientMessage
{
    /// <summary>Android has created the display.</summary>
    public sealed record DisplayCreated(int Id) : ClientMessage;

    /// <summary>This Android has no displays for a desktop that a program can create. The display it has created is an ordinary one.</summary>
    public sealed record NoDesktopDisplays : ClientMessage;

    /// <summary>The first picture has arrived, or the picture has a new size.</summary>
    public sealed record PictureSize(int Width, int Height) : ClientMessage;

    public sealed record FrameRate(int FramesPerSecond) : ClientMessage;

    /// <summary>What draws the window, for example "direct3d11".</summary>
    public sealed record Renderer(string Name) : ClientMessage;

    /// <summary>What decodes the video, for example "d3d11va". Null for the processor.</summary>
    public sealed record Decoder(string? Name) : ClientMessage;

    public sealed record Error(string Text) : ClientMessage;

    /// <summary>
    /// Files that are dropped on the window are copied to the phone, and both scrcpy and adb report that with the path of the file.
    /// Which files these are is nobody's business. What became of them is worth knowing.
    /// </summary>
    public static string WithoutFileNames(string line) => FileName().Replace(line, "<file>");

    /// <summary>Returns null for lines that carry nothing of interest.</summary>
    public static ClientMessage? Parse(string line)
    {
        Match match = LogLine().Match(line);
        if (!match.Success)
        {
            return null;
        }

        string text = match.Groups["text"].Value;
        if (match.Groups["level"].Value == "ERROR")
        {
            return new Error(text);
        }

        if (match.Groups["server"].Success)
        {
            return DisplayText().Match(text) is { Success: true } display ? new DisplayCreated(Number(display.Groups["id"]))
                : text.StartsWith("This Android does not know virtual displays for its desktop", StringComparison.Ordinal) ? new NoDesktopDisplays()
                : null;
        }

        if (SizeText().Match(text) is { Success: true } size)
        {
            return new PictureSize(Number(size.Groups["w"]), Number(size.Groups["h"]));
        }

        if (FramesText().Match(text) is { Success: true } frames)
        {
            return new FrameRate(Number(frames.Groups["fps"]));
        }

        const string RendererPrefix = "Renderer: ";
        const string DecoderPrefix = "Video decoding: ";
        return text switch
        {
            _ when text.StartsWith(RendererPrefix, StringComparison.Ordinal) => new Renderer(text[RendererPrefix.Length..]),
            _ when text.StartsWith(DecoderPrefix, StringComparison.Ordinal) => new Decoder(text[DecoderPrefix.Length..]),
            _ when text.Contains("using software decoding", StringComparison.OrdinalIgnoreCase) => new Decoder(null),
            _ => null,
        };
    }

    [GeneratedRegex("""^(?<server>\[server\] )?(?<level>VERBOSE|DEBUG|INFO|WARN|ERROR): (?<text>.*)$""", RegexOptions.CultureInvariant)]
    private static partial Regex LogLine();

    // New display: 1920x1080/160 (id=2)
    [GeneratedRegex("""^New display: .*\(id=(?<id>[0-9]{1,9})\)$""", RegexOptions.CultureInvariant)]
    private static partial Regex DisplayText();

    // Texture: 1920x1080      Texture (D3D11VA): 1664x848, if the graphics card decodes the video
    [GeneratedRegex("""^Texture(?: \([^()]{1,40}\))?: (?<w>[0-9]{1,5})x(?<h>[0-9]{1,5})$""", RegexOptions.CultureInvariant)]
    private static partial Regex SizeText();

    // 60 fps (+3 frames skipped)
    [GeneratedRegex("""^(?<fps>[0-9]{1,5}) fps\b""", RegexOptions.CultureInvariant)]
    private static partial Regex FramesText();

    // INFO: Request to push C:\a.pdf      INFO: Pushing C:\a.pdf...      INFO: C:\a.pdf successfully pushed to /sdcard/Download/
    // ERROR: Failed to push C:\a.pdf to /sdcard/Download/      C:\a.pdf: 1 file pushed, 0 skipped.      adb: error: cannot stat 'C:\a.pdf'
    [GeneratedRegex(
        """
        (?<=^INFO:\ Request\ to\ (push|install)\ ).+
        | (?<=^INFO:\ (Pushing|Installing)\ ).+
        | (?<=^INFO:\ ).+(?=\ successfully\ (pushed|installed))
        | (?<=^ERROR:\ Failed\ to\ install\ ).+
        | (?<=^ERROR:\ Failed\ to\ push\ ).+(?=\ to\ )
        | ^.+(?=:\ \d+\ files?\ pushed)
        | (?<=^adb:.*')[^']+(?=')
        """,
        RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex FileName();

    private static int Number(Group group) => int.Parse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
}
