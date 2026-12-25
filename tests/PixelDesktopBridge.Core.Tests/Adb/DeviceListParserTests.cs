using PixelDesktopBridge.Core.Adb;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Adb;

public sealed class DeviceListParserTests
{
    [Fact]
    public void Proto_text_reports_connection_and_speed()
    {
        const string Text = """
            device {
              serial: "3A111FDJH000AB"
              state: DEVICE
              bus_address: "1-2"
              product: "komodo"
              model: "Pixel_9_Pro_XL"
              device: "komodo"
              connection_type: USB
              negotiated_speed: 480
              max_speed: 10000
              transport_id: 4
            }
            device { serial: "192.168.1.20:5555" state: DEVICE model: "Pixel_8" connection_type: SOCKET transport_id: 5 }
            device { serial: "emulator-5554" state: OFFLINE connection_type: SOCKET }
            """;

        IReadOnlyList<AdbDevice> devices = DeviceListParser.ParseProtoText(Text);

        Assert.Collection(
            devices,
            pixel =>
            {
                Assert.Equal("3A111FDJH000AB", pixel.Serial);
                Assert.True(pixel.IsOnline);
                Assert.Equal("Pixel 9 Pro XL", pixel.Model);
                Assert.Equal("komodo", pixel.DeviceCode);
                Assert.Equal(AdbConnectionType.Usb, pixel.Connection);
                Assert.Equal(480, pixel.NegotiatedSpeedMbps);
                Assert.Equal(10000, pixel.MaxSpeedMbps);
            },
            wireless => Assert.Equal(AdbConnectionType.Network, wireless.Connection),
            emulator =>
            {
                Assert.Equal(AdbConnectionType.Emulator, emulator.Connection);
                Assert.Equal(AdbDeviceState.Offline, emulator.State);
                Assert.Null(emulator.NegotiatedSpeedMbps);
            });
    }

    [Fact]
    public void Proto_text_ignores_unknown_and_nested_fields()
    {
        const string Text = "future { nested { a: 1 } b: \"x}\" } device { extra { q: 2 } serial: \"A\\\"B\" state: UNAUTHORIZED } trailing: 7";

        AdbDevice device = Assert.Single(DeviceListParser.ParseProtoText(Text));

        Assert.Equal("A\"B", device.Serial);
        Assert.Equal(AdbDeviceState.Unauthorized, device.State);
    }

    [Theory]
    [InlineData("")]
    [InlineData("device {")]
    [InlineData("device { serial: \"unterminated")]
    [InlineData("}}}{{{")]
    [InlineData("device { serial }")]
    [InlineData(":::;;;,,,")]
    public void Proto_text_survives_malformed_input(string text) => Assert.True(DeviceListParser.ParseProtoText(text).Count <= 1);

    [Fact]
    public void Lines_cover_all_states()
    {
        const string Text = """
            3A111FDJH000AB         device product:komodo model:Pixel_9_Pro_XL device:komodo transport_id:3
            0A041FDD4003EY         unauthorized transport_id:2
            17301FDEE0012Q         no permissions (user in plugdev group; are your udev rules wrong?); see [http://developer.android.com/tools/device.html] transport_id:9
            emulator-5554          device product:sdk_gphone64_x86_64 model:sdk_gphone64_x86_64 device:emu64xa transport_id:1
            adb-3A111FDJH000AB-abcdef._adb-tls-connect._tcp device model:Pixel_9_Pro_XL
            """;

        IReadOnlyList<AdbDevice> devices = DeviceListParser.ParseLines(Text);

        Assert.Equal(
            [AdbDeviceState.Online, AdbDeviceState.Unauthorized, AdbDeviceState.NoPermission, AdbDeviceState.Online, AdbDeviceState.Online],
            devices.Select(d => d.State));
        Assert.Equal(
            [AdbConnectionType.Usb, AdbConnectionType.Usb, AdbConnectionType.Usb, AdbConnectionType.Emulator, AdbConnectionType.Network],
            devices.Select(d => d.Connection));
        Assert.Equal("Pixel 9 Pro XL", devices[0].Model);
        Assert.Equal("", devices[1].Model);
    }
}
