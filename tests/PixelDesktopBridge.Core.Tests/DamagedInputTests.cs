using System.Text;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Phone;
using Xunit;

namespace PixelDesktopBridge.Core.Tests;

/// <summary>
/// Whatever arrives from the phone, reading it must neither fail nor take long: an app can give its display any name, for example.
/// </summary>
public sealed class DamagedInputTests
{
    private const int Rounds = 400;

    private const string Devices = """
        device { serial: "3A111FDJH000AB" state: DEVICE model: "Pixel_9_Pro_XL" device: "komodo" connection_type: USB negotiated_speed: 480 }
        """;

    private const string Client = "[server] INFO: New display: 1920x1080/160 (id=2)\nINFO: Texture: 1920x1080\nINFO: 60 fps\nINFO: Renderer: direct3d11\n";

    private static readonly string[] _surprises =
        ["99999999999999999999", "-", "٣٤", "\0", "\r", "\n", "\"", "{", "}", "[", "]", "\\", "\uD800", "=", ":", " ", "Display id 0: ", "Task=", "#windows\n"];

    [Theory]
    [InlineData("displays-37.0.txt")]
    [InlineData("displays-37.2.txt")]
    [InlineData("containers-37.0.txt")]
    [InlineData("containers-37.2.txt")]
    public void Damaged_answers_of_the_phone_are_survived(string sample)
    {
        string text = Sample.Read(sample);
        foreach (string damaged in Damage(text))
        {
            PhoneDisplay.ParseList(damaged);
            DisplayWindows.Parse(damaged);
            PhoneStatus.Parse(damaged + "\n#power\n" + damaged + "\n#windows\n" + damaged);
            PhoneDetails.Parse(damaged);
            PhoneSecurity.Parse(damaged);
        }
    }

    [Fact]
    public void Damaged_device_lists_and_client_messages_are_survived()
    {
        foreach (string damaged in Damage(Devices).Concat(Damage(Client)))
        {
            DeviceListParser.ParseProtoText(damaged);
            DeviceListParser.ParseLines(damaged);
            foreach (string line in damaged.Split('\n'))
            {
                ClientMessage.Parse(ClientMessage.WithoutFileNames(line));
            }
        }
    }

    [Fact]
    public void A_number_that_does_not_fit_is_no_display()
    {
        string text = Sample.Read("displays-37.2.txt").Replace("Display id 2:", "Display id 99999999999:", StringComparison.Ordinal);

        Assert.Equal(0, Assert.Single(PhoneDisplay.ParseList(text)).Id);
    }

    [Fact]
    public void Endless_nesting_does_not_exhaust_the_stack()
    {
        string text = string.Concat(Enumerable.Repeat("a{", 200_000));

        Assert.Empty(DeviceListParser.ParseProtoText(text));
    }

    [Fact(Timeout = 10_000)]
    public Task A_name_that_is_made_to_waste_time_does_not()
    {
        const string Piece = "\", displayId 1, displayGroupId 1,";
        string text = "Display id 5: DisplayInfo{\"" + string.Concat(Enumerable.Repeat(Piece, 30_000));

        return Task.Run(() => Assert.Empty(PhoneDisplay.ParseList(text)), TestContext.Current.CancellationToken);
    }

    /// <summary>The same damage every time, so that a failure can be repeated.</summary>
    private static IEnumerable<string> Damage(string text)
    {
        var random = new Random(17);
        for (int round = 0; round < Rounds; round++)
        {
            var damaged = new StringBuilder(text);
            for (int i = random.Next(1, 12); i > 0 && damaged.Length > 1; i--)
            {
                int position = random.Next(damaged.Length);
                switch (random.Next(4))
                {
                    case 0:
                        damaged.Remove(position, Math.Min(random.Next(1, 200), damaged.Length - position));
                        break;
                    case 1:
                        damaged[position] = (char)random.Next(0x250);
                        break;
                    case 2:
                        damaged.Insert(position, damaged.ToString(position, Math.Min(random.Next(1, 200), damaged.Length - position)));
                        break;
                    default:
                        damaged.Insert(position, _surprises[random.Next(_surprises.Length)]);
                        break;
                }
            }

            // Longer digits in the places where numbers are expected find more than damage at random.
            yield return round % 4 == 0 ? damaged.Replace("1", "123456789012").ToString() : damaged.ToString();
        }
    }
}
