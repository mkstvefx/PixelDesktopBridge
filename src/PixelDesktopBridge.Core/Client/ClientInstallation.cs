namespace PixelDesktopBridge.Core.Client;

/// <summary>Where the programs that come with the application are.</summary>
/// <param name="ClientPath">scrcpy, exactly as released.</param>
/// <param name="ServerPath">The part of scrcpy that runs on the phone, with the changes in packaging/scrcpy.</param>
/// <param name="AdbPath">adb, as released with scrcpy.</param>
public sealed record ClientInstallation(string ClientPath, string ServerPath, string AdbPath)
{
    /// <summary>Layout of the folder "scrcpy" next to the application.</summary>
    public static ClientInstallation InFolder(string folder)
    {
        string extension = OperatingSystem.IsWindows() ? ".exe" : "";
        return new ClientInstallation(
            Path.Combine(folder, "scrcpy" + extension),
            Path.Combine(folder, "pixeldesktopbridge-server"),
            Path.Combine(folder, "adb" + extension));
    }

    /// <summary>Files that should be there but are not.</summary>
    public IReadOnlyList<string> FindMissingFiles() => [.. new[] { ClientPath, ServerPath, AdbPath }.Where(path => !File.Exists(path))];
}
