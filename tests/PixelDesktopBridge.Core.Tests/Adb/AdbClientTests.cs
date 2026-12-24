using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Adb;

public sealed class AdbClientTests : IAsyncLifetime
{
    private const string Serial = "3A111FDJH000AB";
    private const string OnlineProto = "device { serial: \"" + Serial + "\" state: DEVICE model: \"Pixel_9_Pro_XL\" connection_type: USB }";
    private const string OnlineLine = Serial + " device model:Pixel_9_Pro_XL\n";

    private readonly FakeAdbServer _server = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _server.SetDevicesAsync(OnlineProto, OnlineLine);

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task Reads_the_server_version() => Assert.Equal(41, await new AdbClient(_server.Port).GetServerVersionAsync(Token));

    [Fact]
    public async Task Missing_server_is_reported_as_unavailable()
    {
        int port = _server.Port;
        await _server.DisposeAsync();

        AdbException error = await Assert.ThrowsAsync<AdbException>(() => new AdbClient(port).GetServerVersionAsync(Token));

        Assert.Equal(AdbFailure.ServerUnavailable, error.Failure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tracks_attach_and_detach(bool protoText)
    {
        _server.SupportsProtoText = protoText;
        await using IAsyncEnumerator<IReadOnlyList<AdbDevice>> updates =
            new AdbClient(_server.Port).TrackDevicesAsync(Token).GetAsyncEnumerator(Token);

        Assert.True(await updates.MoveNextAsync());
        Assert.Equal("Pixel 9 Pro XL", Assert.Single(updates.Current).Model);

        await _server.SetDevicesAsync("", "");
        Assert.True(await updates.MoveNextAsync());
        Assert.Empty(updates.Current);

        await _server.SetDevicesAsync(OnlineProto, OnlineLine);
        Assert.True(await updates.MoveNextAsync());
        Assert.Single(updates.Current);
    }

    [Fact]
    public async Task Tracking_ends_with_an_error_when_the_server_dies()
    {
        await using IAsyncEnumerator<IReadOnlyList<AdbDevice>> updates =
            new AdbClient(_server.Port).TrackDevicesAsync(Token).GetAsyncEnumerator(Token);
        Assert.True(await updates.MoveNextAsync());

        _server.DropAllConnections();

        AdbException error = await Assert.ThrowsAsync<AdbException>(async () => await updates.MoveNextAsync());
        Assert.Equal(AdbFailure.ServerUnavailable, error.Failure);
    }

    [Fact]
    public async Task Shell_separates_output_error_and_exit_code()
    {
        _server.OnShell = (serial, command) => serial == Serial && command == "probe" ? new ShellReply(3, "größe\r\nzwei\n", "warnung\n") : null;

        ShellResult result = await new AdbClient(_server.Port).ShellAsync(Serial, "probe", cancellationToken: Token);

        Assert.Equal(new ShellResult(3, "größe\nzwei\n", "warnung\n"), result);
        Assert.Equal("warnung", result.FirstMessage);
    }

    [Fact]
    public async Task Shell_to_a_missing_device_reports_device_gone()
    {
        AdbException error = await Assert.ThrowsAsync<AdbException>(() => new AdbClient(_server.Port).ShellAsync("other", "id", cancellationToken: Token));

        Assert.Equal(AdbFailure.DeviceGone, error.Failure);
    }

    [Fact]
    public async Task Shell_reports_device_gone_when_the_cable_is_pulled()
    {
        _server.OnShell = (_, _) => null;

        AdbException error = await Assert.ThrowsAsync<AdbException>(() => new AdbClient(_server.Port).ShellAsync(Serial, "id", cancellationToken: Token));

        Assert.Equal(AdbFailure.DeviceGone, error.Failure);
    }

    [Fact]
    public async Task Shell_times_out()
    {
        _server.OnInteractiveShell = (_, _) => new InteractiveShell();

        AdbException error = await Assert.ThrowsAsync<AdbException>(
            () => new AdbClient(_server.Port).ShellAsync(Serial, "hang", TimeSpan.FromMilliseconds(150), Token));

        Assert.Equal(AdbFailure.Timeout, error.Failure);
    }

    [Fact]
    public async Task Interactive_shell_exchanges_lines_and_ends_with_the_exit_code()
    {
        _server.OnInteractiveShell = (_, _) => new InteractiveShell
        {
            OnStart = send => send("rea"),
            OnLine = async (line, send) =>
            {
                await send(line == "hello" ? "dy\nworld\r\n" : "bye");
                return line == "quit" ? 7 : null;
            },
        };
        await using AdbShellSession session = await new AdbClient(_server.Port).OpenShellAsync(Serial, "guardian", Token);
        await using IAsyncEnumerator<string> lines = session.ReadLinesAsync(Token).GetAsyncEnumerator(Token);

        await session.WriteLineAsync("hello", Token);
        Assert.True(await lines.MoveNextAsync());
        Assert.Equal("ready", lines.Current);
        Assert.True(await lines.MoveNextAsync());
        Assert.Equal("world", lines.Current);

        await session.WriteLineAsync("quit", Token);
        Assert.True(await lines.MoveNextAsync());
        Assert.Equal("bye", lines.Current);
        Assert.False(await lines.MoveNextAsync());
        Assert.Equal(7, session.ExitCode);
    }

    [Fact]
    public async Task A_line_that_never_ends_is_refused()
    {
        _server.OnInteractiveShell = (_, _) => new InteractiveShell { OnStart = send => send(new string('x', 100_000)) };
        await using AdbShellSession session = await new AdbClient(_server.Port).OpenShellAsync(Serial, "guardian", Token);
        await using IAsyncEnumerator<string> lines = session.ReadLinesAsync(Token).GetAsyncEnumerator(Token);

        AdbException error = await Assert.ThrowsAsync<AdbException>(async () => await lines.MoveNextAsync());

        Assert.Equal(AdbFailure.Protocol, error.Failure);
    }

    [Fact]
    public async Task Disposing_the_interactive_shell_closes_it_on_the_phone()
    {
        var closed = new TaskCompletionSource();
        _server.OnInteractiveShell = (_, _) => new InteractiveShell { OnClosed = closed.SetResult };
        AdbShellSession session = await new AdbClient(_server.Port).OpenShellAsync(Serial, "guardian", Token);

        await session.DisposeAsync();

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
    }

    [Theory]
    [InlineData(null, 5037)]
    [InlineData("", 5037)]
    [InlineData("15037", 15037)]
    [InlineData("0", 5037)]
    [InlineData("70000", 5037)]
    [InlineData("-1", 5037)]
    [InlineData("tcp:1", 5037)]
    public void Resolves_the_server_port(string? value, int expected) => Assert.Equal(expected, AdbClient.ResolvePort(value));

    [Theory]
    [InlineData("com.android.settings", true)]
    [InlineData("org.mozilla.firefox_beta", true)]
    [InlineData("nodots", false)]
    [InlineData("com.a;reboot", false)]
    [InlineData("com.a b", false)]
    [InlineData("com..a", false)]
    [InlineData(".com.a", false)]
    [InlineData("com.a.", false)]
    public void Validates_package_names(string value, bool expected) => Assert.Equal(expected, ShellText.IsPackageName(value));

    [Fact]
    public void Quotes_shell_text() => Assert.Equal("'it'\\''s; $(id)'", ShellText.Quote("it's; $(id)"));
}
