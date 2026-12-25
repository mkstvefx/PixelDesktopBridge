using System.Globalization;
using System.Text;
using PixelDesktopBridge.Core.Adb;

namespace PixelDesktopBridge.Core.Wallpapers;

/// <summary>A picture in the phone's gallery.</summary>
public sealed record PhonePicture(long Id, int Width, int Height, string Name);

/// <summary>Reads the pictures in the phone's gallery. It cannot change them.</summary>
public sealed class Gallery : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly PhoneHelper _helper;
    private readonly SemaphoreSlim _asking = new(1, 1);

    private Gallery(PhoneHelper helper) => _helper = helper;

    /// <param name="adb">Connection to the phone.</param>
    /// <param name="serial">Serial number of the phone.</param>
    /// <param name="program">See <see cref="Client.ClientInstallation.ServerPath"/>.</param>
    /// <param name="cancellationToken">Gives up.</param>
    public static async Task<Gallery> OpenAsync(AdbClient adb, string serial, string program, CancellationToken cancellationToken = default) =>
        new(await PhoneHelper.StartAsync(adb, serial, program, "Gallery", null, cancellationToken).ConfigureAwait(false));

    /// <summary>Some of the pictures, the newest first.</summary>
    public async Task<IReadOnlyList<PhonePicture>> ListAsync(int offset, int count, CancellationToken cancellationToken = default)
    {
        var pictures = new List<PhonePicture>();
        await AskAsync(
            string.Create(CultureInfo.InvariantCulture, $"list {offset} {count}"),
            line =>
            {
                if (Parse(line) is { } picture)
                {
                    pictures.Add(picture);
                }
            },
            cancellationToken).ConfigureAwait(false);
        return pictures;
    }

    /// <summary>A picture for an overview, as a JPEG file.</summary>
    public Task<byte[]> ReadSmallAsync(long id, CancellationToken cancellationToken = default) => ReadAsync("small", id, cancellationToken);

    /// <summary>A picture large enough to fill a screen, as a JPEG file.</summary>
    public Task<byte[]> ReadLargeAsync(long id, CancellationToken cancellationToken = default) => ReadAsync("large", id, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _helper.DisposeAsync().ConfigureAwait(false);
        _asking.Dispose();
    }

    internal static PhonePicture? Parse(string line)
    {
        string[] parts = line.Split(' ');
        if (parts is not ["picture", var id, var width, var height, var name]
            || !long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long number)
            || !int.TryParse(width, NumberStyles.None, CultureInfo.InvariantCulture, out int w)
            || !int.TryParse(height, NumberStyles.None, CultureInfo.InvariantCulture, out int h))
        {
            return null;
        }

        byte[] text = new byte[name.Length];
        return Convert.TryFromBase64String(name, text, out int length) ? new(number, w, h, Encoding.UTF8.GetString(text, 0, length)) : null;
    }

    private async Task<byte[]> ReadAsync(string size, long id, CancellationToken cancellationToken)
    {
        using var picture = new MemoryStream();
        byte[] part = new byte[64 * 1024];
        await AskAsync(
            string.Create(CultureInfo.InvariantCulture, $"{size} {id}"),
            line =>
            {
                if (line.StartsWith("part ", StringComparison.Ordinal) && picture.Length <= WallpaperStore.LargestFile
                    && Convert.TryFromBase64Chars(line.AsSpan(5), part, out int length))
                {
                    picture.Write(part, 0, length);
                }
            },
            cancellationToken).ConfigureAwait(false);
        byte[] data = picture.ToArray();
        return WallpaperStore.IsPicture(data) ? data : throw new AdbException(AdbFailure.Protocol, "The phone did not send a picture.");
    }

    private async Task AskAsync(string command, Action<string> onLine, CancellationToken cancellationToken)
    {
        await _asking.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Not interrupted half-way: the rest of an answer would be taken for that to the next command.
            await _helper.AskAsync(command, Timeout, onLine, CancellationToken.None).ConfigureAwait(false);
        }
        catch (AdbException e) when (e.Failure == AdbFailure.Timeout)
        {
            await _helper.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            _asking.Release();
        }
    }
}
