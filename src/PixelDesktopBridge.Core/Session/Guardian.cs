using System.Reflection;
using Microsoft.Extensions.Logging;
using PixelDesktopBridge.Core.Adb;

namespace PixelDesktopBridge.Core.Session;

/// <summary>What the guardian reports by itself.</summary>
public enum GuardianEvent
{
    /// <summary>Android had switched the panel on; the guardian has switched it off again.</summary>
    PanelRelit,

    /// <summary>Somebody at the phone has switched the panel on. It stays on.</summary>
    PanelOn,

    /// <summary>The phone's power button was pressed, and Android has left it to us, see <see cref="Guardian.SetPowerButtonAsync"/>.</summary>
    PowerButton,
}

/// <summary>
/// The computer's end of guardian.sh, the script on the phone that makes every change to the phone's state and takes it back
/// when the computer goes away. See there for the protocol.
/// </summary>
public sealed partial class Guardian : IAsyncDisposable
{
    /// <summary>Where the script notes on the phone what it has changed. The file exists only until everything is undone.</summary>
    internal const string StateFile = "/data/local/tmp/pixeldesktopbridge.state";

    /// <summary>The script expects a sign of life this often.</summary>
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(2);

    /// <summary>Longest time a command may take. Switching the panel off takes up to three seconds.</summary>
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(12);

    private readonly AdbShellSession _shell;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly Queue<TaskCompletionSource<string>> _waiting = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _reader;
    private Task _pinger = Task.CompletedTask;
    private bool _over;
    private bool _restored;

    private Guardian(AdbShellSession shell, ILogger logger)
    {
        _shell = shell;
        _logger = logger;
        _reader = Task.Run(ReadAsync);
    }

    /// <summary>Raised on a background thread.</summary>
    public event Action<GuardianEvent>? Reported;

    /// <summary>True if the phone still carried changes of a session that never ended properly. They have been undone.</summary>
    public bool HasRecovered { get; private set; }

    /// <summary>
    /// Completes when the connection to the script is over, with true if the script has confirmed that everything is restored.
    /// Without the confirmation it restores by itself, as soon as it notices that the computer is gone.
    /// </summary>
    public Task<bool> Ended => EndedAsync();

    public static async Task<Guardian> StartAsync(AdbClient adb, string serial, ILogger<Guardian> logger, CancellationToken cancellationToken = default)
    {
        AdbShellSession shell = await adb.OpenShellAsync(serial, ReadScript(), cancellationToken).ConfigureAwait(false);
        var guardian = new Guardian(shell, logger);
        try
        {
            await guardian._ready.Task.WaitAsync(ReplyTimeout, cancellationToken).ConfigureAwait(false);
            guardian._pinger = Task.Run(guardian.PingAsync, CancellationToken.None);
            return guardian;
        }
        catch (Exception e)
        {
            await guardian.DisposeAsync().ConfigureAwait(false);
            if (e is TimeoutException)
            {
                throw new AdbException(AdbFailure.Timeout, "The phone did not start the session's helper in time.", e);
            }

            throw;
        }
    }

    /// <summary>
    /// Switches the phone's own screen off or on; everything else keeps running. Returns false if the screen did not go off,
    /// which has then been left as it was.
    /// </summary>
    public async Task<bool> SetPanelAsync(bool on, CancellationToken cancellationToken = default) =>
        await SendAsync(on ? "panel on" : "panel off", cancellationToken).ConfigureAwait(false) == (on ? "ok panel on" : "ok panel off");

    /// <summary>Changes one of the phone's settings until the session ends. Returns false if Android refused.</summary>
    public async Task<bool> SetAsync(string settingsNamespace, string key, string value, CancellationToken cancellationToken = default) =>
        await SendAsync($"set {settingsNamespace} {key} {value}", cancellationToken).ConfigureAwait(false) == $"ok set {key}";

    /// <summary>
    /// With true, Android ignores short presses of the phone's power button and they are reported here instead. Returns false if
    /// the phone does not allow that. The button then keeps its usual meaning.
    /// </summary>
    public async Task<bool> SetPowerButtonAsync(bool isReported, CancellationToken cancellationToken = default)
    {
        string command = isReported ? "power-button reported" : "power-button android";
        return await SendAsync(command, cancellationToken).ConfigureAwait(false) == "ok " + command;
    }

    /// <summary>Whether the phone goes to sleep, and thereby locks itself, when the session ends for whatever reason.</summary>
    public async Task SetLockAtEndAsync(bool enabled, CancellationToken cancellationToken = default) =>
        await SendAsync(enabled ? "lock-at-end yes" : "lock-at-end no", cancellationToken).ConfigureAwait(false);

