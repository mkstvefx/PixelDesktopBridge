using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App.Pages;

/// <summary>The wallpaper of the desktop and the pictures of the phone it can be chosen from.</summary>
public sealed partial class WallpaperPage : UserControl
{
    public WallpaperPage(AppViewModel app)
    {
        Wallpaper = app.Wallpaper;
        InitializeComponent();
    }

    public WallpaperViewModel Wallpaper { get; }

    private void OnPictureClicked(object sender, ItemClickEventArgs args)
    {
        if (Wallpaper.ChooseCommand.CanExecute(args.ClickedItem))
        {
            Wallpaper.ChooseCommand.Execute(args.ClickedItem);
        }
    }
}
