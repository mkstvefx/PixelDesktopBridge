using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PixelDesktopBridge.Core.Adb;

/// <summary>
/// One socket to the local ADB server, speaking the "smart socket" protocol: requests and replies are prefixed with a
/// four-digit hexadecimal length, and every request is answered with OKAY or FAIL.
/// </summary>
internal sealed class AdbConnection : IDisposable
{
    /// <summary>Largest request that fits the four-digit hexadecimal length field.</summary>
    private const int MaxRequestBytes = 0xFFFF;

    private readonly Socket _socket;
    private readonly NetworkStream _stream;

    private AdbConnection(Socket socket)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: true);
    }

    public static async Task<AdbConnection> OpenAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
    {
        var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
            return new AdbConnection(socket);
        }
        catch (SocketException e)
        {
            socket.Dispose();
            throw new AdbException(AdbFailure.ServerUnavailable, $"No ADB server is listening on port {endpoint.Port}.", e);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>Sends a request and waits for OKAY. A FAIL reply becomes an <see cref="AdbException"/>.</summary>
    public async Task RequestAsync(string service, CancellationToken cancellationToken)
    {
        int length = Encoding.UTF8.GetByteCount(service);
        if (length > MaxRequestBytes)
        {
            throw new AdbException(AdbFailure.Protocol, "The ADB request is too long.");
        }

        byte[] request = Encoding.UTF8.GetBytes(length.ToString("x4", CultureInfo.InvariantCulture) + service);
        try
        {
            await _stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            throw new AdbException(AdbFailure.ServerUnavailable, "The connection to the ADB server was lost.", e);
        }

        byte[] status = new byte[4];
        await ReadExactlyAsync(status, cancellationToken).ConfigureAwait(false);
        if (status.AsSpan().SequenceEqual("OKAY"u8))
        {
            return;
        }

        if (status.AsSpan().SequenceEqual("FAIL"u8))
        {
            throw AdbException.FromServerMessage(await ReadStringAsync(cancellationToken).ConfigureAwait(false));
        }

        throw new AdbException(AdbFailure.Protocol, "The ADB server sent an unknown status.");
    }

    /// <summary>Reads a string prefixed with a four-digit hexadecimal length.</summary>
    public async Task<string> ReadStringAsync(CancellationToken cancellationToken)
    {
        byte[] header = new byte[4];
        await ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        if (!int.TryParse(Encoding.ASCII.GetString(header), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int length))
        {
            throw new AdbException(AdbFailure.Protocol, "The ADB server sent an invalid length.");
        }

        byte[] payload = new byte[length];
        await ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(payload);
    }

    /// <summary>Reads one packet of the shell v2 protocol. Returns null when the peer closed the connection.</summary>
    public async Task<ShellPacket?> ReadShellPacketAsync(CancellationToken cancellationToken)
    {
        byte[] header = new byte[5];
        int read = await ReadUpToAsync(header, cancellationToken).ConfigureAwait(false);
        if (read == 0)
        {
            return null;
        }

        if (read < header.Length)
        {
            throw new AdbException(AdbFailure.DeviceGone, "The device closed the connection in the middle of a reply.");
        }

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(1));
        if (length > ShellPacket.MaxPayload)
        {
            throw new AdbException(AdbFailure.Protocol, "The device announced an implausibly large reply.");
        }

        byte[] payload = new byte[length];
        await ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return new ShellPacket((ShellPacketId)header[0], payload);
    }

    public async Task WriteShellPacketAsync(ShellPacketId id, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(5 + payload.Length);
        try
        {
            buffer[0] = (byte)id;
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1), payload.Length);
            payload.CopyTo(buffer.AsMemory(5));
            await _stream.WriteAsync(buffer.AsMemory(0, 5 + payload.Length), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            throw new AdbException(AdbFailure.DeviceGone, "The device is no longer reachable.", e);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public void Dispose()
    {
        // Abort instead of lingering: an unplugged phone must not delay anything on the computer.
        _socket.LingerState = new LingerOption(enable: false, seconds: 0);
        _stream.Dispose();
    }

    private async Task ReadExactlyAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        if (await ReadUpToAsync(buffer, cancellationToken).ConfigureAwait(false) < buffer.Length)
        {
            throw new AdbException(AdbFailure.DeviceGone, "The ADB connection was closed unexpectedly.");
        }
    }

    private async Task<int> ReadUpToAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        try
        {
            return await _stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new AdbException(AdbFailure.DeviceGone, "The ADB connection was lost.", e);
        }
    }
}

/// <summary>Packet identifiers of the shell v2 protocol.</summary>
internal enum ShellPacketId : byte
{
    Stdin = 0,
    Stdout = 1,
    Stderr = 2,
    Exit = 3,
    CloseStdin = 4,
}

internal readonly record struct ShellPacket(ShellPacketId Id, byte[] Payload)
{
    /// <summary>adbd sends at most 1 MiB per packet; anything larger is not adbd.</summary>
    public const int MaxPayload = 4 * 1024 * 1024;
}
