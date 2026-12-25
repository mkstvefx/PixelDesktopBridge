using Microsoft.Extensions.Logging.Abstractions;
using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Wallpapers;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Wallpapers;

public sealed class WallpaperStoreTests : IDisposable
{
    private static readonly byte[] Picture = FakePhone.FileOf(1);
    private static readonly byte[] Usual = WallpaperStore.ReadDefault();
    private readonly string _folder = Directory.CreateTempSubdirectory("pdb-wallpaper-").FullName;

    private string File => Path.Combine(_folder, "data", "wallpaper.jpg");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Comes_with_a_picture_of_its_own()
    {
        Assert.True(WallpaperStore.IsPicture(Usual));
        Assert.False(Open().IsChosen);
        Assert.Equal(Usual, Open().Read());
    }

    [Fact]
    public void Is_still_there_after_a_restart()
    {
        WallpaperStore store = Open();
        int changes = 0;
        store.Changed += (_, _) => changes++;

        store.Choose(Picture);

        Assert.Equal(1, changes);
        Assert.True(Open().IsChosen); // the application or Windows has been started again
        Assert.Equal(Picture, Open().Read());
        Assert.Equal([File], Directory.GetFiles(Path.GetDirectoryName(File)!));
    }

    [Fact]
    public void Can_be_reset()
    {
        WallpaperStore store = Open();
        store.Choose(Picture);
        int changes = 0;
        store.Changed += (_, _) => changes++;

        store.Reset();

        Assert.Equal(1, changes);
        Assert.False(store.IsChosen);
        Assert.Equal(Usual, Open().Read());
    }

    [Fact]
    public void Refuses_what_is_not_a_picture()
    {
        WallpaperStore store = Open();
        store.Choose(Picture);

        Assert.Throws<InvalidDataException>(() => store.Choose("<html>"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => store.Choose(Picture[..^1]));

        Assert.Equal(Picture, store.Read());
    }

    [Fact]
    public void A_damaged_file_leads_to_the_usual_picture()
    {
        Open().Choose(Picture);
        System.IO.File.WriteAllBytes(File, Picture[..500]);

        Assert.False(Open().IsChosen);
        Assert.Equal(Usual, Open().Read());
    }

    private WallpaperStore Open() => new(File, NullLogger<WallpaperStore>.Instance);
}
