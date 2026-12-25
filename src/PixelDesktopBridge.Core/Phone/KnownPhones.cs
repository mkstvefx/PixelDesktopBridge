namespace PixelDesktopBridge.Core.Phone;

/// <summary>How far a phone is known to work. Only what somebody has seen on that phone counts.</summary>
public enum CompatibilityLevel
{
    /// <summary>Its Android has no native Desktop Mode, or something else that a session cannot do without is missing.</summary>
    Unsupported,

    /// <summary>It reports everything a session needs, and nobody has reported a result yet.</summary>
    NotTested,

    /// <summary>The desktop was seen on this phone, but not everything has been confirmed.</summary>
    Partial,

    /// <summary>The whole hardware test has passed on this phone.</summary>
    Verified,
}

/// <summary>A result that somebody has reported from a real phone. See docs/COMPATIBILITY.md, which has the same entries.</summary>
/// <param name="DeviceCode">Code name of the hardware.</param>
/// <param name="Model">Its name in shops.</param>
/// <param name="ApiLevel">The version of Android it was seen with.</param>
/// <param name="Level">How far it is known to work.</param>
/// <param name="Result">What was seen.</param>
public sealed record KnownPhone(string DeviceCode, string Model, int ApiLevel, CompatibilityLevel Level, string Result);

/// <summary>
/// Results from real phones. They only change what is said about a phone and never what is done with it: that depends on what the phone
/// reports about itself.
/// </summary>
public static class KnownPhones
{
    /// <summary>The phone that development and the hardware test are about.</summary>
    public const string Reference = "komodo";

    public static IReadOnlyList<KnownPhone> All { get; } =
    [
        new(Reference, "Pixel 9 Pro XL", 37, CompatibilityLevel.Partial, "The desktop has worked on this model with version 1.0.0. What has changed since then is not confirmed yet."),
    ];

    public static KnownPhone? Find(PhoneDetails details) =>
        All.FirstOrDefault(p => p.DeviceCode == details.DeviceCode && p.ApiLevel == details.ApiLevel);
}
