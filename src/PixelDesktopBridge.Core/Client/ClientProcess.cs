using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using PixelDesktopBridge.Core.Adb;

namespace PixelDesktopBridge.Core.Client;

/// <summary>Why a client has ended.</summary>
public enum ClientEnd
{
    /// <summary>Somebody closed the window.</summary>
    Closed,

    /// <summary>The phone went away, or the part of the client that runs on it.</summary>
    Disconnected,

    /// <summary>The client gave up or crashed.</summary>
    Failed,
}

/// <param name="End">What happened.</param>
/// <param name="ExitCode">Exit code of the process.</param>
/// <param name="Errors">The last errors the client has reported, oldest first.</param>
public sealed record ClientExit(ClientEnd End, int ExitCode, IReadOnlyList<string> Errors)
{
    /// <summary>
    /// True if Windows could not play sound, for example because it has no output for it. scrcpy then ends, although the picture is fine.
    /// </summary>
    public bool FailedToPlaySound => End == ClientEnd.Failed && Errors.Any(e =>
        e.StartsWith("Could not open audio device", StringComparison.Ordinal)
        || e.StartsWith("Could not resume audio device", StringComparison.Ordinal)
        || e.StartsWith("Could not set audio output buffer", StringComparison.Ordinal)
        || e.StartsWith("Could not initialize SDL audio", StringComparison.Ordinal));
}

/// <summary>One running scrcpy window.</summary>
internal sealed partial class ClientProcess : IAsyncDisposable
{
    private const int RememberedErrors = 6;

    private readonly Process _process;
    private readonly ProcessGroup _group;
    private readonly ILogger _logger;
    private readonly Queue<string> _errors = new();
    private readonly TaskCompletionSource<int> _display = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _firstPicture = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _killed;

    private ClientProcess(Process process, ProcessGroup group, ILogger logger)
    {
        _process = process;
        _group = group;
        _logger = logger;
        Task output = ReadAsync(process.StandardOutput);
        Task errors = ReadAsync(process.StandardError);
        Exited = WaitAsync(output, errors);
    }

    /// <summary>Raised on a background thread for everything the client reports.</summary>
    public event Action<ClientMessage>? Reported;

    /// <summary>Completes with the number of the display Android has created. Cancelled if the client ends before.</summary>
    public Task<int> Display => _display.Task;

    /// <summary>Completes when the window shows something. Cancelled if the client ends before.</summary>
    public Task FirstPicture => _firstPicture.Task;

    /// <summary>Completes when the process has ended. Never fails.</summary>
    public Task<ClientExit> Exited { get; }

    /// <summary>The client's window, or zero while there is none. Always zero on systems other than Windows.</summary>
    public nint Window
    {
        get
        {
            if (Exited.IsCompleted)
            {
                return 0;
            }

            try
            {
                _process.Refresh();
                return _process.MainWindowHandle;
            }
            catch (InvalidOperationException)
            {
                return 0; // It has just ended.
            }
        }
    }

