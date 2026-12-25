using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace PixelDesktopBridge.Core.Updates;

/// <summary>A newer version, and what its installer has to look like.</summary>
public sealed record AppUpdate(Version Version, string FileName, string Sha256)
{
    /// <summary>What is new in it.</summary>
    public string Page => $"{UpdateSource.Releases}/tag/v{Version}";

    internal Uri Installer => new($"{UpdateSource.Releases}/download/v{Version}/{FileName}");
}

/// <summary>Why a newer version could not be found or downloaded, in words for people.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Looks for newer versions among the releases of this project on GitHub, and downloads their installer. What GitHub answers decides
/// nothing but the version and the checksum: the address is always one of this project, and a file that does not match its checksum
/// is not kept. Nothing about this computer or the phone is sent.
/// </summary>
public sealed partial class UpdateSource : IDisposable
{
    internal const string Releases = "https://github.com/mkstvefx/PixelDesktopBridge/releases";

    /// <summary>The checksums that are published with every release. "latest" passes over drafts and previews.</summary>
    internal static readonly Uri Checksums = new($"{Releases}/latest/download/SHA256SUMS.txt");

    private const int LargestList = 16 * 1024;
    private const long LargestInstaller = 512L * 1024 * 1024;

    private readonly HttpClient _web;
    private readonly string _folder;
    private readonly string _architecture;
    private readonly ILogger _logger;

    /// <param name="folder">For the installer. Belongs to this class, everything in it is removed.</param>
    internal UpdateSource(string folder, ILogger<UpdateSource> logger, HttpMessageHandler? web = null, Architecture? architecture = null)
    {
        _folder = folder;
        _logger = logger;
        _architecture = (architecture ?? RuntimeInformation.ProcessArchitecture) == Architecture.Arm64 ? "arm64" : "x64";

        // Never follows a redirection from https to http.
        _web = new HttpClient(web ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
        _web.DefaultRequestHeaders.UserAgent.ParseAdd("PixelDesktopBridge");
    }

    /// <summary>How long the server may be silent.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The newest version, or null if this one is.</summary>
    /// <exception cref="UpdateException">It could not be found out.</exception>
    public async Task<AppUpdate?> FindAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        string list = await TryAsync(
            async alive =>
            {
                using HttpResponseMessage answer = await GetAsync(Checksums, alive).ConfigureAwait(false);
                await using Stream content = await answer.Content.ReadAsStreamAsync(alive.Token).ConfigureAwait(false);
                byte[] buffer = new byte[LargestList];
                int length = await content.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, alive.Token).ConfigureAwait(false);
                return Encoding.ASCII.GetString(buffer, 0, length);
            },
            "GitHub could not be reached to look for a new version.",
            cancellationToken).ConfigureAwait(false);

        AppUpdate? newest = Parse(list, _architecture);
        if (newest is null)
        {
            throw new UpdateException("GitHub has no installer for this computer.");
        }

        bool isNewer = Version.TryParse(currentVersion.Split('-')[0], out Version? current) && newest.Version > current;
        LogFound(currentVersion, newest.Version, isNewer);
        return isNewer ? newest : null;
    }

    /// <summary>Downloads the installer and checks it. Returns its path.</summary>
    /// <param name="progress">Is told the share that has arrived, from 0 to 1.</param>
    /// <exception cref="UpdateException">It could not be downloaded, or is not the file that was published.</exception>
    public async Task<string> DownloadAsync(AppUpdate update, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Clean();
        string path = Path.Combine(_folder, update.FileName);
        try
        {
            string sum = await TryAsync(
                async alive =>
                {
                    Directory.CreateDirectory(_folder);
                    using HttpResponseMessage answer = await GetAsync(update.Installer, alive).ConfigureAwait(false);
                    await using Stream content = await answer.Content.ReadAsStreamAsync(alive.Token).ConfigureAwait(false);
                    await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                    return await CopyAsync(content, file, answer.Content.Headers.ContentLength, progress, alive).ConfigureAwait(false);
                },
                "The new version could not be downloaded.",
                cancellationToken).ConfigureAwait(false);
            if (sum != update.Sha256)
            {
                throw new UpdateException("The downloaded file is not the one that was published, so it was removed.");
            }

            LogDownloaded(update.Version);
            return path;
        }
        catch
        {
            Clean();
            throw;
        }
    }

    /// <summary>Removes the installer of an earlier update.</summary>
    public void Clean()
    {
        try
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogNotCleaned(e.Message);
        }
    }

    public void Dispose() => _web.Dispose();

    internal static AppUpdate? Parse(string checksums, string architecture)
    {
        foreach (string line in checksums.Split('\n'))
        {
            Match match = Line().Match(line.TrimEnd('\r'));
            if (match.Success && match.Groups["architecture"].Value == architecture)
            {
                return new AppUpdate(Version.Parse(match.Groups["version"].Value), match.Groups["file"].Value, match.Groups["sum"].Value);
            }
        }

        return null;
    }

    private async Task<HttpResponseMessage> GetAsync(Uri address, CancellationTokenSource alive)
    {
        HttpResponseMessage answer = await _web.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, alive.Token).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.OK)
        {
            return answer;
        }

        using (answer)
        {
            throw new HttpRequestException(string.Create(CultureInfo.InvariantCulture, $"The answer was {(int)answer.StatusCode}."));
        }
    }

    private async Task<string> CopyAsync(Stream from, FileStream to, long? length, IProgress<double>? progress, CancellationTokenSource alive)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024];
        long total = 0;
        long reported = -1;
        int count;
        while ((count = await from.ReadAsync(buffer, alive.Token).ConfigureAwait(false)) > 0)
        {
            alive.CancelAfter(Patience);
            total += count;
            if (total > LargestInstaller)
            {
                throw new IOException("The file is far too large.");
            }

            hash.AppendData(buffer, 0, count);
            await to.WriteAsync(buffer.AsMemory(0, count), alive.Token).ConfigureAwait(false);

            // Data arrives in thousands of small pieces. A window that draws every one of them does nothing else.
            if (length > 0 && Math.Min(100, 100 * total / length.Value) is long percent && percent != reported)
            {
                reported = percent;
                progress?.Report(percent / 100.0);
            }
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private async Task<T> TryAsync<T>(Func<CancellationTokenSource, Task<T>> action, string failure, CancellationToken cancellationToken)
    {
        using var alive = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        alive.CancelAfter(Patience);
        try
        {
            return await action(alive).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
            || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogFailed(failure, e.Message);
            throw new UpdateException(failure, e);
        }
    }

    // 5391303b…  PixelDesktopBridge-1.0.0-x64-setup.exe
    [GeneratedRegex(
        """^(?<sum>[0-9a-f]{64}) [ *](?<file>PixelDesktopBridge-(?<version>[0-9]{1,4}\.[0-9]{1,4}\.[0-9]{1,4})-(?<architecture>x64|arm64)-setup\.exe)$""",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    [LoggerMessage(LogLevel.Information, "This is version {Current}, the newest is {Newest}. Update offered: {IsNewer}.")]
    private partial void LogFound(string current, Version newest, bool isNewer);

    [LoggerMessage(LogLevel.Information, "The installer of version {Version} is downloaded and matches its checksum.")]
    private partial void LogDownloaded(Version version);

    [LoggerMessage(LogLevel.Warning, "{Failure} {Reason}")]
    private partial void LogFailed(string failure, string reason);

    [LoggerMessage(LogLevel.Information, "The installer of an earlier update could not be removed. {Reason}")]
    private partial void LogNotCleaned(string reason);
}
