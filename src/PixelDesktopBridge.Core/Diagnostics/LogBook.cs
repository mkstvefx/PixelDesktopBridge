using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace PixelDesktopBridge.Core.Diagnostics;

/// <summary>One entry. The text is already cleaned of private data.</summary>
public sealed record LogEntry(DateTimeOffset Time, LogLevel Level, string Source, string Message)
{
    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"{Time:yyyy-MM-dd HH:mm:ss.fff} {Mark} {Source}: {Message}");

    private string Mark => Level switch
    {
        LogLevel.Trace or LogLevel.Debug => "D",
        LogLevel.Information => "I",
        LogLevel.Warning => "W",
        _ => "E",
    };
}

/// <summary>
/// Writes the log to one file per day and keeps the last entries in memory for the diagnostics page. Everything passes the
/// <see cref="Redactor"/> first.
/// </summary>
public sealed class LogBook : ILoggerFactory
{
    private const int Remembered = 1000;
    private const int FilesKept = 10;
    private const long LargestFile = 5 * 1024 * 1024;
    private const string Prefix = "PixelDesktopBridge-";

    private readonly Redactor _redactor;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Queue<LogEntry> _recent = new();
    private StreamWriter? _writer;
    private bool _isClosed;
    private DateOnly _day;

    /// <param name="folder">Null keeps the log in memory only.</param>
    /// <param name="redactor">What must not appear in the log.</param>
    /// <param name="time">For tests.</param>
    public LogBook(string? folder, Redactor redactor, TimeProvider? time = null)
    {
        Folder = folder;
        _redactor = redactor;
        _time = time ?? TimeProvider.System;
        RemoveOldFiles();
    }

    /// <summary>Raised on the thread that logs, and never while an entry is being written.</summary>
    public event Action<LogEntry>? Added;

    public string? Folder { get; }

    /// <summary>The last entries, oldest first.</summary>
    public IReadOnlyList<LogEntry> Recent
    {
        get
        {
            lock (_lock)
            {
                return [.. _recent];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName[(categoryName.LastIndexOf('.') + 1)..]);

    /// <summary>Not supported: everything that is logged goes through the redactor and nowhere else.</summary>
    public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException("The log has one destination only.");

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
            _isClosed = true; // A late entry is kept in memory, but does not open the file again.
        }
    }

    private void Write(LogLevel level, string source, string message, Exception? exception)
    {
        string text = exception is null ? message : $"{message} {exception}";
        var entry = new LogEntry(_time.GetLocalNow(), level, source, _redactor.Clean(text));
        lock (_lock)
        {
            _recent.Enqueue(entry);
            if (_recent.Count > Remembered)
            {
                _recent.Dequeue();
            }

            WriteToFile(entry);
        }

        Added?.Invoke(entry);
    }

    private void WriteToFile(LogEntry entry)
    {
        if (Folder is null || _isClosed)
        {
            return;
        }

        try
        {
            var day = DateOnly.FromDateTime(entry.Time.DateTime);
            if (_writer is null || day != _day)
            {
                _writer?.Dispose();
                _writer = null;
                _day = day;
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, string.Create(CultureInfo.InvariantCulture, $"{Prefix}{day:yyyy-MM-dd}.log"));

                // Others may read it, and a second instance of the application may write to it.
                _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false))
                {
                    AutoFlush = true,
                };
            }

            if (_writer.BaseStream.Length < LargestFile)
            {
                _writer.WriteLine(entry.ToString());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A full disk must not stop the session. The entry is still in memory.
            _writer = null;
        }
    }

    private void RemoveOldFiles()
    {
        try
        {
            if (Directory.Exists(Folder))
            {
                foreach (string file in Directory.GetFiles(Folder, Prefix + "*.log").OrderDescending(StringComparer.Ordinal).Skip(FilesKept))
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Next time.
        }
    }

    private sealed class Logger(LogBook book, string source) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Debug and < LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                book.Write(logLevel, source, formatter(state, exception), exception);
            }
        }
    }
}
