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
        { "INFO: Texture (D3D11VA): 1664x848", new ClientMessage.PictureSize(1664, 848) },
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

    [Theory]
    [InlineData(@"INFO: Request to push D:\Taxes 2025\claim to refund.pdf", "INFO: Request to push <file>")]
    [InlineData(@"INFO: Request to install D:\game.apk", "INFO: Request to install <file>")]
    [InlineData(@"INFO: Pushing D:\claim to refund.pdf...", "INFO: Pushing <file>")]
    [InlineData(@"INFO: Installing D:\game.apk...", "INFO: Installing <file>")]
    [InlineData(@"INFO: D:\claim to refund.pdf successfully pushed to /sdcard/Download/", "INFO: <file> successfully pushed to /sdcard/Download/")]
    [InlineData(@"INFO: D:\game.apk successfully installed", "INFO: <file> successfully installed")]
    [InlineData(@"ERROR: Failed to push D:\claim to refund.pdf to /sdcard/Download/", "ERROR: Failed to push <file> to /sdcard/Download/")]
    [InlineData(@"ERROR: Failed to install D:\game.apk", "ERROR: Failed to install <file>")]
    [InlineData(@"D:\claim to refund.pdf: 1 file pushed, 0 skipped. 31.2 MB/s (814 bytes in 0.000s)", "<file>: 1 file pushed, 0 skipped. 31.2 MB/s (814 bytes in 0.000s)")]
    [InlineData(@"adb: error: cannot stat 'D:\claim to refund.pdf': No such file or directory", "adb: error: cannot stat '<file>': No such file or directory")]
    [InlineData("ERROR: Server connection failed", "ERROR: Server connection failed")]
    [InlineData("INFO: Texture: 1920x1080", "INFO: Texture: 1920x1080")]
    public void Names_no_files_that_were_dropped_on_the_window(string line, string expected) => Assert.Equal(expected, ClientMessage.WithoutFileNames(line));
}
