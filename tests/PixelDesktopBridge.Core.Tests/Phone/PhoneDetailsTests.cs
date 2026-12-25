using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Phone;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Phone;

public sealed class PhoneDetailsTests
{
    private const string Pixel = """
        ro.product.manufacturer=Google
        ro.product.model=Pixel 9 Pro XL
        ro.product.device=komodo
        ro.build.version.release=17
        ro.build.version.sdk=37
        ro.build.version.sdk_full=37.2
        ro.build.version.security_patch=2026-12-05
        ro.build.display.id=CP4A.261205.001
        ro.boot.qemu=
        desktop=true
        freeform_feature=true
        freeform_setting=null
        window_shell=1
        freeform_shell=1
        boot_count=41
        usb_powered=true
        battery=83
        """;

    private static readonly AdbDevice Device = new()
    {
        Serial = "3A111FDJH000AB",
        State = AdbDeviceState.Online,
        Connection = AdbConnectionType.Usb,
        NegotiatedSpeedMbps = 10000,
    };

    [Fact]
    public void Reads_a_pixel()
    {
        PhoneDetails details = PhoneDetails.Parse(Pixel);

        Assert.Equal("Pixel 9 Pro XL", details.Model);
        Assert.Equal(("17", 37, "37.2"), (details.AndroidRelease, details.ApiLevel, details.FullApiLevel));
        Assert.True(details.IsPixel);
        Assert.False(details.IsEmulator);
        Assert.True(details.SupportsDesktopMode);
        Assert.True(details.WindowShellAnswers);
        Assert.Equal((41, 83, true), (details.BootCount, details.BatteryLevel, details.IsUsbPowered));
        Assert.False(details.HasUnfinishedSession);
        Assert.True(PhoneDetails.Parse(Pixel + "\nunfinished=1").HasUnfinishedSession);
    }

    [Fact]
    public void A_ready_pixel_passes_every_check() =>
        Assert.All(Compatibility.Evaluate(Device, PhoneDetails.Parse(Pixel)), c => Assert.Equal(CheckOutcome.Passed, c.Outcome));

    [Theory]
    [InlineData("true", "null", "1", PhonePreparation.Ready)]
    [InlineData("false", "1", "1", PhonePreparation.Ready)]
    [InlineData("false", "1", "0", PhonePreparation.NeedsRestart)]
    [InlineData("true", "null", "0", PhonePreparation.NeedsRestart)]
    [InlineData("false", "null", "0", PhonePreparation.NeedsSetting)]
    [InlineData("false", "0", "0", PhonePreparation.NeedsSetting)]
    public void Knows_whether_the_phone_has_to_be_prepared(string feature, string setting, string shell, PhonePreparation expected)
    {
        PhoneDetails details = PhoneDetails.Parse($"freeform_feature={feature}\nfreeform_setting={setting}\nfreeform_shell={shell}");

        Assert.Equal(expected, details.Preparation);
    }

    [Theory]
    [InlineData("ro.build.version.sdk=37", "ro.build.version.sdk=36", "android", CheckOutcome.Failed)]
    [InlineData("desktop=true", "desktop=false", "desktop", CheckOutcome.Failed)]
    [InlineData("desktop=true", "desktop=", "desktop", CheckOutcome.Warning)]
    [InlineData("freeform_shell=1", "", "windows", CheckOutcome.Failed)]
    [InlineData("device=komodo", "device=blazer", "model", CheckOutcome.Warning)]
    [InlineData("manufacturer=Google", "manufacturer=samsung", "model", CheckOutcome.Warning)]
    [InlineData("usb_powered=true", "usb_powered=false", "power", CheckOutcome.Warning)]
    public void Names_what_is_missing(string original, string changed, string check, CheckOutcome expected)
    {
        IReadOnlyList<CompatibilityCheck> report =
            Compatibility.Evaluate(Device, PhoneDetails.Parse(Pixel.Replace(original, changed, StringComparison.Ordinal)));

        CompatibilityCheck failed = Assert.Single(report, c => c.Outcome != CheckOutcome.Passed);
        Assert.Equal((check, expected), (failed.Id, failed.Outcome));
    }

    [Theory]
    [InlineData(AdbConnectionType.Network, 10000, CheckOutcome.Failed)]
    [InlineData(AdbConnectionType.Emulator, null, CheckOutcome.Warning)]
    [InlineData(AdbConnectionType.Usb, 12, CheckOutcome.Warning)]
    [InlineData(AdbConnectionType.Usb, 480, CheckOutcome.Passed)]
    [InlineData(AdbConnectionType.Usb, null, CheckOutcome.Passed)]
    public void Judges_the_connection(AdbConnectionType type, int? speed, CheckOutcome expected)
    {
        AdbDevice device = Device with { Connection = type, NegotiatedSpeedMbps = speed };

        Assert.Equal(expected, Compatibility.Evaluate(device, PhoneDetails.Parse(Pixel)).Single(c => c.Id == "connection").Outcome);
    }
}
