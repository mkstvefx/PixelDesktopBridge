using PixelDesktopBridge.Core.Phone;

namespace PixelDesktopBridge.Core.Session;

/// <summary>
/// Finds out when the desktop has not followed its window. The client takes a change of the window for the echo of a picture if one of that
/// size has arrived within the last three seconds, and then tells the phone nothing. So whoever changes the size and soon changes it back can
/// be left with a desktop of the wrong size, for good.
/// </summary>
/// <param name="patience">How long the window must have had its size before the phone is expected to have followed.</param>
internal sealed class SizeWatch(TimeSpan patience, TimeProvider time)
{
    /// <summary>The phone makes the desktop a little smaller where the video needs a multiple of up to 16.</summary>
    private const int Rounding = 16;

    private readonly Lock _lock = new();
    private (int Width, int Height)? _window;
    private long _since;
    private ((int Width, int Height) Window, int Width, int Height)? _reported;

    /// <summary>Notes the size of the window's picture, or null while it has none.</summary>
    public void See((int Width, int Height)? window)
    {
        lock (_lock)
        {
            if (_window != window)
            {
                _window = window;
                _since = time.GetTimestamp();
            }

            // Somebody has changed the size since. If the same mistake happens again, it has to be repaired again. The pixel by which the window
            // changes to repeat its size does not count.
            if (_reported is { } reported && window is { } now && !IsAbout(now, reported.Window))
            {
                _reported = null;
            }
        }
    }

    /// <summary>
    /// Whether the desktop has another size than its window, although the window has not changed for a while. True only once until the
    /// window changes: a phone that insists on its own is not asked again and again.
    /// </summary>
    /// <param name="desktop">What the phone has answered.</param>
    /// <param name="asked">When it was asked.</param>
    public bool HasMissedChange(PhoneDisplay desktop, long asked)
    {
        lock (_lock)
        {
            if (_window is not { } window || desktop.Width <= 0 || desktop.Height <= 0 || time.GetElapsedTime(_since, asked) < patience)
            {
                return false;
            }

            if (IsAbout(window, (desktop.Width, desktop.Height)))
            {
                _reported = null;
                return false;
            }

            var missed = (window, desktop.Width, desktop.Height);
            if (_reported == missed)
            {
                return false;
            }

            _reported = missed;
            return true;
        }
    }

    private static bool IsAbout((int Width, int Height) one, (int Width, int Height) other) =>
        Math.Abs(one.Width - other.Width) < Rounding && Math.Abs(one.Height - other.Height) < Rounding;
}
