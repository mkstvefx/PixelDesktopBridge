using Microsoft.Extensions.Logging.Abstractions;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Tests.Session;
using PixelDesktopBridge.Core.Workspaces;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Workspaces;

public class WorkspaceStorageTests : SessionTest
{
    private static readonly SavedWorkspace First = new()
    {
        Width = 1920, Height = 1080, Density = 160, Windows = [new SavedWindow("com.a.b", 1, SavedWindowState.Normal, 10, 20, 800, 600)],
    };

    private WorkspaceStorage Storage => new(Services(FakeClient.Installation, Fast).Adb, NullLogger<WorkspaceStorage>.Instance);

    [Fact]
    public async Task It_is_on_the_phone_and_comes_back()
    {
        Assert.Null(await Storage.LoadAsync(FakePhone.Serial, cancellationToken: Token));

        await Storage.SaveAsync(FakePhone.Serial, First, cancellationToken: Token);

        Assert.True(First.IsSameAs((await Storage.LoadAsync(FakePhone.Serial, cancellationToken: Token))!));
        Assert.Contains("com.a.b", System.Text.Encoding.UTF8.GetString(Phone.Files["default/session.json"]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_damaged_file_gives_way_to_the_one_before()
    {
        await Storage.SaveAsync(FakePhone.Serial, First, cancellationToken: Token);
        await Storage.SaveAsync(FakePhone.Serial, First with { Density = 200 }, cancellationToken: Token);
        Phone.Files["default/session.json"] = Phone.Files["default/session.json"][..20];

        Assert.Equal(160, (await Storage.LoadAsync(FakePhone.Serial, cancellationToken: Token))!.Density);

        Phone.Files.Remove("default/session.json"); // interrupted between the two steps
        Assert.Equal(160, (await Storage.LoadAsync(FakePhone.Serial, cancellationToken: Token))!.Density);
    }

    [Fact]
    public async Task A_phone_without_room_keeps_what_it_has()
    {
        await Storage.SaveAsync(FakePhone.Serial, First, cancellationToken: Token);
        Phone.IsFull = true;

        await Assert.ThrowsAsync<AdbException>(() => Storage.SaveAsync(FakePhone.Serial, First with { Density = 200 }, cancellationToken: Token));

        Assert.Equal(160, (await Storage.LoadAsync(FakePhone.Serial, cancellationToken: Token))!.Density);
    }

    [Fact]
    public async Task Workspaces_do_not_get_in_each_others_way()
    {
        await Storage.SaveAsync(FakePhone.Serial, First, cancellationToken: Token);
        await Storage.SaveAsync(FakePhone.Serial, First with { Density = 200 }, "work", Token);

        Assert.Equal(160, (await Storage.LoadAsync(FakePhone.Serial, cancellationToken: Token))!.Density);
        Assert.Equal(200, (await Storage.LoadAsync(FakePhone.Serial, "work", Token))!.Density);
        await Assert.ThrowsAsync<ArgumentException>(() => Storage.LoadAsync(FakePhone.Serial, "../x", Token));

        await Storage.RemoveAllAsync(FakePhone.Serial, Token);
        Assert.Empty(Phone.Files);
    }
}
