using PixelDesktopBridge.Core.Adb;

namespace PixelDesktopBridge.Core.Wallpapers;

/// <summary>
/// Shows a picture behind the windows of one display, in front of Android's own wallpaper, which stays as it is. The picture exists
/// only in the memory of the phone and is gone when this object is disposed or the computer goes away.
/// </summary>
internal sealed class DesktopWallpaper : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly PhoneHelper _helper;

    private DesktopWallpaper(PhoneHelper helper) => _helper = helper;

    public Task Ended => _helper.Ended;

    public static async Task<DesktopWallpaper> StartAsync(AdbClient adb, string serial, string program, int display, CancellationToken cancellationToken) =>
        new(await PhoneHelper.StartAsync(adb, serial, program, "DesktopWallpaper", display, cancellationToken).ConfigureAwait(false));

    public Task ShowAsync(byte[] picture, CancellationToken cancellationToken) =>
        _helper.AskAsync("picture " + Convert.ToBase64String(picture), Timeout, null, cancellationToken);

    public ValueTask DisposeAsync() => _helper.DisposeAsync();
}
