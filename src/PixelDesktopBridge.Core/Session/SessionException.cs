namespace PixelDesktopBridge.Core.Session;

/// <summary>A session cannot go on, or cannot go on like this.</summary>
internal sealed class SessionException(SessionError error, Exception? innerException = null) : Exception(error.Message, innerException)
{
    public SessionException(SessionFailure kind, string message, IReadOnlyList<string>? details = null, Exception? innerException = null)
        : this(new SessionError(kind, message, details ?? []), innerException)
    {
    }

    public SessionError Error { get; } = error;
}
