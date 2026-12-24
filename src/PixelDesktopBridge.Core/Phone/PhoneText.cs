namespace PixelDesktopBridge.Core.Phone;

/// <summary>
/// Splits what the phone prints into lines. Parts of it are chosen by the apps on the phone, for example the names of their displays, so
/// it can contain anything. The patterns that read a line accept nine digits for a number, which always fit.
/// </summary>
internal static class PhoneText
{
    /// <summary>Android's own lines have a few thousand characters at most. Longer ones would only cost time.</summary>
    internal const int LongestLine = 16 * 1024;

    public static IEnumerable<string> Lines(string output) => output.Split('\n').Where(line => line.Length <= LongestLine);
}
