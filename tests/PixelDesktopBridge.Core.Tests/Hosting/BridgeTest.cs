using Microsoft.Extensions.Logging.Abstractions;
using PixelDesktopBridge.Core.Diagnostics;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Settings;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Hosting;

/// <summary>The application without its windows, with a fake phone.</summary>
public abstract class BridgeTest : IAsyncLifetime
{
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"pdb-{Guid.NewGuid():N}.json");
    private readonly FakeEngine _engine = new();

    protected BridgeTest()
    {
        Settings = new SettingsStore(_settingsFile, NullLogger<SettingsStore>.Instance);
        Bridge = Create();
    }

    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    protected SettingsStore Settings { get; }

    protected Redactor Redactor { get; } = new();

    protected Bridge Bridge { get; set; }

    private protected FakePhone Phone => _engine.Phone;

    private protected TestLog Log => _engine.Log;

    private protected Core.Phone.PhoneShell FakeShell => new(_engine.Adb);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await Bridge.DisposeAsync();
        await _engine.DisposeAsync();
        File.Delete(_settingsFile);
        GC.SuppressFinalize(this);
    }

    protected static Task UntilAsync(Func<bool> condition) => FakeEngine.UntilAsync(condition);

    protected Bridge Create(bool acceptsEmulators = false, TimeSpan? restart = null) =>
        new(_engine.Services(), Settings, Redactor, () => [new Screen(new(0, 0, 1920, 1200), new(0, 0, 1920, 1140), 1.25)])
        {
            AcceptsEmulators = acceptsEmulators,
            Patience = (restart ?? TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(20)),
        };

    protected async Task<BridgeState> UntilAsync(BridgeStage stage)
    {
        try
        {
            await UntilAsync(() => Bridge.State.Stage == stage);
        }
        catch (OperationCanceledException)
        {
            Assert.Fail($"Expected {stage}, but it stayed at {Bridge.State}");
        }

        return Bridge.State;
    }

    protected Task UntilAsync(SessionPhase phase) => UntilAsync(() => Bridge.State.Session?.Phase == phase);

    /// <summary>A desktop that is open.</summary>
    protected async Task OpenDesktopAsync()
    {
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.Ready);
        Bridge.StartDesktop();
        await UntilAsync(SessionPhase.Running);
    }
}
