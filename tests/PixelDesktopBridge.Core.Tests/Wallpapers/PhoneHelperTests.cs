using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Wallpapers;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Wallpapers;

public sealed class PhoneHelperTests : IAsyncDisposable
{
    private readonly FakeEngine _engine = new();

    [Fact]
    public async Task Its_file_does_not_stay_when_the_desktop_is_closed_before_the_program_runs()
    {
        await _engine.Phone.PlugInAsync();
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int files = 0;
        _engine.Phone.OnHelperFile = () =>
        {
            files++;
            closing.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PhoneHelper.StartAsync(
            _engine.Adb, FakePhone.Serial, FakeClient.Installation.ServerPath, "Gallery", null, closing.Token));

        Assert.Equal(1, files);
        await FakeEngine.UntilAsync(() => _engine.Phone.HelperFiles.IsEmpty);
    }

    public ValueTask DisposeAsync() => _engine.DisposeAsync();
}
