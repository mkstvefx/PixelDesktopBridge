using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;

namespace PixelDesktopBridge.Core.Adb;

/// <summary>
/// Client for the ADB server on this computer. It only ever connects to the loopback interface and never asks the server to
/// listen on, or connect to, the network.
/// </summary>
public sealed class AdbClient
{
    public const int DefaultPort = 5037;

    /// <summary>Upper bound for the collected output of one command. The largest dumpsys used here is about 3 MB.</summary>
    private const int MaxOutputBytes = 32 * 1024 * 1024;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    private readonly IPEndPoint _endpoint;

    public AdbClient(int? port = null)
    {
        Port = port ?? ResolvePort(Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT"));
        _endpoint = new IPEndPoint(IPAddress.Loopback, Port);
    }

    public int Port { get; }

    /// <summary>Protocol version of the running server, for example 41.</summary>
    public async Task<int> GetServerVersionAsync(CancellationToken cancellationToken = default)
    {
        using AdbConnection connection = await AdbConnection.OpenAsync(_endpoint, cancellationToken).ConfigureAwait(false);
        await connection.RequestAsync("host:version", cancellationToken).ConfigureAwait(false);
        string text = await connection.ReadStringAsync(cancellationToken).ConfigureAwait(false);
        return int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int version)
            ? version
            : throw new AdbException(AdbFailure.Protocol, "The ADB server reported an invalid version.");
    }

    /// <summary>Asks the server to exit. That also ends every connection other programs have to it.</summary>
    public async Task StopServerAsync(CancellationToken cancellationToken = default)
    {
        using AdbConnection connection = await AdbConnection.OpenAsync(_endpoint, cancellationToken).ConfigureAwait(false);
        await connection.RequestAsync("host:kill", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Yields the complete device list now and after every change. The stream only ends by throwing: when the server stops, or
    /// when <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    public async IAsyncEnumerable<IReadOnlyList<AdbDevice>> TrackDevicesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Another program may have started an older server, which only knows the line format.
        AdbConnection? connection = await TryOpenServiceAsync("host:track-devices-proto-text", cancellationToken).ConfigureAwait(false);
        bool protoText = connection is not null;
        connection ??= await OpenServiceAsync("host:track-devices-l", cancellationToken).ConfigureAwait(false);

        using (connection)
        {
            while (true)
            {
                string payload;
                try
                {
                    payload = await connection.ReadStringAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (AdbException e) when (e.Failure == AdbFailure.DeviceGone)
                {
                    throw new AdbException(AdbFailure.ServerUnavailable, "The ADB server stopped.", e);
                }

                yield return protoText ? DeviceListParser.ParseProtoText(payload) : DeviceListParser.ParseLines(payload);
            }
        }
    }

    /// <summary>Runs a command on the phone and collects its output.</summary>
    /// <param name="serial">Serial number of the target device.</param>
    /// <param name="command">Command line for the device shell. Build it from constants and <see cref="ShellText"/> only.</param>
    /// <param name="timeout">Defaults to 20 seconds.</param>
    /// <param name="cancellationToken">Aborts the command by closing its connection.</param>
    public async Task<ShellResult> ShellAsync(string serial, string command, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout ?? DefaultTimeout);
        try
        {
            using AdbConnection connection = await OpenShellConnectionAsync(serial, command, deadline.Token).ConfigureAwait(false);
            return await CollectAsync(connection, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AdbException(AdbFailure.Timeout, "The phone did not answer in time.", e);
        }
    }

    /// <summary>Writes a file on the phone that only the shell can read.</summary>
    /// <param name="serial">Serial number of the target device.</param>
    /// <param name="content">What is written.</param>
    /// <param name="path">Where to. Build it from constants only.</param>
    /// <param name="cancellationToken">Gives up. What has arrived by then stays.</param>
    public async Task SendFileAsync(string serial, ReadOnlyMemory<byte> content, string path, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(DefaultTimeout);
        try
        {
            using AdbConnection connection = await OpenShellConnectionAsync(serial, $"umask 077; cat > {path} && wc -c < {path}", deadline.Token).ConfigureAwait(false);
            const int Packet = 32 * 1024;
            for (int sent = 0; sent < content.Length; sent += Packet)
            {
                await connection.WriteShellPacketAsync(
                    ShellPacketId.Stdin, content.Slice(sent, Math.Min(Packet, content.Length - sent)), deadline.Token).ConfigureAwait(false);
            }

            await connection.WriteShellPacketAsync(ShellPacketId.CloseStdin, ReadOnlyMemory<byte>.Empty, deadline.Token).ConfigureAwait(false);
            ShellResult result = await CollectAsync(connection, deadline.Token).ConfigureAwait(false);
            if (result.Output.Trim() != content.Length.ToString(CultureInfo.InvariantCulture))
            {
                throw new AdbException(AdbFailure.Rejected, "The phone did not take a file.");
            }
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AdbException(AdbFailure.Timeout, "The phone did not answer in time.", e);
        }
    }

    /// <summary>Starts a long-running command on the phone.</summary>
    public async Task<AdbShellSession> OpenShellAsync(string serial, string command, CancellationToken cancellationToken = default) =>
        new(await OpenShellConnectionAsync(serial, command, cancellationToken).ConfigureAwait(false));

    /// <summary>Applies the same rules as adb itself: an unset or unusable variable means the default port.</summary>
    internal static int ResolvePort(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is > 0 and <= 65535 ? port : DefaultPort;

    private static async Task<ShellResult> CollectAsync(AdbConnection connection, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        while (true)
        {
            ShellPacket? packet = await connection.ReadShellPacketAsync(cancellationToken).ConfigureAwait(false);
            if (packet is null)
            {
                throw new AdbException(AdbFailure.DeviceGone, "The device disconnected while a command was running.");
            }

            byte[] payload = packet.Value.Payload;
            switch (packet.Value.Id)
            {
                case ShellPacketId.Stdout:
                    output.Write(payload);
                    break;
                case ShellPacketId.Stderr:
                    error.Write(payload);
                    break;
                case ShellPacketId.Exit:
                    return new ShellResult(payload.Length > 0 ? payload[0] : 0, Decode(output), Decode(error));
                default:
                    break;
            }

            if (output.Length + error.Length > MaxOutputBytes)
            {
                throw new AdbException(AdbFailure.Protocol, "The device sent more output than expected.");
            }
        }
    }

    private static string Decode(MemoryStream stream) =>
        Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length).Replace("\r\n", "\n", StringComparison.Ordinal);

    private async Task<AdbConnection> OpenShellConnectionAsync(string serial, string command, CancellationToken cancellationToken)
    {
        AdbConnection connection = await OpenServiceAsync($"host:transport:{serial}", cancellationToken).ConfigureAwait(false);
        try
        {
            await connection.RequestAsync($"shell,v2,raw:{command}", cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private async Task<AdbConnection> OpenServiceAsync(string service, CancellationToken cancellationToken)
    {
        AdbConnection connection = await AdbConnection.OpenAsync(_endpoint, cancellationToken).ConfigureAwait(false);
        try
        {
            await connection.RequestAsync(service, cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private async Task<AdbConnection?> TryOpenServiceAsync(string service, CancellationToken cancellationToken)
    {
        try
        {
            return await OpenServiceAsync(service, cancellationToken).ConfigureAwait(false);
        }
        catch (AdbException e) when (e.Failure is AdbFailure.Rejected or AdbFailure.DeviceGone or AdbFailure.Protocol)
        {
            return null;
        }
    }
}
