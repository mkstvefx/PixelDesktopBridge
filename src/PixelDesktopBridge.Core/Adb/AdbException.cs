namespace PixelDesktopBridge.Core.Adb;

/// <summary>Reason an ADB operation failed, so callers can react without parsing messages.</summary>
public enum AdbFailure
{
    /// <summary>The ADB server refused the request for a reason not covered below.</summary>
    Rejected,

    /// <summary>Nothing is listening on the ADB server port.</summary>
    ServerUnavailable,

    /// <summary>The device is not attached, or it disappeared while a command was running.</summary>
    DeviceGone,

    /// <summary>The phone has not authorized this computer.</summary>
    Unauthorized,

    /// <summary>The peer sent something that is not valid ADB traffic.</summary>
    Protocol,

    /// <summary>The command did not finish in time.</summary>
    Timeout,
}

/// <summary>An ADB operation failed.</summary>
public sealed class AdbException : Exception
{
    public AdbException()
        : this(AdbFailure.Rejected, "The ADB operation failed.")
    {
    }

    public AdbException(string message)
        : this(AdbFailure.Rejected, message)
    {
    }

    public AdbException(string message, Exception innerException)
        : this(AdbFailure.Rejected, message, innerException)
    {
    }

    public AdbException(AdbFailure failure, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Failure = failure;
    }

    public AdbFailure Failure { get; }

    /// <summary>Maps the text of a FAIL reply to a failure category.</summary>
    internal static AdbException FromServerMessage(string message)
    {
        AdbFailure failure = message switch
        {
            _ when message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) => AdbFailure.Unauthorized,
            _ when message.Contains("still authorizing", StringComparison.OrdinalIgnoreCase) => AdbFailure.Unauthorized,
            _ when message.Contains("not found", StringComparison.OrdinalIgnoreCase) => AdbFailure.DeviceGone,
            _ when message.Contains("no devices", StringComparison.OrdinalIgnoreCase) => AdbFailure.DeviceGone,
            _ when message.Contains("offline", StringComparison.OrdinalIgnoreCase) => AdbFailure.DeviceGone,
            _ when message.Contains("closed", StringComparison.OrdinalIgnoreCase) => AdbFailure.DeviceGone,
            _ => AdbFailure.Rejected,
        };
        return new AdbException(failure, message);
    }
}