    /// <summary>Restores the phone. Returns false if the connection broke before the phone could confirm it.</summary>
    public async Task<bool> EndAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _pinger.ConfigureAwait(false);
        try
        {
            await _shell.WriteLineAsync("end").ConfigureAwait(false);
            return await Ended.WaitAsync(ReplyTimeout).ConfigureAwait(false);
        }
        catch (Exception e) when (e is AdbException or TimeoutException or ObjectDisposedException)
        {
            return _restored;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _shell.DisposeAsync().ConfigureAwait(false);
        await _reader.ConfigureAwait(false);
        await _pinger.ConfigureAwait(false);
        _sending.Dispose();
        _stop.Dispose();
    }

    internal static string ReadScript()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("guardian.sh")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private async Task<bool> EndedAsync()
    {
        await _reader.ConfigureAwait(false);
        return _restored;
    }

    private async Task<string> SendAsync(string command, CancellationToken cancellationToken)
    {
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Replies come in the order of the commands, so nothing may get between queueing and writing.
        await _sending.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_waiting)
            {
                if (_over)
                {
                    throw new AdbException(AdbFailure.DeviceGone, "The connection to the phone is over.");
                }

                _waiting.Enqueue(reply);
            }

            await _shell.WriteLineAsync(command, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _sending.Release();
        }

        try
        {
            return await reply.Task.WaitAsync(ReplyTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException e)
        {
            // Give up the connection. The script notices and restores the phone.
            LogSilent(command);
            await _shell.DisposeAsync().ConfigureAwait(false);
            throw new AdbException(AdbFailure.Timeout, "The phone did not answer in time.", e);
        }
    }

    private async Task PingAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(PingInterval);
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                await SendAsync("ping", _stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or AdbException or ObjectDisposedException)
        {
            // Ended, by us or by the phone. The reader reports it.
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            await foreach (string line in _shell.ReadLinesAsync().ConfigureAwait(false))
            {
                Handle(line);
            }
        }
        catch (Exception e) when (e is AdbException or ObjectDisposedException)
        {
            LogConnectionLost(e.Message);
        }
        finally
        {
            var gone = new AdbException(AdbFailure.DeviceGone, "The connection to the phone is over.");
            _ready.TrySetException(gone);
            lock (_waiting)
            {
                _over = true;
                while (_waiting.TryDequeue(out TaskCompletionSource<string>? reply))
                {
                    reply.TrySetException(gone);
                }
            }
        }
    }

    private void Handle(string line)
    {
        switch (line)
        {
            case "ready":
                _ready.TrySetResult();
                return;
            case "recovered":
                HasRecovered = true;
                LogRecovered();
                return;
            case "restored":
                _restored = true;
                return;
            case "event panel relit":
                LogRelit();
                Reported?.Invoke(GuardianEvent.PanelRelit);
                return;
            case "event panel on":
                LogPanelOn();
                Reported?.Invoke(GuardianEvent.PanelOn);
                return;
            case "event power button":
                LogPowerButton();
                Reported?.Invoke(GuardianEvent.PowerButton);
                return;
            default:
                break;
        }

        TaskCompletionSource<string>? reply = null;
        if (line.StartsWith("ok ", StringComparison.Ordinal) || line.StartsWith("error ", StringComparison.Ordinal))
        {
            lock (_waiting)
            {
                _waiting.TryDequeue(out reply);
            }
        }

        if (reply is null)
        {
            LogUnexpected(line);
            return;
        }

        if (line != "ok ping")
        {
            LogReply(line);
        }

        reply.TrySetResult(line);
    }

    [LoggerMessage(LogLevel.Information, "Phone: {Reply}")]
    private partial void LogReply(string reply);

    [LoggerMessage(LogLevel.Warning, "The phone still carried changes of an interrupted session. They have been undone.")]
    private partial void LogRecovered();

    [LoggerMessage(LogLevel.Information, "Android had switched the phone's screen on. It is off again.")]
    private partial void LogRelit();

    [LoggerMessage(LogLevel.Information, "The phone's screen was switched on at the phone.")]
    private partial void LogPanelOn();

    [LoggerMessage(LogLevel.Information, "The phone's power button was pressed.")]
    private partial void LogPowerButton();

    [LoggerMessage(LogLevel.Warning, "Unexpected answer from the phone: {Line}")]
    private partial void LogUnexpected(string line);

    [LoggerMessage(LogLevel.Warning, "The phone did not answer \"{Command}\" in time.")]
    private partial void LogSilent(string command);

    [LoggerMessage(LogLevel.Information, "The connection to the phone's helper has ended: {Reason}")]
    private partial void LogConnectionLost(string reason);
}
