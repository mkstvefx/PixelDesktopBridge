namespace PixelDesktopBridge.Core.Diagnostics;

/// <summary>
/// Keeps what identifies a person or a phone out of logs and reports: the serial number, which is all that is needed to track a
/// phone, and the name of the Windows user, which is part of every path below the profile.
/// </summary>
public sealed class Redactor
{
    private const int ShortestSecret = 4;

    private readonly Lock _lock = new();

    /// <summary>Longest first, so that no part of a longer one is left over.</summary>
    private KeyValuePair<string, string>[] _secrets = [];

    /// <summary>From now on every appearance of the text is replaced.</summary>
    public void Hide(string? secret, string replacement)
    {
        // Something as short as "a" would only make the log unreadable.
        if (secret is null || secret.Trim().Length < ShortestSecret)
        {
            return;
        }

        lock (_lock)
        {
            if (_secrets.All(s => s.Key != secret))
            {
                _secrets = [.. _secrets.Append(new(secret, replacement)).OrderByDescending(s => s.Key.Length)];
            }
        }
    }

    public string Clean(string text)
    {
        foreach ((string secret, string replacement) in _secrets)
        {
            text = text.Replace(secret, replacement, StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }
}