    /// <summary>Throws <see cref="Win32Exception"/> if the program cannot be started.</summary>
    public static ClientProcess Start(ClientInstallation installation, IReadOnlyList<string> arguments, int adbPort, ILogger logger)
    {
        var start = new ProcessStartInfo(installation.ClientPath, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        AdbServer.Harden(start.Environment);
        start.Environment["ADB"] = installation.AdbPath;
        start.Environment["ANDROID_ADB_SERVER_PORT"] = adbPort.ToString(CultureInfo.InvariantCulture);
        start.Environment["SCRCPY_SERVER_PATH"] = installation.ServerPath;
        start.Environment.Remove("ANDROID_SERIAL");

        var group = new ProcessGroup();
        Process? process = null;
        try
        {
            process = Process.Start(start) ?? throw new Win32Exception("The process did not start.");
            group.Add(process);
            LogStarted(logger, process.Id);
            return new ClientProcess(process, group, logger);
        }
        catch
        {
            group.Dispose();
            process?.Dispose();
            throw;
        }
    }

    /// <summary>Closes the window like a person would, and ends the process if it does not react.</summary>
    public async Task<ClientExit> CloseAsync(TimeSpan patience)
    {
        if (!Exited.IsCompleted)
        {
            try
            {
                RequestClose();
                return await Exited.WaitAsync(patience).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                LogKilled(_logger, _process.Id);
                Kill();
            }
        }

        return await Exited.ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Kill();
        await Exited.ConfigureAwait(false);
        _group.Dispose();
        _process.Dispose();
    }

    private void RequestClose()
    {
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                _ = SendSignal(_process.Id, 15);
                return;
            }

            _process.Refresh();
            if (!_process.CloseMainWindow())
            {
                Kill(); // There is no window yet, so nothing that could be closed in an orderly way.
            }
        }
        catch (InvalidOperationException)
        {
            // It has just ended.
        }
    }

    private void Kill()
    {
        if (Exited.IsCompleted)
        {
            return;
        }

        _killed = true;
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException)
        {
            // It has just ended.
        }
    }

    private async Task<ClientExit> WaitAsync(Task output, Task errors)
    {
        await _process.WaitForExitAsync().ConfigureAwait(false);

        // The last words are usually still on their way. Do not wait for the end of the streams: programs the client has started
        // may live longer and keep them open.
        await Task.WhenAny(Task.WhenAll(output, errors), Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(false);
        int code = _process.ExitCode;
        ClientEnd end = code switch
        {
            0 => ClientEnd.Closed,
            2 => ClientEnd.Disconnected,
            _ => _killed ? ClientEnd.Closed : ClientEnd.Failed,
        };
        ClientExit exit;
        lock (_errors)
        {
            exit = new ClientExit(end, code, [.. _errors]);
        }

        LogExited(_logger, _process.Id, end, code);
        _display.TrySetCanceled();
        _firstPicture.TrySetCanceled();
        return exit;
    }

    private async Task ReadAsync(StreamReader reader)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                Handle(ClientMessage.WithoutFileNames(line.TrimEnd()));
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The process and its streams are gone.
        }
    }

    private void Handle(string line)
    {
        ClientMessage? message = ClientMessage.Parse(line);
        if (message is not ClientMessage.FrameRate && line.Length > 0)
        {
            LogOutput(_logger, line);
        }

        switch (message)
        {
            case null:
                return;
            case ClientMessage.DisplayCreated display:
                _display.TrySetResult(display.Id);
                break;
            case ClientMessage.PictureSize:
            case ClientMessage.FrameRate { FramesPerSecond: > 0 }: // proves it just as well, whatever the first message looks like
                _firstPicture.TrySetResult();
                break;
            case ClientMessage.Error error:
                lock (_errors)
                {
                    _errors.Enqueue(error.Text);
                    if (_errors.Count > RememberedErrors)
                    {
                        _errors.Dequeue();
                    }
                }

                break;
            default:
                break;
        }

        Reported?.Invoke(message);
    }

    [LibraryImport("libc", EntryPoint = "kill")]
    private static partial int SendSignal(int process, int signal);

    [LoggerMessage(LogLevel.Information, "Client {ProcessId} started.")]
    private static partial void LogStarted(ILogger logger, int processId);

    [LoggerMessage(LogLevel.Information, "Client {ProcessId} ended: {End} (exit code {ExitCode}).")]
    private static partial void LogExited(ILogger logger, int processId, ClientEnd end, int exitCode);

    [LoggerMessage(LogLevel.Warning, "Client {ProcessId} did not close in time and was ended.")]
    private static partial void LogKilled(ILogger logger, int processId);

    [LoggerMessage(LogLevel.Debug, "client: {Line}")]
    private static partial void LogOutput(ILogger logger, string line);
}
