using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Session;

/// <summary>The computer's side of the guardian. tests/android/guardian-test.sh runs the script itself.</summary>
public sealed class GuardianTests : IAsyncLifetime
{
    private readonly FakeAdbServer _server = new();
    private readonly TestLog _log = new();
    private readonly FakePhone _phone;

    public GuardianTests() => _phone = new FakePhone(_server);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _phone.PlugInAsync();

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public void Both_sides_mean_the_same_file() =>
        Assert.Contains($"STATE=${{PDB_STATE:-{Guardian.StateFile}}}\n", Guardian.ReadScript(), StringComparison.Ordinal);

    [Fact]
    public async Task Answers_belong_to_their_commands()
    {
        await using Guardian guardian = await StartAsync();

        Task<bool> off = guardian.SetPanelAsync(on: false, Token);
        Task<bool> setting = guardian.SetAsync("global", "stay_on_while_plugged_in", "7", Token);
        Task<bool> on = guardian.SetPanelAsync(on: true, Token);

        bool[] answers = await Task.WhenAll(off, setting, on);

        Assert.DoesNotContain(false, answers);
        Assert.Equal(["guardian started", "panel off", "set global stay_on_while_plugged_in 7", "panel on"], _phone.Log);
    }

    [Fact]
    public async Task A_refusal_is_passed_on()
    {
        _phone.RefusesPanelOff = true;
        await using Guardian guardian = await StartAsync();

        Assert.False(await guardian.SetPanelAsync(on: false, Token));
    }

    [Fact]
    public async Task Reports_what_happens_at_the_phone()
    {
        await using Guardian guardian = await StartAsync();
        var events = new List<GuardianEvent>();
        guardian.Reported += e => { lock (events) { events.Add(e); } };

        await _phone.ReportAsync("event panel relit");
        await _phone.ReportAsync("event panel on");
        await _phone.ReportAsync("event power button");
        await guardian.SetPanelAsync(on: true, Token); // its answer comes after the events

        Assert.Equal([GuardianEvent.PanelRelit, GuardianEvent.PanelOn, GuardianEvent.PowerButton], events);
    }

    [Fact]
    public async Task Knows_whether_the_phone_has_confirmed_the_end()
    {
        await using Guardian guardian = await StartAsync();

        Assert.True(await guardian.EndAsync());
        Assert.True(await guardian.Ended);
        AdbException error = await Assert.ThrowsAsync<AdbException>(() => guardian.SetPanelAsync(on: false, Token));
        Assert.Equal(AdbFailure.DeviceGone, error.Failure);
    }

    [Fact]
    public async Task A_lost_connection_is_not_taken_for_a_confirmation()
    {
        await using Guardian guardian = await StartAsync();
        await guardian.SetPanelAsync(on: false, Token);

        _server.DropShells();

        Assert.False(await guardian.Ended.WaitAsync(Token));
        Assert.False(await guardian.EndAsync());
        while (_phone.Log.Last() != "restored by itself")
        {
            await Task.Delay(10, Token);
        }
    }

    [Fact]
    public async Task A_helper_that_does_not_start_is_an_error()
    {
        _server.OnInteractiveShell = (_, _) => new InteractiveShell { OnStart = send => send("sh: syntax error\n"), OnLine = (_, _) => Task.FromResult<int?>(1) };
        Task<Guardian> start = StartAsync();
        await Task.Delay(50, Token);

        _server.DropShells();

        Assert.Equal(AdbFailure.DeviceGone, (await Assert.ThrowsAsync<AdbException>(() => start)).Failure);
    }

    [Fact]
    public void The_script_has_the_line_ends_of_the_phone()
    {
        string script = Guardian.ReadScript();

        Assert.DoesNotContain('\r', script);
        Assert.InRange(script.Length, 1000, ushort.MaxValue); // the longest command that ADB takes
    }

    private Task<Guardian> StartAsync() => Guardian.StartAsync(new AdbClient(_server.Port), FakePhone.Serial, new LoggerFor<Guardian>(_log), Token);
}
