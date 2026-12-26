using System.Reflection;
using System.Security.Cryptography;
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

    /// <summary>When somebody last chose a picture here or went back to the usual one. Null if that has never happened on this computer.</summary>
    public DateTimeOffset? ChangedAt
    {
        get
        {
            var file = new FileInfo(path);
            return file.Exists ? new DateTimeOffset(file.LastWriteTimeUtc) : null;
        }
    }

    /// <summary>The checksum of the chosen picture, or null for the one that comes with the application.</summary>
    public string? Checksum => TryRead() is { } picture ? ChecksumOf(picture) : null;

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
            Write(picture);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Back to the picture that comes with the application.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            // An empty file says that this was wanted, and since when.
            Write([]);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal static string ChecksumOf(byte[] picture) => Convert.ToHexStringLower(SHA256.HashData(picture));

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

    private void Write(byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Written to the side first, so that a crash or a full disk leaves the old picture intact.
        string temporary = path + ".new";
        File.WriteAllBytes(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }

    private byte[]? TryRead()
    {
        try
        {
            lock (_lock)
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length == 0)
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
