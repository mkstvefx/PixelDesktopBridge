using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Wallpapers;

namespace PixelDesktopBridge.Core.Workspaces;

/// <summary>
/// Keeps workspaces on the phone, in the private folder that Android gives to its shell. Other apps cannot read it, it survives a restart, and
/// it does not matter which computer the phone is connected to. This computer keeps no copy.
/// </summary>
/// <remarks>
/// One folder for each workspace. A file is written to the side and checked first, and then takes the place of the last one, which
/// stays as "previous". So whenever the cable is pulled, at least one of the two is complete.
/// </remarks>
public sealed partial class WorkspaceStorage(AdbClient adb, ILogger<WorkspaceStorage> logger)
{
    /// <summary>The only one so far.</summary>
    public const string Default = "default";

    internal const string Root = "/data/user_de/0/com.android.shell/files/pixeldesktopbridge";

    private const string Missing = "-";

    /// <summary>Returns the workspace that was saved last, or null if there is none that can be used.</summary>
    public async Task<SavedWorkspace?> LoadAsync(string serial, string name = Default, CancellationToken cancellationToken = default)
    {
        string folder = Folder(name);
        ShellResult result = await adb.ShellAsync(
            serial,
            $"for f in session previous; do base64 -w 0 {folder}/$f.json 2> /dev/null || echo -n {Missing}; echo; done",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        string[] files = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string file in files.Where(f => f != Missing))
        {
            if (Decode(file) is { } json && SavedWorkspace.Parse(json) is { } saved)
            {
                return saved;
            }

            LogDamaged();
        }

        return null;
    }

    /// <summary>Saves a workspace. Returns only after the phone has confirmed that the file is there and complete.</summary>
    public async Task SaveAsync(string serial, SavedWorkspace workspace, string name = Default, CancellationToken cancellationToken = default)
    {
        byte[] json = Encoding.UTF8.GetBytes(workspace.ToJson());
        string folder = Folder(name);
        ShellResult result = await adb.ShellAsync(
            serial,
            $"umask 077; mkdir -p {folder} && cd {folder} && echo {Convert.ToBase64String(json)} | base64 -d > new.json && sync new.json"
                + $" && [ \"$(sha256sum < new.json | cut -c1-64)\" = {Convert.ToHexStringLower(SHA256.HashData(json))} ]"
                + " && { [ ! -f session.json ] || mv -f session.json previous.json; } && mv -f new.json session.json && sync . && echo saved",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.Output.Trim() != "saved")
        {
            throw new AdbException(AdbFailure.Rejected, $"The phone did not save the workspace: {result.FirstMessage}");
        }
    }

    /// <summary>
    /// Keeps a copy of the desktop's wallpaper with the workspace. This is a file like any other to Android, and has nothing to do with the
    /// wallpaper of the phone. Pictures that no saved workspace needs any more are removed.
    /// </summary>
    /// <returns>The checksum by which the workspace refers to it.</returns>
    public async Task<string> SaveWallpaperAsync(string serial, byte[] picture, string name = Default, CancellationToken cancellationToken = default)
    {
        string checksum = WallpaperStore.ChecksumOf(picture);
        string folder = Folder(name);
        string file = FileOf(folder, checksum);
        string isThere = $"[ \"$(sha256sum < {file} 2> /dev/null | cut -c1-64)\" = {checksum} ]";
        ShellResult result = await adb.ShellAsync(
            serial,
            $"umask 077; mkdir -p {folder} && cd {folder} && {{ {isThere} && echo there; for f in wallpaper-*.jpg; do"
                + $" [ $f = wallpaper-{checksum}.jpg ] || {{ c=${{f#wallpaper-}}; grep -qF ${{c%.jpg}} session.json previous.json 2> /dev/null || rm -f $f; }}; done; echo done; }}",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        string[] answer = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (answer is not [.., "done"])
        {
            throw new AdbException(AdbFailure.Rejected, $"The phone did not save the wallpaper: {result.FirstMessage}");
        }

        if (answer[0] != "there")
        {
            string temporary = $"{folder}/wallpaper.new";
            await adb.SendFileAsync(serial, picture, temporary, cancellationToken).ConfigureAwait(false);
            result = await adb.ShellAsync(serial, $"mv -f {temporary} {file} && {isThere} && echo saved", cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.Output.Trim() != "saved")
            {
                throw new AdbException(AdbFailure.Rejected, $"The phone did not save the wallpaper: {result.FirstMessage}");
            }
        }

        return checksum;
    }

    /// <summary>The wallpaper that was saved with a workspace, or null if it is missing or damaged.</summary>
    public async Task<byte[]?> LoadWallpaperAsync(string serial, string checksum, string name = Default, CancellationToken cancellationToken = default)
    {
        ShellResult result = await adb.ShellAsync(
            serial, $"base64 -w 0 {FileOf(Folder(name), checksum)} 2> /dev/null", cancellationToken: cancellationToken).ConfigureAwait(false);
        return Decode(result.Output.Trim()) is { } picture && WallpaperStore.IsPicture(picture) && WallpaperStore.ChecksumOf(picture) == checksum ? picture : null;
    }

    /// <summary>Removes everything this application keeps on the phone.</summary>
    public async Task RemoveAllAsync(string serial, CancellationToken cancellationToken = default) =>
        await adb.ShellAsync(serial, $"rm -rf {Root}", cancellationToken: cancellationToken).ConfigureAwait(false);

    private static string Folder(string name) =>
        name.Length is > 0 and <= 40 && name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
            ? $"{Root}/{name}"
            : throw new ArgumentException("Lower case letters, digits and hyphens only.", nameof(name));

    private static string FileOf(string folder, string checksum) =>
        SavedWorkspace.IsChecksum(checksum) ? $"{folder}/wallpaper-{checksum}.jpg" : throw new ArgumentException("Not a checksum.", nameof(checksum));

    private static byte[]? Decode(string text)
    {
        byte[] data = new byte[text.Length];
        return Convert.TryFromBase64String(text, data, out int length) ? data[..length] : null;
    }

    [LoggerMessage(LogLevel.Warning, "A saved workspace on the phone cannot be used. The one before is tried.")]
    private partial void LogDamaged();
}
