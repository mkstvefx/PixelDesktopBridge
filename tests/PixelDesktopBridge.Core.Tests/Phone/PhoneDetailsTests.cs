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
        secondary=true
        option=
        desks=12
        panel=1
        keyboards=1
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
    public void A_ready_pixel_passes_every_check_but_is_not_called_verified()
    {
        IReadOnlyList<CompatibilityCheck> report = Compatibility.Evaluate(Device, PhoneDetails.Parse(Pixel));

        CompatibilityCheck model = Assert.Single(report, c => c.Outcome != CheckOutcome.Passed);
        Assert.Equal(("model", CheckOutcome.Warning), (model.Id, model.Outcome));
        Assert.Contains("Partially compatible", model.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("true", "null", "1", PhonePreparation.Ready)]
    [InlineData("false", "1", "1", PhonePreparation.Ready)]
    [InlineData("false", "1", "0", PhonePreparation.NeedsRestart)]
    [InlineData("true", "null", "0", PhonePreparation.NeedsRestart)]
    [InlineData("false", "null", "0", PhonePreparation.NeedsSetting)]
    [InlineData("false", "0", "0", PhonePreparation.NeedsSetting)]
    public void Knows_whether_the_phone_has_to_be_prepared(string feature, string setting, string shell, PhonePreparation expected)
    {
        PhoneDetails details = PhoneDetails.Parse($"desktop=true\nro.build.version.sdk=37\nfreeform_feature={feature}\nfreeform_setting={setting}\nfreeform_shell={shell}");

        Assert.Equal(expected, details.Preparation);
    }

    [Theory]
    [InlineData("desktop=true", "desktop=false", "desktop", CheckOutcome.Failed)]
    [InlineData("desktop=true", "desktop=", "desktop", CheckOutcome.Warning)]
    [InlineData("freeform_shell=1", "", "windows", CheckOutcome.Failed)]
    [InlineData("secondary=true", "secondary=false", "desktop", CheckOutcome.Failed)]
    [InlineData("panel=1", "panel=0", "panel", CheckOutcome.Warning)]
    [InlineData("keyboards=1", "", "keyboard", CheckOutcome.Warning)]
    [InlineData("usb_powered=true", "usb_powered=false", "power", CheckOutcome.Warning)]
    public void Names_what_is_missing(string original, string changed, string check, CheckOutcome expected)
    {
        IReadOnlyList<CompatibilityCheck> report =
            Compatibility.Evaluate(Device, PhoneDetails.Parse(Pixel.Replace(original, changed, StringComparison.Ordinal)));

        CompatibilityCheck failed = Assert.Single(report, c => c.Outcome != CheckOutcome.Passed && c.Id != "model");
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

    [Theory]
    [InlineData("komodo", 37, CompatibilityLevel.Partial)]
    [InlineData("komodo", 36, CompatibilityLevel.NotTested)] // a result counts only for the Android it was seen with
    [InlineData("blazer", 37, CompatibilityLevel.NotTested)]
    [InlineData("a phone of the future", 40, CompatibilityLevel.NotTested)]
    public void Calls_no_phone_compatible_without_a_result(string device, int apiLevel, CompatibilityLevel expected)
    {
        PhoneDetails details = PhoneDetails.Parse(Pixel) with { DeviceCode = device, ApiLevel = apiLevel };

        Assert.Equal(expected, Compatibility.Judge(details));
        Assert.Equal(CompatibilityLevel.Unsupported, Compatibility.Judge(details with { SupportsDesktopMode = false }));
    }

    [Fact]
    public void Every_result_is_in_the_documentation()
    {
        string folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "global.json")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        string table = File.ReadAllText(Path.Combine(folder, "docs", "COMPATIBILITY.md"));

        Assert.All(KnownPhones.All, p => Assert.Contains($"| {p.Model} (`{p.DeviceCode}`) | {Compatibility.Name(p.Level)} |", table, StringComparison.Ordinal));
    }
}
