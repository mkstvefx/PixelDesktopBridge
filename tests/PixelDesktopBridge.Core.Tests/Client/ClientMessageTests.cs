using PixelDesktopBridge.Core.Client;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Client;

/// <summary>Lines as scrcpy 5.2 prints them.</summary>
public sealed class ClientMessageTests
{
    public static TheoryData<string, object?> Lines => new()
    {
        { "[server] INFO: New display: 1920x1080/160 (id=2)", new ClientMessage.DisplayCreated(2) },
        { "INFO: Texture: 1920x1080", new ClientMessage.PictureSize(1920, 1080) },
        { "INFO: 60 fps", new ClientMessage.FrameRate(60) },
        { "INFO: 58 fps (+3 frames skipped)", new ClientMessage.FrameRate(58) },
        { "INFO: Renderer: direct3d11", new ClientMessage.Renderer("direct3d11") },
        { "INFO: Video decoding: d3d11va", new ClientMessage.Decoder("d3d11va") },
        { "INFO: Hardware decoding unavailable; using software decoding", new ClientMessage.Decoder(null) },
        { "ERROR: Server connection failed", new ClientMessage.Error("Server connection failed") },
        { "[server] ERROR: Encoding error: no such codec", new ClientMessage.Error("Encoding error: no such codec") },
        { "WARN: Device disconnected", null },
        { "[server] INFO: Device: [Google] google Pixel 9 Pro XL (Android 17)", null },
        // The phone's own words must not pass for something the client says.
        { "[server] INFO: Texture: 1x1", null },
        { "INFO: New display: 1920x1080/160 (id=2)", null },
        { "C:\\adb.exe: 1 file pushed, 0 skipped.", null },
        { "", null },
    };

    [Theory]
    [MemberData(nameof(Lines))]
    public void Reads_a_line(string line, object? expected) => Assert.Equal(expected, ClientMessage.Parse(line));
}
