namespace PixelDesktopBridge.Core.Phone;

/// <summary>Shows that nothing on the phone has been unlocked for this application.</summary>
/// <param name="UserId">The user that commands over ADB run as. 0 is root, 2000 is the ordinary "shell".</param>
/// <param name="VerifiedBoot">"green" when the phone runs the software its manufacturer has signed.</param>
/// <param name="BootloaderLocked">"1" when it is locked.</param>
public sealed record PhoneSecurity(int UserId, string VerifiedBoot, string BootloaderLocked)
{
    internal const string Command = "id -u; getprop ro.boot.verifiedbootstate; getprop ro.boot.flash.locked";

    internal static PhoneSecurity Parse(string output)
    {
        string[] lines = output.ReplaceLineEndings("\n").Split('\n');
        return new PhoneSecurity(
            int.TryParse(lines[0], out int user) ? user : -1,
            lines.ElementAtOrDefault(1)?.Trim() ?? "",
            lines.ElementAtOrDefault(2)?.Trim() ?? "");
    }
}
