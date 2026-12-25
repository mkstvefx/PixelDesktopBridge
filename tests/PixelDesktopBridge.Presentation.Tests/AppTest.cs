using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Settings;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Presentation.Tests;

/// <summary>The whole application apart from its window, with a fake phone. Tests begin with "await Ui".</summary>
public abstract class AppTest : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pdb-app-").FullName;
    private readonly FakeAdbServer _server = new();

    protected AppTest()
    {
        Phone = new FakePhone(_server);
        Platform = new FakePlatform(Ui);
        Engine = new Engine(new EngineOptions
        {
            ProgramFolder = "not used",
            DataFolder = _folder,
            GetScreens = () => [new Screen(new(0, 0, 1920, 1200), new(0, 0, 1920, 1140), 1.25)],
            AdbPort = _server.Port,
            Installation = FakeClient.Installation,
            Timings = FakeEngine.Fast,
            Web = Web,
        });
    }

    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    protected Engine Engine { get; }

    protected AppViewModel App { get; private set; } = null!;

    protected string Folder => _folder;

    private protected UiThread Ui { get; } = new();

    private protected FakePhone Phone { get; }

    private protected FakeWeb Web { get; } = new();

    private protected FakePlatform Platform { get; }

    public async ValueTask InitializeAsync()
    {
        await Ui;
        App = new AppViewModel(Engine, Platform, "1.2.3");
    }

    public async ValueTask DisposeAsync()
    {
        await Ui;
        await App.DisposeAsync();
        await _server.DisposeAsync();
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join('\n', Engine.Log.Recent.Select(e => e.ToString()).Append("--- phone").Concat(Phone.Log)));
        Ui.Dispose();
        Directory.Delete(_folder, recursive: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Waits on the thread of the user interface, so that updates come through.</summary>
    protected async Task UntilAsync(Func<bool> condition, string expectation = "")
    {
        try
        {
            await FakeEngine.UntilAsync(condition);
        }
        catch (OperationCanceledException)
        {
            Assert.Fail($"{expectation} Now: {App.Situation}, notice: {App.Notice}");
        }
    }

    protected Task UntilTitleAsync(string title) => UntilAsync(() => App.Situation.Title == title, $"Expected \"{title}\".");

    protected async Task ConnectAsync()
    {
        await Phone.PlugInAsync();
        App.Start();
        await UntilTitleAsync("Pixel 9 Pro XL is ready");
    }

    protected async Task OpenDesktopAsync()
    {
        await ConnectAsync();
        await App.DoMainActionCommand.ExecuteAsync(null);
        await UntilTitleAsync("The desktop is open");
    }

    protected static string ValueOf(IEnumerable<Fact> facts, string label) => facts.Single(f => f.Label == label).Value;
}
