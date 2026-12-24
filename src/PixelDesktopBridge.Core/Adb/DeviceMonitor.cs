using Microsoft.Extensions.Logging;

namespace PixelDesktopBridge.Core.Adb;

/// <summary>What the device monitor knows at one moment.</summary>
/// <param name="Devices">All devices the ADB server sees, in its order.</param>
/// <param name="Problem">Why the list is not available, or null while it is up to date.</param>
public sealed record DeviceSnapshot(IReadOnlyList<AdbDevice> Devices, AdbException? Problem)
{
    public static DeviceSnapshot Empty { get; } = new([], null);
}

/// <summary>
/// Watches which devices are connected for as long as the application runs. Starts the ADB server when needed and again when it
/// disappears.
/// </summary>
public sealed partial class DeviceMonitor(AdbClient client, AdbServer server, ILogger<DeviceMonitor> logger) : IAsyncDisposable
{
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LastRetry = TimeSpan.FromSeconds(15);

    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _hasAnswered;
    private Task? _loop;

    /// <summary>Raised on a background thread after <see cref="Current"/> has changed.</summary>
    public event EventHandler? Changed;

    public DeviceSnapshot Current { get; private set; } = DeviceSnapshot.Empty;

    public void Start() => _loop ??= Task.Run(RunAsync);

    /// <summary>Waits until the condition holds for the current device list. Returns immediately if it already does.</summary>
    public async Task<DeviceSnapshot> WaitForAsync(Func<DeviceSnapshot, bool> condition, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task changed;
            DeviceSnapshot current;
            lock (_lock)
            {
                changed = _changed.Task;
                current = Current;
            }

            if (condition(current))
            {
                return current;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            await _loop.ConfigureAwait(false);
        }

        _stop.Dispose();
    }

    private async Task RunAsync()
    {
        TimeSpan retry = FirstRetry;
        try
        {
            while (true)
            {
                try
                {
                    await server.EnsureRunningAsync(_stop.Token).ConfigureAwait(false);
                    await foreach (IReadOnlyList<AdbDevice> devices in client.TrackDevicesAsync(_stop.Token).ConfigureAwait(false))
                    {
                        retry = FirstRetry;
                        Update(new DeviceSnapshot(devices, null));
                    }
                }
                catch (AdbException e)
                {
                    LogUnavailable(e.Failure, e.Message);
                    Update(new DeviceSnapshot([], e));
                }

                await Task.Delay(retry, _stop.Token).ConfigureAwait(false);
                retry = retry * 2 < LastRetry ? retry * 2 : LastRetry;
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // The application is closing.
        }
    }

    private void Update(DeviceSnapshot snapshot)
    {
        TaskCompletionSource changed;
        lock (_lock)
        {
            // The first answer is news even if it is that there is no device.
            if (_hasAnswered && snapshot.Problem is null && Current.Problem is null && snapshot.Devices.SequenceEqual(Current.Devices))
            {
                return;
            }

            _hasAnswered = true;
            Current = snapshot;
            changed = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        foreach (AdbDevice device in snapshot.Devices)
        {
            LogDevice(device.Model, device.Connection, device.State);
        }

        changed.SetResult();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    [LoggerMessage(LogLevel.Information, "Device: {Model} ({Connection}), {State}.")]
    private partial void LogDevice(string model, AdbConnectionType connection, AdbDeviceState state);

    [LoggerMessage(LogLevel.Warning, "The device list is not available ({Failure}): {Reason}")]
    private partial void LogUnavailable(AdbFailure failure, string reason);
}
