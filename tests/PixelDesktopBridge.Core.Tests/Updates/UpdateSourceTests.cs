using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Updates;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Updates;

public sealed class UpdateSourceTests : IDisposable
{
    private const string Sum = "5391303be2775c184a68c0552a1c553097d1867db08a29c4be454333ff84622d";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"pdb-update-{Guid.NewGuid():N}");
    private readonly FakeWeb _web = new();
    private readonly UpdateSource _updates;

    public UpdateSourceTests() =>
        _updates = new UpdateSource(_folder, NullLogger<UpdateSource>.Instance, _web, Architecture.X64) { Patience = TimeSpan.FromMilliseconds(500) };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _updates.Clean();
        _updates.Dispose();
    }

    [Theory]
    [InlineData("1.0.0", true)]
    [InlineData("1.0.9", true)]
    [InlineData("1.0.10", false)]
    [InlineData("1.0.11", false)]
    [InlineData("1.1.0", false)]
    [InlineData("1.0.9-dev", true)]
    [InlineData("unknown", false)]
    public async Task Only_a_newer_version_is_an_update(string current, bool isOffered)
    {
        _web.Publish("1.0.10");

        AppUpdate? update = await _updates.FindAsync(current, Token);

        Assert.Equal(isOffered ? new Version(1, 0, 10) : null, update?.Version);
        Assert.Equal(["GET https://github.com/mkstvefx/PixelDesktopBridge/releases/latest/download/SHA256SUMS.txt PixelDesktopBridge"], _web.Requests);
    }

    /// <summary>The list of 1.0.0, as it was published.</summary>
    [Fact]
    public void Reads_the_list_of_a_real_release()
    {
        AppUpdate update = UpdateSource.Parse($"{Sum}  PixelDesktopBridge-1.0.0-x64-setup.exe\r\n", "x64")!;

        Assert.Equal((new Version(1, 0, 0), Sum), (update.Version, update.Sha256));
        Assert.Equal("https://github.com/mkstvefx/PixelDesktopBridge/releases/download/v1.0.0/PixelDesktopBridge-1.0.0-x64-setup.exe", update.Installer.AbsoluteUri);
        Assert.Equal("https://github.com/mkstvefx/PixelDesktopBridge/releases/tag/v1.0.0", update.Page);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>Not Found</html>")]
    [InlineData(Sum + "  PixelDesktopBridge-9.0.0-arm64-setup.exe")]
    [InlineData(Sum + "  SomethingElse-9.0.0-x64-setup.exe")]
    [InlineData(Sum + "  PixelDesktopBridge-9.0.0/../../../evil-x64-setup.exe")]
    [InlineData(Sum + "  ..\\PixelDesktopBridge-9.0.0-x64-setup.exe")]
    [InlineData(Sum + "  PixelDesktopBridge-9.0.0-x64-setup.exe.bat")]
    [InlineData("5391  PixelDesktopBridge-9.0.0-x64-setup.exe")]
    public async Task Anything_else_is_no_update(string list)
    {
        _web.Serve(list);

        await Assert.ThrowsAsync<UpdateException>(() => _updates.FindAsync("1.0.0", Token));
    }

    [Fact]
    public async Task Says_so_without_the_internet()
    {
        var problem = await Assert.ThrowsAsync<UpdateException>(() => _updates.FindAsync("1.0.0", Token));

        Assert.Equal("GitHub could not be reached to look for a new version.", problem.Message);
    }

    [Fact]
    public async Task Downloads_the_installer()
    {
        _web.Publish("1.0.1");
        AppUpdate update = (await _updates.FindAsync("1.0.0", Token))!;

        string installer = await _updates.DownloadAsync(update, cancellationToken: Token);

        Assert.Equal(Path.Combine(_folder, "PixelDesktopBridge-1.0.1-x64-setup.exe"), installer);
        Assert.Equal(FakeWeb.Installer, await File.ReadAllBytesAsync(installer, Token));

        // Once more over the first one, and then away with it.
        await _updates.DownloadAsync(update, cancellationToken: Token);
        _updates.Clean();
        Assert.False(Directory.Exists(_folder));
    }

    /// <summary>More than that keeps the window too busy to show it.</summary>
    [Fact]
    public async Task Reports_every_percent_once()
    {
        _web.Publish("1.0.1");
        AppUpdate update = (await _updates.FindAsync("1.0.0", Token))!;
        var progress = new Reports();

        await _updates.DownloadAsync(update, progress, Token);

        Assert.Equal(Enumerable.Range(0, 101).Select(percent => percent / 100.0), progress);
    }

    [Fact]
    public async Task A_file_that_was_not_published_is_removed()
    {
        _web.Publish("1.0.1", promised: [1, 2, 3]);
        AppUpdate update = (await _updates.FindAsync("1.0.0", Token))!;

        var problem = await Assert.ThrowsAsync<UpdateException>(() => _updates.DownloadAsync(update, cancellationToken: Token));

        Assert.Contains("not the one that was published", problem.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public async Task A_silent_server_is_not_waited_for_forever()
    {
        _web.Publish("1.0.1");
        AppUpdate update = (await _updates.FindAsync("1.0.0", Token))!;
        _web.Gate = new TaskCompletionSource().Task;

        await Assert.ThrowsAsync<UpdateException>(() => _updates.DownloadAsync(update, cancellationToken: Token));
        Assert.False(Directory.Exists(_folder));
    }

    /// <summary>Unlike Progress, it is told in order and at once.</summary>
    private sealed class Reports : List<double>, IProgress<double>
    {
        public void Report(double value) => Add(value);
    }
}
