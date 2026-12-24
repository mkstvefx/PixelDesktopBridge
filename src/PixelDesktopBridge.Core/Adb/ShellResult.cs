namespace PixelDesktopBridge.Core.Adb;

/// <summary>Outcome of a command executed on the phone.</summary>
public sealed record ShellResult(int ExitCode, string Output, string Error)
{
    public bool Succeeded => ExitCode == 0;

    /// <summary>First non-empty line of whichever stream carries the explanation. Used in user-visible errors.</summary>
    public string FirstMessage
    {
        get
        {
            foreach (string text in (ReadOnlySpan<string>)[Error, Output])
            {
                foreach (string line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    return line;
                }
            }

            return $"exit code {ExitCode}";
        }
    }
}
