using System.Buffers;

namespace PixelDesktopBridge.Core.Adb;

/// <summary>Helpers that keep data from being interpreted as shell syntax on the phone.</summary>
public static class ShellText
{
    private static readonly SearchValues<char> PackageCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._");

    /// <summary>Wraps a value in single quotes, the only POSIX quoting without special characters inside.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>True for a syntactically valid Android package name.</summary>
    public static bool IsPackageName(string value) =>
        value.Length is > 2 and <= 255
        && value.Contains('.', StringComparison.Ordinal)
        && !value.AsSpan().ContainsAnyExcept(PackageCharacters)
        && char.IsAsciiLetter(value[0])
        && !value.Contains("..", StringComparison.Ordinal)
        && value[^1] != '.';
}
