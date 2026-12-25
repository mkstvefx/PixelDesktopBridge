using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Wallpapers;
using Xunit;

namespace PixelDesktopBridge.Presentation.Tests;

/// <summary>The page Wallpaper.</summary>
public sealed class WallpaperTests : AppTest
{
    [Fact]
    public async Task A_picture_of_the_phone_becomes_the_wallpaper_of_the_desktop_only()
    {
        await Ui;
        Phone.Pictures.AddRange([new(12, 4080, 3072, "Lake.jpg"), new(7, 1008, 2244, "")]);
        Assert.False(App.Wallpaper.ShowPicturesCommand.CanExecute(null));
        Assert.Equal("Connect your phone to choose one of its pictures.", App.Wallpaper.Hint);
        await OpenDesktopAsync();
        await UntilAsync(() => Phone.DesktopPicture is not null);
        byte[] original = App.Wallpaper.Current;

        await App.Wallpaper.ShowPicturesCommand.ExecuteAsync(null);

        Assert.Equal(["Lake.jpg", "Picture"], App.Wallpaper.Pictures.Select(p => p.Name));
        Assert.False(App.Wallpaper.HasMore);
        await UntilAsync(() => App.Wallpaper.Pictures.All(p => p.Preview is not null));

        await App.Wallpaper.ChooseCommand.ExecuteAsync(App.Wallpaper.Pictures[0]);

        await UntilAsync(() => Phone.DesktopPicture!.SequenceEqual(FakePhone.FileOf(12)));
        Assert.True(App.Wallpaper.IsChosen);
        Assert.Equal(FakePhone.FileOf(12), App.Wallpaper.Current);
        Assert.Equal("the phone's own", Phone.Wallpaper);

        await App.Wallpaper.ResetCommand.ExecuteAsync(null);

        await UntilAsync(() => Phone.DesktopPicture!.SequenceEqual(original));
        Assert.False(App.Wallpaper.ResetCommand.CanExecute(null));
        Assert.Null(App.Notice);
    }

    [Fact]
    public async Task Many_pictures_come_in_portions()
    {
        await Ui;
        Phone.Pictures.AddRange(Enumerable.Range(1, 70).Select(i => new PhonePicture(i, 100, 100, $"{i}.jpg")));
        await ConnectAsync();

        await App.Wallpaper.ShowPicturesCommand.ExecuteAsync(null);
        Assert.Equal((60, true), (App.Wallpaper.Pictures.Count, App.Wallpaper.HasMore));
        await App.Wallpaper.ShowMoreCommand.ExecuteAsync(null);

        Assert.Equal((70, false), (App.Wallpaper.Pictures.Count, App.Wallpaper.HasMore));
        Assert.Equal(70, App.Wallpaper.Pictures.Select(p => p.Name).Distinct().Count());
    }

    [Fact]
    public async Task A_picture_that_has_been_deleted_is_reported()
    {
        await Ui;
        Phone.Pictures.Add(new(12, 4080, 3072, "Lake.jpg"));
        await ConnectAsync();
        await App.Wallpaper.ShowPicturesCommand.ExecuteAsync(null);
        await UntilAsync(() => App.Wallpaper.Pictures[0].Preview is not null);
        Phone.Pictures.Clear();

        await App.Wallpaper.ChooseCommand.ExecuteAsync(App.Wallpaper.Pictures[0]);

        Assert.Contains("FileNotFoundException", App.Notice, StringComparison.Ordinal);
        Assert.False(App.Wallpaper.IsChosen);
        await App.Wallpaper.ShowPicturesCommand.ExecuteAsync(null);
        Assert.Equal("There are no pictures on the phone.", App.Wallpaper.Hint);
    }

    [Fact]
    public async Task A_desktop_with_the_wrong_wallpaper_is_mentioned()
    {
        await Ui;
        Phone.RefusesDesktopPicture = "java.lang.SecurityException";

        await OpenDesktopAsync();

        await UntilAsync(() => App.Wallpaper.IsMissing);
        await App.StopDesktopCommand.ExecuteAsync(null);
        await UntilAsync(() => !App.Wallpaper.IsMissing);
    }
}
