using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Session;

public class SizeWatchTests
{
    private readonly Clock _clock = new();
    private readonly SizeWatch _watch;

    public SizeWatchTests() => _watch = new SizeWatch(TimeSpan.FromSeconds(3), _clock);

    [Fact]
    public void A_desktop_that_kept_the_size_of_the_full_screen_is_noticed_once()
    {
        // As it happened: back to a window right after a late picture of that size.
        _watch.See((1650, 860));
        _clock.Pass(4);

        Assert.True(Look(1920, 1080));
        _clock.Pass(5);
        Assert.False(Look(1920, 1080));
    }

    [Fact]
    public void It_is_noticed_again_after_the_desktop_had_followed()
    {
        _watch.See((1650, 860));
        _clock.Pass(4);
        Assert.True(Look(1920, 1080));
        Assert.False(Look(1650, 860));

        Assert.True(Look(1920, 1080));
    }

    [Fact]
    public void The_same_mistake_is_noticed_again_after_the_window_has_changed()
    {
        // As it happened: the full screen, a window for a moment, the full screen, and the desktop had missed the last change both times.
        _watch.See((1920, 1080));
        _clock.Pass(4);
        Assert.True(Look(1666, 898));

        _watch.See((1650, 860));
        _clock.Pass(1);
        _watch.See((1920, 1080));
        _clock.Pass(4);

        Assert.True(Look(1666, 898));
    }

    [Fact]
    public void Repeating_the_size_is_not_a_change_of_the_window()
    {
        _watch.See((1650, 860));
        _clock.Pass(4);
        Assert.True(Look(1920, 1080));

        _watch.See((1650, 859));
        _watch.See((1650, 860));
        _clock.Pass(4);

        Assert.False(Look(1920, 1080));
    }

    [Fact]
    public void A_window_that_is_being_resized_is_left_alone()
    {
        for (int width = 1600; width > 1000; width -= 100)
        {
            _watch.See((width, 860));
            _clock.Pass(2);
            Assert.False(Look(1650, 860));
        }
    }

    [Fact]
    public void An_answer_from_before_the_change_does_not_count()
    {
        _watch.See((1650, 860));
        long asked = _clock.GetTimestamp();
        _clock.Pass(10);

        Assert.False(_watch.HasMissedChange(Desktop(1920, 1080), asked));
    }

    [Theory]
    [InlineData(1648, 848)]
    [InlineData(1650, 858)]
    public void Rounding_for_the_video_is_not_a_missed_change(int width, int height)
    {
        _watch.See((1650, 860));
        _clock.Pass(4);

        Assert.False(Look(width, height));
    }

    [Fact]
    public void Without_a_window_or_a_size_there_is_nothing_to_compare()
    {
        _clock.Pass(4);
        Assert.False(Look(1920, 1080));

        _watch.See((1650, 860));
        _clock.Pass(4);
        Assert.False(Look(0, 0));

        _watch.See(null); // minimized
        _clock.Pass(4);
        Assert.False(Look(1920, 1080));
    }

    private bool Look(int width, int height) => _watch.HasMissedChange(Desktop(width, height), _clock.GetTimestamp());

    private static PhoneDisplay Desktop(int width, int height) => new() { Id = 6, Name = "PixelDesktopBridge", Type = "VIRTUAL", Width = width, Height = height };

    private sealed class Clock : TimeProvider
    {
        private long _now = 1;

        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => _now;

        public void Pass(int seconds) => _now += seconds;
    }
}
