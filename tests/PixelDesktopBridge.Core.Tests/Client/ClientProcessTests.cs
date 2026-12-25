using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Client;

public sealed class ClientProcessTests : IAsyncLifetime
{
    private readonly FakeAdbServer _server = new();
    private readonly TestLog _log = new();
    private readonly TaskCompletionSource<FakeClient> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _server.OnClient = client =>
        {
            _started.SetResult(client);
            return Task.CompletedTask;
        };
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task Arguments_arrive_as_they_are()
    {
        string[] arguments = ["--window-title=Pixel \"desktop\" & more", "", "--x=ä 1"];
        await using ClientProcess process = Start(arguments);

        Assert.Equal(arguments, (await _started.Task.WaitAsync(Token)).Arguments);
    }

    [Theory]
    [InlineData(0, ClientEnd.Closed)]
    [InlineData(1, ClientEnd.Failed)]
    [InlineData(2, ClientEnd.Disconnected)]
    [InlineData(139, ClientEnd.Failed)]
    public async Task The_exit_code_tells_what_happened(int code, ClientEnd expected)
    {
        await using ClientProcess process = Start([]);
        FakeClient client = await _started.Task.WaitAsync(Token);
        for (int i = 1; i <= 8; i++)
        {
            await client.PrintErrorAsync($"ERROR: number {i}");
        }

        await client.ExitAsync(code);
        ClientExit exit = await process.Exited.WaitAsync(Token);

        Assert.Equal((expected, code), (exit.End, exit.ExitCode));
        Assert.Equal(["number 3", "number 4", "number 5", "number 6", "number 7", "number 8"], exit.Errors);
        Assert.True(process.Display.IsCanceled);
        Assert.True(process.FirstPicture.IsCanceled);
        Assert.Equal(0, process.Window);
    }

    [Fact]
    public async Task Reports_the_display_and_the_first_picture()
    {
        await using ClientProcess process = Start([]);
        FakeClient client = await _started.Task.WaitAsync(Token);

        await client.PrintAsync("[server] INFO: New display: 1920x1080/160 (id=7)");
        Assert.Equal(7, await process.Display.WaitAsync(Token));
        Assert.False(process.FirstPicture.IsCompleted);
        await client.PrintAsync("INFO: Texture: 1920x1080");
        await process.FirstPicture.WaitAsync(Token);
    }

    [Theory]
    [InlineData("INFO: Texture: 1920x1080")]
    [InlineData("INFO: Texture (D3D11VA): 1664x848")] // a computer whose graphics card decodes the video
    [InlineData("INFO: 24 fps")] // pictures are drawn, so there was a first one
    public async Task Every_sign_of_a_picture_counts(string line)
    {
        await using ClientProcess process = Start([]);
        FakeClient client = await _started.Task.WaitAsync(Token);

        await client.PrintAsync("INFO: 0 fps");
        await client.PrintAsync("[server] INFO: New display: 1920x1080/160 (id=7)");
        await process.Display.WaitAsync(Token);
        Assert.False(process.FirstPicture.IsCompleted);
        await client.PrintAsync(line);
        await process.FirstPicture.WaitAsync(Token);
    }

    [Fact]
    public async Task Disposing_ends_the_process()
    {
        ClientProcess process = Start([]);
        FakeClient client = await _started.Task.WaitAsync(Token);
        await client.BecomeStubbornAsync();

        await process.DisposeAsync();

        await client.Gone.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(ClientEnd.Closed, (await process.Exited).End);
    }

    private ClientProcess Start(IReadOnlyList<string> arguments) =>
        ClientProcess.Start(FakeClient.Installation, arguments, _server.Port, _log);
}
