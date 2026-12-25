using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace PixelDesktopBridge.Core.Tests.Fakes;

/// <summary>GitHub, as far as updates are concerned. There is no internet until a release is published.</summary>
internal sealed class FakeWeb : HttpMessageHandler
{
    private readonly Dictionary<string, byte[]> _files = [];

    public List<string> Requests { get; } = [];

    /// <summary>Set to let a download wait.</summary>
    public Task Gate { get; set; } = Task.CompletedTask;

    public static byte[] Installer { get; } = RandomNumberGenerator.GetBytes(300_000);

    public void Publish(string version, byte[]? promised = null)
    {
        string name = $"PixelDesktopBridge-{version}-x64-setup.exe";
        string sum = Convert.ToHexStringLower(SHA256.HashData(promised ?? Installer));
        _files["https://github.com/mkstvefx/PixelDesktopBridge/releases/latest/download/SHA256SUMS.txt"] = Encoding.ASCII.GetBytes($"{sum}  {name}\r\n");
        _files[$"https://github.com/mkstvefx/PixelDesktopBridge/releases/download/v{version}/{name}"] = Installer;
    }

    public void Serve(string checksums) =>
        _files["https://github.com/mkstvefx/PixelDesktopBridge/releases/latest/download/SHA256SUMS.txt"] = Encoding.ASCII.GetBytes(checksums);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string address = request.RequestUri!.AbsoluteUri;
        lock (Requests)
        {
            Requests.Add($"{request.Method} {address} {request.Headers.UserAgent}");
        }

        if (address.EndsWith(".exe", StringComparison.Ordinal))
        {
            await Gate.WaitAsync(cancellationToken);
        }

        return _files.Count == 0 ? throw new HttpRequestException("No such host is known.")
            : _files.TryGetValue(address, out byte[]? file) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = InPieces(file) }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    /// <summary>A real connection delivers at most 16 KB at a time. This one is slower.</summary>
    private static StreamContent InPieces(byte[] file)
    {
        var content = new StreamContent(new PieceStream(file));
        content.Headers.ContentLength = file.Length;
        return content;
    }

    private sealed class PieceStream(byte[] file) : MemoryStream(file)
    {
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, 500)]);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 500)], cancellationToken);
    }
}
