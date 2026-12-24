using System.Runtime.CompilerServices;
using System.Text;

namespace PixelDesktopBridge.Core.Adb;

/// <summary>
/// A long-running command on the phone with a line-oriented conversation on its standard streams. The command sees its standard
/// input close as soon as this object is disposed, this process dies or the cable is pulled.
/// </summary>
public sealed class AdbShellSession : IAsyncDisposable
{
    /// <summary>The scripts this is made for reply in short lines. Without a limit a line that never ends would fill the memory.</summary>
    private const int LongestLine = 64 * 1024;

    private readonly AdbConnection _connection;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    internal AdbShellSession(AdbConnection connection)
    {
        _connection = connection;
    }

    /// <summary>Exit code of the command, available once <see cref="ReadLinesAsync"/> has completed normally.</summary>
    public int? ExitCode { get; private set; }

    /// <summary>
    /// Yields every line the command prints, in order. Standard error is merged in. Completes when the command exits and throws
    /// <see cref="AdbException"/> when the device disappears first.
    /// </summary>
    public async IAsyncEnumerable<string> ReadLinesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Decoder decoder = Encoding.UTF8.GetDecoder();
        var pending = new StringBuilder();
        while (true)
        {
            ShellPacket? packet = await _connection.ReadShellPacketAsync(cancellationToken).ConfigureAwait(false);
            if (packet is null)
            {
                throw new AdbException(AdbFailure.DeviceGone, "The device closed the shell session.");
            }

            switch (packet.Value.Id)
            {
                case ShellPacketId.Stdout:
                case ShellPacketId.Stderr:
                    byte[] payload = packet.Value.Payload;
                    char[] characters = new char[decoder.GetCharCount(payload, 0, payload.Length)];
                    decoder.GetChars(payload, 0, payload.Length, characters, 0);
                    pending.Append(characters);
                    break;
                case ShellPacketId.Exit:
                    ExitCode = packet.Value.Payload.Length > 0 ? packet.Value.Payload[0] : 0;
                    if (pending.Length > 0)
                    {
                        yield return pending.ToString().TrimEnd('\r');
                    }

                    yield break;
                default:
                    break;
            }

            int newline;
            while ((newline = IndexOfNewline(pending)) >= 0)
            {
                string line = pending.ToString(0, newline).TrimEnd('\r');
                pending.Remove(0, newline + 1);
                yield return line;
            }

            if (pending.Length > LongestLine)
            {
                throw new AdbException(AdbFailure.Protocol, "The phone sent a line that is too long.");
            }
        }
    }

    public async Task WriteLineAsync(string line, CancellationToken cancellationToken = default)
    {
        byte[] payload = Encoding.UTF8.GetBytes(line + "\n");
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _connection.WriteShellPacketAsync(ShellPacketId.Stdin, payload, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        _connection.Dispose();
        _writeLock.Dispose();
        return ValueTask.CompletedTask;
    }

    private static int IndexOfNewline(StringBuilder text)
    {
        int offset = 0;
        foreach (ReadOnlyMemory<char> chunk in text.GetChunks())
        {
            int index = chunk.Span.IndexOf('\n');
            if (index >= 0)
            {
                return offset + index;
            }

            offset += chunk.Length;
        }

        return -1;
    }
}
