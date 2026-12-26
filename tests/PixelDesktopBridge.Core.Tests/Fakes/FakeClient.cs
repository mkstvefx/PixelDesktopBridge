using PixelDesktopBridge.Core.Client;

namespace PixelDesktopBridge.Core.Tests.Fakes;

/// <summary>The test's end of a running tests/FakeScrcpy process.</summary>
internal sealed class FakeClient(IReadOnlyList<string> arguments, Func<string, Task> send)
{
    private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _logged = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>An installation whose client is tests/FakeScrcpy.</summary>
    public static ClientInstallation Installation { get; } = new(
        Path.Combine(AppContext.BaseDirectory, "FakeScrcpy" + (OperatingSystem.IsWindows() ? ".exe" : "")),
        Path.Combine(AppContext.BaseDirectory, "FakeScrcpy.dll"),
        Path.Combine(AppContext.BaseDirectory, "FakeScrcpy.dll"));

    public IReadOnlyList<string> Arguments { get; } = arguments;

    /// <summary>Completes when the process has ended.</summary>
    public Task Gone => _gone.Task;

    /// <summary>Completes when the phone has noticed that.</summary>
    public Task Logged => _logged.Task;

    public bool IsForPhoneScreen => Arguments.Contains("--display-id=0");

    public Task PrintAsync(string line) => SendAsync("out " + line);

    public Task PrintErrorAsync(string line) => SendAsync("err " + line);

    public Task ExitAsync(int code) => SendAsync($"exit {code}");

    /// <summary>From now on the process does not react to the request to close.</summary>
    public Task BecomeStubbornAsync() => SendAsync("stubborn");

    /// <summary>Value of an option such as "--window-title".</summary>
    public string? Option(string name) => Arguments.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];

    internal void SetGone() => _gone.TrySetResult();

    internal void SetLogged() => _logged.TrySetResult();

    private async Task SendAsync(string line)
    {
        try
        {
            await send(line);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // It has already ended.
        }
    }
}
