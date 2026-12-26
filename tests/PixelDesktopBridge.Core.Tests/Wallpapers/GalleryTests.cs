using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Wallpapers;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Wallpapers;

public sealed class GalleryTests : IAsyncDisposable
{
    private readonly FakeEngine _engine = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _engine.DisposeAsync();

    [Fact]
    public async Task Shows_the_pictures_of_the_phone()
    {
        PhonePicture[] pictures = [new(12, 4080, 3072, "Größe 1.jpg"), new(7, 1008, 2244, "Screenshot.png"), new(3, 10, 10, "")];
        _engine.Phone.Pictures.AddRange(pictures);
        await using Gallery gallery = await OpenAsync();

        Assert.Equal(pictures, await gallery.ListAsync(0, 50, Token));
        Assert.Equal(pictures[1..2], await gallery.ListAsync(1, 1, Token));
        Assert.Equal(FakePhone.FileOf(12), await gallery.ReadSmallAsync(12, Token));
        Assert.Equal(FakePhone.FileOf(7), await gallery.ReadLargeAsync(7, Token));
    }

    [Fact]
    public async Task Goes_on_after_a_picture_that_is_gone()
    {
        _engine.Phone.Pictures.Add(new(12, 4080, 3072, "a.jpg"));
        await using Gallery gallery = await OpenAsync();

        AdbException problem = await Assert.ThrowsAsync<AdbException>(() => gallery.ReadLargeAsync(5, Token));

        Assert.Contains("FileNotFoundException", problem.Message, StringComparison.Ordinal);
        Assert.Equal(FakePhone.FileOf(12), await gallery.ReadLargeAsync(12, Token));
    }

    [Theory]
    [InlineData("picture 1 2 3")]
    [InlineData("picture -1 2 3 YQ==")]
    [InlineData("picture 1 2 99999999999 YQ==")]
    [InlineData("picture 1 2 3 ???")]
    [InlineData("WARNING: linker: something")]
    public void Skips_lines_that_make_no_sense(string line) => Assert.Null(Gallery.Parse(line));

    private async Task<Gallery> OpenAsync()
    {
        await _engine.Phone.PlugInAsync();
        return await Gallery.OpenAsync(_engine.Adb, FakePhone.Serial, FakeClient.Installation.ServerPath, Token);
    }
}
