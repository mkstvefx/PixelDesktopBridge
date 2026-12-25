using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace PixelDesktopBridge.Core.Adb;

/// <summary>
/// Makes sure that an ADB server runs on this computer. A server that is already there, for example Android Studio's, is shared:
/// only one server at a time can use the USB connection to a phone, so a second one would only take the phone away from it.
/// </summary>
public sealed partial class AdbServer(AdbClient client, string adbPath, ILogger<AdbServer> logger) : IAsyncDisposable
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(20);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private bool _startedHere;

    /// <summary>The adb program that is started if no server runs yet.</summary>
    public string AdbPath { get; } = adbPath;

    /// <summary>Returns once a server answers. Throws <see cref="AdbException"/> if none can be started.</summary>
    public async Task EnsureRunningAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await GetVersionAsync(cancellationToken).ConfigureAwait(false) is not null)
            {
                return;
            }

            LogStarting();
            await StartAsync(cancellationToken).ConfigureAwait(false);
            _startedHere = true;
            if (await GetVersionAsync(cancellationToken).ConfigureAwait(false) is not { } version)
            {
                throw new AdbException(AdbFailure.ServerUnavailable, "The ADB server was started but does not answer.");
            }

            LogStarted(version);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Stops the server if this object has started it. A shared server keeps running.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_startedHere)
        {
            _startedHere = false;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await client.StopServerAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is AdbException or OperationCanceledException)
            {
                LogStopFailed(e);
            }
        }

        _lock.Dispose();
    }

    private async Task<int?> GetVersionAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            return await client.GetServerVersionAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (AdbException e) when (e.Failure == AdbFailure.ServerUnavailable)
        {
            return null;
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AdbException(AdbFailure.Timeout, $"Something is listening on port {client.Port} but does not answer like an ADB server.", e);
        }
    }

    private async Task StartAsync(CancellationToken cancellationToken)
    {
        // Output is not redirected: the server would inherit the pipes and keep them open for as long as it runs.
        var start = new ProcessStartInfo(AdbPath) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("-P");
        start.ArgumentList.Add(client.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add("start-server");
        Harden(start.Environment);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(StartTimeout);
        try
        {
            using Process process = Process.Start(start) ?? throw new Win32Exception("The process did not start.");
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                throw new AdbException(AdbFailure.ServerUnavailable, $"adb could not start its server (exit code {process.ExitCode}).");
            }
        }
        catch (Win32Exception e)
        {
            throw new AdbException(AdbFailure.ServerUnavailable, $"adb could not be started: {e.Message}", e);
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AdbException(AdbFailure.Timeout, "adb did not start its server in time.", e);
        }
    }

    /// <summary>Keeps adb off the network: no search for wireless phones, and no server on other computers.</summary>
    internal static void Harden(IDictionary<string, string?> environment)
    {
        environment["ADB_MDNS"] = "0";
        environment["ADB_MDNS_AUTO_CONNECT"] = "0";
        environment.Remove("ADB_SERVER_SOCKET");
        environment.Remove("ANDROID_ADB_SERVER_ADDRESS");
        environment.Remove("ADB_TRACE");
    }

    [LoggerMessage(LogLevel.Information, "No ADB server is running, starting one.")]
    private partial void LogStarting();

    [LoggerMessage(LogLevel.Information, "The ADB server runs, protocol version {Version}.")]
    private partial void LogStarted(int version);

    [LoggerMessage(LogLevel.Warning, "The ADB server could not be stopped.")]
    private partial void LogStopFailed(Exception error);
}
