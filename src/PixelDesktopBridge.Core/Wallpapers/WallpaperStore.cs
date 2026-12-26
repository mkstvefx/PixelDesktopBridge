using System.Reflection;
using Microsoft.Extensions.Logging;

namespace PixelDesktopBridge.Core.Wallpapers;

/// <summary>
/// The wallpaper of the desktop. It belongs to this computer: a file next to the settings, or the picture that comes with the
/// application. The wallpaper of the phone is something else, which this application neither reads nor changes.
/// </summary>
public sealed partial class WallpaperStore(string path, ILogger<WallpaperStore> logger)
{
    /// <summary>Far more than any picture from <see cref="Gallery"/> has.</summary>
    internal const int LargestFile = 32 * 1024 * 1024;

    private readonly Lock _lock = new();

    /// <summary>Raised after every change, on the thread that made it.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether somebody has chosen a picture. Otherwise it is the one that comes with the application.</summary>
    public bool IsChosen => TryRead() is not null;

    /// <summary>The picture as a JPEG file.</summary>
    public byte[] Read() => TryRead() ?? ReadDefault();

    /// <summary>Keeps a copy of the picture, so that it does not matter what happens to the original on the phone.</summary>
    public void Choose(byte[] picture)
    {
        if (!IsPicture(picture))
        {
            throw new InvalidDataException("This picture cannot be used.");
        }

        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            // Written to the side first, so that a crash or a full disk leaves the old picture intact.
            string temporary = path + ".new";
            File.WriteAllBytes(temporary, picture);
            File.Move(temporary, path, overwrite: true);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Back to the picture that comes with the application.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            File.Delete(path);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal static byte[] ReadDefault()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("wallpaper.jpg")!;
        byte[] picture = new byte[stream.Length];
        stream.ReadExactly(picture);
        return picture;
    }

    /// <summary>Whether this begins and ends like a JPEG file. What is in between is decoded on the phone.</summary>
    internal static bool IsPicture(ReadOnlySpan<byte> data) =>
        data.Length is > 100 and <= LargestFile && data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) && data.EndsWith((ReadOnlySpan<byte>)[0xFF, 0xD9]);

    private byte[]? TryRead()
    {
        try
        {
            lock (_lock)
            {
                var file = new FileInfo(path);
                if (!file.Exists)
                {
                    return null;
                }

                if (file.Length <= LargestFile && File.ReadAllBytes(path) is { } picture && IsPicture(picture))
                {
                    return picture;
                }
            }

            LogUnreadable("it is damaged");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogUnreadable(e.Message);
        }

        return null;
    }

    [LoggerMessage(LogLevel.Warning, "The chosen wallpaper cannot be read, the usual one is used: {Reason}")]
    private partial void LogUnreadable(string reason);
}
