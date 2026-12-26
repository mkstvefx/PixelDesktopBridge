using System.Globalization;
using System.Security.Cryptography;
using System.Threading.Channels;
using PixelDesktopBridge.Core.Adb;

namespace PixelDesktopBridge.Core.Wallpapers;

/// <summary>
/// One of our own programs on the phone, see packaging/scrcpy/additions. It is copied there, deletes its file as soon as it runs,
/// answers one line after the other, and ends when this object is disposed or the computer goes away.
/// </summary>
internal sealed class PhoneHelper : IAsyncDisposable
{
    private const string Folder = "/data/local/tmp/";

    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan RemoveTimeout = TimeSpan.FromSeconds(3);

    private readonly AdbShellSession _shell;
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly Task _reader;

    private PhoneHelper(AdbShellSession shell)
    {
        _shell = shell;
        _reader = Task.Run(ReadAsync);
    }

    /// <summary>Completes when the program on the phone has ended or cannot be reached any more.</summary>
    public Task Ended => _reader;

    /// <param name="adb">Connection to the phone.</param>
    /// <param name="serial">Serial number of the phone.</param>
    /// <param name="program">The file that contains all our programs for the phone.</param>
    /// <param name="name">Which of them.</param>
    /// <param name="argument">A number for it.</param>
    /// <param name="cancellationToken">Gives up.</param>
    public static async Task<PhoneHelper> StartAsync(
        AdbClient adb, string serial, string program, string name, int? argument, CancellationToken cancellationToken)
    {
        // A name that no other app on the phone can foresee.
        string file = $"{Folder}pixeldesktopbridge-{RandomNumberGenerator.GetHexString(16, lowercase: true)}.jar";
        byte[] content = await File.ReadAllBytesAsync(program, cancellationToken).ConfigureAwait(false);
        string command = $"CLASSPATH={file} app_process / com.genymobile.scrcpy.{name}{argument?.ToString(" 0", CultureInfo.InvariantCulture)}; rm -f {file}";
        PhoneHelper? helper = null;
        try
        {
            await adb.SendFileAsync(serial, content, file, cancellationToken).ConfigureAwait(false);
            helper = new PhoneHelper(await adb.OpenShellAsync(serial, command, cancellationToken).ConfigureAwait(false));
            string answer = await helper.ReadAnswerAsync(StartTimeout, null, cancellationToken).ConfigureAwait(false);
            return answer == "ready" ? helper : throw new AdbException(AdbFailure.Rejected, Explain(answer));
        }
        catch
        {
            if (helper is not null)
            {
                await helper.DisposeAsync().ConfigureAwait(false);
            }

            await RemoveAsync(adb, serial, file).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Sends a command and waits for its "ok", which is returned. Everything before is handed on.</summary>
    public async Task<string> AskAsync(string command, TimeSpan timeout, Action<string>? onLine, CancellationToken cancellationToken)
    {
        await _shell.WriteLineAsync(command, cancellationToken).ConfigureAwait(false);
        string answer = await ReadAnswerAsync(timeout, onLine, cancellationToken).ConfigureAwait(false);
        if (!answer.StartsWith("ok ", StringComparison.Ordinal))
        {
            throw new AdbException(AdbFailure.Rejected, Explain(answer));
        }

        return answer;
    }

    public async ValueTask DisposeAsync()
    {
        await _shell.DisposeAsync().ConfigureAwait(false);
        await _reader.ConfigureAwait(false);
    }

    /// <summary>
    /// The program may not have come so far as to delete its file, for example because the desktop was closed at that moment. If the phone
    /// is gone as well, the guardian of the next session finds the file.
    /// </summary>
    private static async Task RemoveAsync(AdbClient adb, string serial, string file)
    {
        try
        {
            await adb.ShellAsync(serial, $"rm -f {file}", RemoveTimeout).ConfigureAwait(false);
        }
        catch (AdbException)
        {
            // See above.
        }
    }

    private static string Explain(string answer) => "The phone answered: " + (answer.StartsWith("error ", StringComparison.Ordinal) ? answer[6..] : answer);

    private async Task<string> ReadAnswerAsync(TimeSpan timeout, Action<string>? onLine, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            while (true)
            {
                string line = await _lines.Reader.ReadAsync(deadline.Token).ConfigureAwait(false);
                if (line == "ready" || line.StartsWith("ok ", StringComparison.Ordinal) || line.StartsWith("error ", StringComparison.Ordinal))
                {
                    return line;
                }

                // Android itself sometimes prints a warning in between.
                onLine?.Invoke(line);
            }
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AdbException(AdbFailure.Timeout, "The phone did not answer in time.", e);
        }
        catch (ChannelClosedException e)
        {
            throw new AdbException(AdbFailure.DeviceGone, "The connection to the phone is over.", e);
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            await foreach (string line in _shell.ReadLinesAsync().ConfigureAwait(false))
            {
                _lines.Writer.TryWrite(line);
            }
        }
        catch (Exception e) when (e is AdbException or ObjectDisposedException)
        {
            // Whoever waits for an answer is told.
        }
        finally
        {
            _lines.Writer.TryComplete();
        }
    }
}
