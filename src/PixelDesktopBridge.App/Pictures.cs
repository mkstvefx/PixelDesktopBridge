using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace PixelDesktopBridge.App;

/// <summary>Turns the files that the view models hold into something the markup can show.</summary>
public static class Pictures
{
    /// <summary>No picture is shown larger than this. Decoding it larger would only cost memory.</summary>
    private const int LargestHeight = 540;

    public static ImageSource? Show(byte[]? file)
    {
        if (file is not { Length: > 0 })
        {
            return null;
        }

        var image = new BitmapImage { DecodePixelHeight = LargestHeight };
        _ = LoadAsync(image, file);
        return image;
    }

    private static async Task LoadAsync(BitmapImage image, byte[] file)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(file.AsBuffer());
            stream.Seek(0);
            await image.SetSourceAsync(stream);
        }
        catch (Exception e) when (e is COMException or ArgumentException)
        {
            // Windows cannot read it. The place stays empty.
        }
    }
}
