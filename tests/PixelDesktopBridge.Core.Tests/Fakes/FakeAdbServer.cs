using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PixelDesktopBridge.Core.Tests.Fakes;

/// <summary>
/// Test double that speaks the real ADB server protocol over a real socket, so the client under test runs unmodified code
/// paths including framing, partial reads and abrupt disconnection.
/// </summary>
internal sealed class FakeAdbServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, Socket> _clients = new();
    private readonly ConcurrentDictionary<int, Socket> _shells = new();
    private readonly List<(StreamGate Gate, bool Proto)> _trackers = [];

    /// <summary>Held while a list of devices is on its way, so that nobody who has just asked for it misses the next one.</summary>
    private readonly SemaphoreSlim _telling = new(1, 1);
    private readonly Lock _lock = new();
    private readonly Task _acceptLoop;
    private int _nextClient;
    private bool _disposed;

    public FakeAdbServer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = AcceptAsync();
    }

    public int Port { get; }

    /// <summary>False simulates a server that is too old for the protocol buffer device list.</summary>
    public bool SupportsProtoText { get; set; } = true;

    public string DevicesProtoText { get; private set; } = "";

    public string DevicesLines { get; private set; } = "";

    /// <summary>Answers a complete command: (serial, command) to exit code and output. Null closes the connection without a reply.</summary>
    public Func<string, string, ShellReply?> OnShell { get; set; } = (_, _) => new ShellReply(0, "");

    /// <summary>Handles interactive commands, tried before <see cref="OnShell"/>. Return null to decline.</summary>
    public Func<string, string, InteractiveShell?> OnInteractiveShell { get; set; } = (_, _) => null;

    /// <summary>Called for every scrcpy that a test starts, see tests/FakeScrcpy.</summary>
    public Func<FakeClient, Task> OnClient { get; set; } = _ => Task.CompletedTask;

    /// <summary>Every shell command received, in order.</summary>
    public ConcurrentQueue<string> Commands { get; } = new();

    public async Task SetDevicesAsync(string protoText, string lines)
    {
        await _telling.WaitAsync();
        try
        {
            DevicesProtoText = protoText;
            DevicesLines = lines;
            (StreamGate Gate, bool Proto)[] trackers;
            lock (_lock)
            {
                trackers = [.. _trackers];
            }

            foreach ((StreamGate gate, bool proto) in trackers)
            {
                await gate.SendStringAsync(proto ? protoText : lines);
            }
        }
        finally
        {
            _telling.Release();
        }
    }

    /// <summary>Cuts every open connection, like a killed ADB server.</summary>
    public void DropAllConnections() => Drop(_clients);

    /// <summary>Cuts the connections to programs on phones, as happens when a cable is pulled.</summary>
    public void DropShells() => Drop(_shells);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _stop.CancelAsync();
        _listener.Stop();
        DropAllConnections();
        await _acceptLoop;
        _stop.Dispose();
    }

    private static void Drop(ConcurrentDictionary<int, Socket> connections)
    {
        foreach (Socket connection in connections.Values)
        {
            try
            {
                connection.LingerState = new LingerOption(true, 0);
                connection.Close();
            }
            catch (ObjectDisposedException)
            {
                // It has just ended by itself.
            }
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                Socket socket = await _listener.AcceptSocketAsync(_stop.Token);
                int id = Interlocked.Increment(ref _nextClient);
                _clients[id] = socket;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await ServeAsync(id, socket);
                    }
                    catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
                    {
                        // The client went away or the test ended.
                    }
                    finally
                    {
                        _clients.TryRemove(id, out _);
                        _shells.TryRemove(id, out _);
                        socket.Dispose();
                    }
                });
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Stopped.
        }
    }

    private async Task ServeAsync(int id, Socket socket)
    {
        await using var stream = new NetworkStream(socket, ownsSocket: false);
        using var gate = new StreamGate(stream);
        string serial = "";
        while (await ReadRequestAsync(stream) is { } request)
        {
            if (request == "host:version")
            {
                await gate.SendAsync("OKAY00040029"u8.ToArray());
                return;
            }

            if (request is "host:track-devices-proto-text" or "host:track-devices-l")
            {
                bool proto = request.EndsWith("proto-text", StringComparison.Ordinal);
                if (proto && !SupportsProtoText)
                {
                    await gate.FailAsync("unknown host service 'track-devices-proto-text'");
                    return;
                }

                await _telling.WaitAsync(_stop.Token);
                try
                {
                    await gate.SendAsync("OKAY"u8.ToArray());
                    await gate.SendStringAsync(proto ? DevicesProtoText : DevicesLines);
                    lock (_lock)
                    {
                        _trackers.Add((gate, proto));
                    }
                }
                finally
                {
                    _telling.Release();
                }

                await stream.ReadAtLeastAsync(new byte[1], 1, throwOnEndOfStream: false, _stop.Token); // held open until the client leaves
                lock (_lock)
                {
                    _trackers.RemoveAll(t => t.Gate == gate);
                }

                return;
            }

            if (request.StartsWith("host:transport:", StringComparison.Ordinal))
            {
                serial = request["host:transport:".Length..];
                if (!DevicesLines.Contains(serial, StringComparison.Ordinal))
                {
                    await gate.FailAsync($"device '{serial}' not found");
                    return;
                }

                _shells[id] = socket;
                await gate.SendAsync("OKAY"u8.ToArray());
                continue;
            }

            if (request.StartsWith("fake-scrcpy:", StringComparison.Ordinal))
            {
                var client = new FakeClient(request["fake-scrcpy:".Length..].Split('\n'), line => gate.SendAsync(Encoding.UTF8.GetBytes(line + "\n")));
                Task script = OnClient(client);
                try
                {
                    await stream.ReadAtLeastAsync(new byte[1], 1, throwOnEndOfStream: false, _stop.Token); // held open until the process ends
                }
                catch (IOException)
                {
                    // Windows resets the connections of a process that is killed.
                }

                client.SetGone();
                await script;
                return;
            }

            if (request.StartsWith("shell,v2,raw:", StringComparison.Ordinal))
            {
                string command = request["shell,v2,raw:".Length..];
                Commands.Enqueue(command);
                await gate.SendAsync("OKAY"u8.ToArray());
                if (OnInteractiveShell(serial, command) is { } interactive)
                {
                    await RunInteractiveAsync(stream, gate, interactive);
                    return;
                }

                if (OnShell(serial, command) is not { } reply)
                {
                    return;
                }

                await gate.SendPacketAsync(1, Encoding.UTF8.GetBytes(reply.Output));
                if (reply.Error.Length > 0)
                {
                    await gate.SendPacketAsync(2, Encoding.UTF8.GetBytes(reply.Error));
                }

                await gate.SendPacketAsync(3, [(byte)reply.ExitCode]);
                return;
            }

            await gate.FailAsync($"unknown host service '{request}'");
            return;
        }
    }

    private async Task RunInteractiveAsync(NetworkStream stream, StreamGate gate, InteractiveShell shell)
    {
        Task Send(string text) => gate.SendPacketAsync(1, Encoding.UTF8.GetBytes(text));
        await shell.OnStart(Send);
        var pending = new StringBuilder();
        byte[] header = new byte[5];
        bool hasExited = false;
        int received = 0;
        using var content = new MemoryStream();
        try
        {
            while (await stream.ReadAtLeastAsync(header, 5, throwOnEndOfStream: false, _stop.Token) == 5)
            {
                byte[] payload = new byte[BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1))];
                await stream.ReadExactlyAsync(payload, _stop.Token);
                if (shell.OnFile is { } onFile)
                {
                    received += payload.Length;
                    content.Write(payload);
                    if (header[0] == 4)
                    {
                        hasExited = true;
                        shell.OnContent?.Invoke(content.ToArray());
                        await Send(onFile(received));
                        await gate.SendPacketAsync(3, [0]);
                        return;
                    }

                    continue;
                }

                if (header[0] != 0)
                {
                    continue;
                }

                pending.Append(Encoding.UTF8.GetString(payload));
                string text = pending.ToString();
                int newline;
                while ((newline = text.IndexOf('\n', StringComparison.Ordinal)) >= 0)
                {
                    string line = text[..newline];
                    text = text[(newline + 1)..];
                    if (await shell.OnLine(line, Send) is { } exitCode)
                    {
                        hasExited = true;
                        await gate.SendPacketAsync(3, [(byte)exitCode]);
                        return;
                    }
                }

                pending.Clear().Append(text);
            }
        }
        finally
        {
            if (!hasExited)
            {
                shell.OnClosed();
            }
        }
    }

    private async Task<string?> ReadRequestAsync(NetworkStream stream)
    {
        byte[] header = new byte[4];
        if (await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, _stop.Token) < 4)
        {
            return null;
        }

        byte[] payload = new byte[int.Parse(Encoding.ASCII.GetString(header), NumberStyles.HexNumber, CultureInfo.InvariantCulture)];
        await stream.ReadExactlyAsync(payload, _stop.Token);
        return Encoding.UTF8.GetString(payload);
    }

    /// <summary>Serializes writers of one connection.</summary>
    private sealed class StreamGate(NetworkStream stream) : IDisposable
    {
        private readonly SemaphoreSlim _gate = new(1, 1);

        public void Dispose() => _gate.Dispose();

        public async Task SendAsync(byte[] data)
        {
            await _gate.WaitAsync();
            try
            {
                // Two writes force the client to handle replies that arrive in pieces.
                int split = data.Length / 2;
                await stream.WriteAsync(data.AsMemory(0, split));
                await stream.FlushAsync();
                await stream.WriteAsync(data.AsMemory(split));
            }
            finally
            {
                _gate.Release();
            }
        }

        public Task SendStringAsync(string text)
        {
            byte[] payload = Encoding.UTF8.GetBytes(text);
            return SendAsync([.. Encoding.ASCII.GetBytes(payload.Length.ToString("x4", CultureInfo.InvariantCulture)), .. payload]);
        }

        public Task FailAsync(string message)
        {
            byte[] payload = Encoding.UTF8.GetBytes(message);
            return SendAsync([.. "FAIL"u8, .. Encoding.ASCII.GetBytes(payload.Length.ToString("x4", CultureInfo.InvariantCulture)), .. payload]);
        }

        public Task SendPacketAsync(byte id, byte[] payload)
        {
            byte[] packet = new byte[5 + payload.Length];
            packet[0] = id;
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(1), payload.Length);
            payload.CopyTo(packet.AsSpan(5));
            return SendAsync(packet);
        }
    }
}

internal sealed record ShellReply(int ExitCode, string Output, string Error = "");

internal sealed class InteractiveShell
{
    public Func<Func<string, Task>, Task> OnStart { get; init; } = _ => Task.CompletedTask;

    /// <summary>For a command that reads everything until the end of its input: gets the number of bytes and returns the output.</summary>
    public Func<int, string>? OnFile { get; init; }

    /// <summary>Gets everything that was read, before <see cref="OnFile"/>.</summary>
    public Action<byte[]>? OnContent { get; init; }

    /// <summary>Receives a line of input. A non-null result ends the command with that exit code.</summary>
    public Func<string, Func<string, Task>, Task<int?>> OnLine { get; init; } = (_, _) => Task.FromResult<int?>(null);

    /// <summary>Called when the connection ends before the command does, like end of input on the phone.</summary>
    public Action OnClosed { get; init; } = () => { };
}
