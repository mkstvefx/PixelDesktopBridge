namespace PixelDesktopBridge.Core.Adb;

/// <summary>State of a device as reported by the ADB server.</summary>
public enum AdbDeviceState
{
    Unknown,
    Connecting,
    Authorizing,

    /// <summary>The phone has not accepted this computer's debugging key yet.</summary>
    Unauthorized,

    /// <summary>The operating system refuses access to the USB interface (driver or permission problem).</summary>
    NoPermission,

    Offline,
    Bootloader,
    Recovery,

    /// <summary>Ready to accept commands.</summary>
    Online,
}

/// <summary>How the device reaches this computer.</summary>
public enum AdbConnectionType
{
    Unknown,
    Usb,
    Emulator,

    /// <summary>ADB over Wi-Fi or Ethernet. PixelDesktopBridge never starts a session over it.</summary>
    Network,
}

/// <summary>One entry of the ADB server's device list.</summary>
public sealed record AdbDevice
{
    public required string Serial { get; init; }

    public required AdbDeviceState State { get; init; }

    public AdbConnectionType Connection { get; init; } = AdbConnectionType.Unknown;

    /// <summary>Marketing model with spaces restored, for example "Pixel 9 Pro XL". Empty until authorized.</summary>
    public string Model { get; init; } = "";

    /// <summary>Hardware code name, for example "komodo". Empty until authorized.</summary>
    public string DeviceCode { get; init; } = "";

    /// <summary>Negotiated USB speed in Mbit/s, or null when the ADB server does not report it.</summary>
    public int? NegotiatedSpeedMbps { get; init; }

    /// <summary>Highest USB speed the phone supports in Mbit/s, or null when unknown.</summary>
    public int? MaxSpeedMbps { get; init; }

    public bool IsOnline => State == AdbDeviceState.Online;

    /// <summary>
    /// Derives the connection type from the serial number. ADB uses recognisable serials for everything that is not USB.
    /// </summary>
    internal static AdbConnectionType ClassifySerial(string serial)
    {
        if (serial.StartsWith("emulator-", StringComparison.Ordinal))
        {
            return AdbConnectionType.Emulator;
        }

        // "192.168.1.20:5555", "[fe80::1]:5555" or an mDNS name such as "adb-XXXX._adb-tls-connect._tcp".
        if (serial.Contains(':', StringComparison.Ordinal) || serial.Contains("._adb", StringComparison.Ordinal))
        {
            return AdbConnectionType.Network;
        }

        return AdbConnectionType.Usb;
    }
}
