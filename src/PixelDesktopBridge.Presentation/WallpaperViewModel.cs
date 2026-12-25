using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Wallpapers;

namespace PixelDesktopBridge.Presentation;

/// <summary>A picture in the phone's gallery.</summary>
public sealed partial class PictureViewModel(PhonePicture picture) : ObservableObject
{
    /// <summary>What a screen reader says.</summary>
    public string Name { get; } = picture.Name.Length > 0 ? picture.Name : "Picture";

    /// <summary>The picture itself as a small JPEG file. Null until it has arrived.</summary>
    [ObservableProperty]
    public partial byte[]? Preview { get; internal set; }

    internal long Id => picture.Id;

    /// <summary>Windows takes the name of an entry in a list from here.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// The page "Wallpaper": that of the desktop. It is kept on this computer. The phone's own wallpaper is not touched, and pictures are only
/// read from the phone.
/// </summary>
public sealed partial class WallpaperViewModel : ObservableObject, IAsyncDisposable
{
    /// <summary>So many pictures are read at a time.</summary>
    private const int Batch = 60;

    private readonly AppViewModel _app;
    private readonly Engine _engine;
    private Gallery? _gallery;
    private string? _galleryPhone;
    private CancellationTokenSource? _loading;
    private Task _previews = Task.CompletedTask;

    internal WallpaperViewModel(AppViewModel app, Engine engine)
    {
        _app = app;
        _engine = engine;
        ShowCurrent();
    }

    /// <summary>The wallpaper of the desktop as a JPEG file.</summary>
    [ObservableProperty]
    public partial byte[] Current { get; private set; } = [];

    /// <summary>Whether somebody has chosen it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    public partial bool IsChosen { get; private set; }

    public ObservableCollection<PictureViewModel> Pictures { get; } = [];

    /// <summary>What there is to say about the pictures of the phone.</summary>
    [ObservableProperty]
    public partial string? Hint { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowPicturesCommand), nameof(ShowMoreCommand), nameof(ChooseCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowPicturesCommand), nameof(ShowMoreCommand), nameof(ChooseCommand))]
    public partial bool HasPhone { get; private set; }

    /// <summary>The phone has more pictures than are shown.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowMoreCommand))]
    public partial bool HasMore { get; private set; }

    /// <summary>The open desktop shows Android's wallpaper, because the phone did not accept ours.</summary>
    [ObservableProperty]
    public partial bool IsMissing { get; private set; }

    private bool CanAsk => HasPhone && !IsBusy;

    private bool CanShowMore => CanAsk && HasMore;

    public async ValueTask DisposeAsync() => await CloseGalleryAsync();

    internal void Update(BridgeState state)
    {
        HasPhone = state.Phone is { Device.IsOnline: true, Details.IsStarted: true };
        IsMissing = state.Session?.IsWallpaperMissing == true;
        if (Pictures.Count == 0 && !IsBusy)
        {
            Hint = HasPhone ? null : "Connect your phone to choose one of its pictures.";
        }
    }

    [RelayCommand(CanExecute = nameof(CanAsk))]
    private Task ShowPicturesAsync() => WorkAsync(async phone =>
    {
        await CloseGalleryAsync();
        Pictures.Clear();
        await ReadBatchAsync(phone);
        Hint = Pictures.Count == 0 ? "There are no pictures on the phone." : null;
    });

    [RelayCommand(CanExecute = nameof(CanShowMore))]
    private Task ShowMoreAsync() => WorkAsync(ReadBatchAsync);

    /// <summary>Makes a picture of the phone the wallpaper of the desktop. An open desktop shows it at once.</summary>
    [RelayCommand(CanExecute = nameof(CanAsk))]
    private Task ChooseAsync(PictureViewModel picture) => WorkAsync(async phone =>
    {
        Gallery gallery = await OpenGalleryAsync(phone);
        byte[] file = await gallery.ReadLargeAsync(picture.Id, _app.Closing);
        await Task.Run(() => _engine.Wallpaper.Choose(file));
        ShowCurrent();
    });

    [RelayCommand(CanExecute = nameof(IsChosen))]
    private Task ResetAsync() => _app.TryAsync(() =>
    {
        _engine.Wallpaper.Reset();
        ShowCurrent();
        return Task.CompletedTask;
    });

    private void ShowCurrent()
    {
        Current = _engine.Wallpaper.Read();
        IsChosen = _engine.Wallpaper.IsChosen;
    }

    private Task WorkAsync(Func<string, Task> work) => _app.TryAsync(async () =>
    {
        if (_app.State.Phone is not { } phone)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await work(phone.Device.Serial);
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // The application is closing.
        }
        catch (AdbException e) when (e.Failure != AdbFailure.Rejected)
        {
            // The connection has suffered. The next attempt makes a new one.
            await CloseGalleryAsync();
            throw;
        }
        finally
        {
            IsBusy = false;
        }
    });

    private async Task ReadBatchAsync(string phone)
    {
        Gallery gallery = await OpenGalleryAsync(phone);
        IReadOnlyList<PhonePicture> found = await gallery.ListAsync(Pictures.Count, Batch, _app.Closing);
        HasMore = found.Count == Batch;
        PictureViewModel[] added = [.. found.Select(p => new PictureViewModel(p))];
        foreach (PictureViewModel picture in added)
        {
            Pictures.Add(picture);
        }

        _previews = ReadPreviewsAsync(gallery, added, _previews, _loading!.Token);
    }

    /// <summary>The previews follow one by one, while the page can already be used.</summary>
    private static async Task ReadPreviewsAsync(Gallery gallery, PictureViewModel[] pictures, Task before, CancellationToken cancellationToken)
    {
        await before;
        foreach (PictureViewModel picture in pictures)
        {
            try
            {
                picture.Preview = await gallery.ReadSmallAsync(picture.Id, cancellationToken);
            }
            catch (AdbException e) when (e.Failure is AdbFailure.Rejected or AdbFailure.Protocol)
            {
                // A damaged picture stays grey.
            }
            catch (Exception e) when (e is AdbException or OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task<Gallery> OpenGalleryAsync(string phone)
    {
        if (_gallery is null || _galleryPhone != phone)
        {
            await CloseGalleryAsync();
            _gallery = await Gallery.OpenAsync(_engine.Adb, phone, _engine.Installation.ServerPath, _app.Closing);
            _galleryPhone = phone;
            _loading = CancellationTokenSource.CreateLinkedTokenSource(_app.Closing);
        }

        return _gallery;
    }

    private async Task CloseGalleryAsync()
    {
        if (_gallery is { } gallery)
        {
            _gallery = null;
            await _loading!.CancelAsync();
            await gallery.DisposeAsync();
            await _previews;
            _loading.Dispose();
        }
    }
}
