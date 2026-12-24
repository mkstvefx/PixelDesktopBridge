using System.Collections;
using Microsoft.UI.Xaml;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App;

/// <summary>Small decisions the markup has to make.</summary>
public static class Show
{
    public static bool IsThere(string? text) => !string.IsNullOrEmpty(text);

    public static Visibility IfThere(string? text) => When(IsThere(text));

    public static Visibility IfAny(IEnumerable? list) => When(list is not null && list.Cast<object>().Any());

    public static Visibility When(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Unless(bool condition) => When(!condition);

    /// <summary>While the phone waits to be unlocked, the large button is for unlocking and stopping needs one of its own.</summary>
    public static Visibility WhenUnlocking(Situation? situation) => When(situation?.Action == MainAction.Unlock);

    public static Visibility IfGood(Tone tone) => When(tone == Tone.Good);

    public static Visibility IfAttention(Tone tone) => When(tone == Tone.Attention);

    public static Visibility IfProblem(Tone tone) => When(tone == Tone.Problem);
}
