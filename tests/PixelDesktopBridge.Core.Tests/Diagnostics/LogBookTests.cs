using Microsoft.Extensions.Logging;
using PixelDesktopBridge.Core.Diagnostics;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Diagnostics;

public sealed class LogBookTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"pdb-{Guid.NewGuid():N}");
    private readonly Redactor _redactor = new();
    private readonly Clock _clock = new() { Now = new DateTimeOffset(2026, 12, 24, 23, 59, 0, TimeSpan.Zero) };

    [Fact]
    public void Entries_go_to_the_file_and_to_memory()
    {
        using var book = new LogBook(_folder, _redactor, _clock);
        LogEntry? announced = null;
        book.Added += e => announced = e;

        Write(book, LogLevel.Warning, "The cable is loose.");

        string expected = "2026-12-24 23:59:00.000 W Session: The cable is loose.";
        Assert.Equal(expected, Assert.Single(book.Recent).ToString());
        Assert.Equal(expected, announced!.ToString());
        Assert.Equal([expected], ReadLines("PixelDesktopBridge-2026-12-24.log"));
    }

    [Fact]
    public void An_entry_after_the_end_does_not_open_the_file_again()
    {
        var book = new LogBook(_folder, _redactor, _clock);
        Write(book, LogLevel.Information, "last");
        book.Dispose();
        Directory.Delete(_folder, recursive: true);

        Write(book, LogLevel.Information, "too late");

        Assert.Equal(2, book.Recent.Count);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void New_day_gets_a_new_file()
    {
        using var book = new LogBook(_folder, _redactor, _clock);
        Write(book, LogLevel.Information, "before");
        _clock.Now = _clock.Now.AddMinutes(2);
        Write(book, LogLevel.Information, "after");

        Assert.EndsWith("before", Assert.Single(ReadLines("PixelDesktopBridge-2026-12-24.log")), StringComparison.Ordinal);
        Assert.EndsWith("after", Assert.Single(ReadLines("PixelDesktopBridge-2026-12-25.log")), StringComparison.Ordinal);
    }

    [Fact]
    public void Serial_numbers_and_user_names_never_reach_the_log()
    {
        _redactor.Hide("4A111FDAS000Z1", "<phone>");
        _redactor.Hide(@"C:\Users\someone", "%USERPROFILE%");
        _redactor.Hide("", "<nothing>");
        using var book = new LogBook(_folder, _redactor, _clock);

        Write(book, LogLevel.Error, @"4A111FDAS000Z1 offline, see c:\users\SOMEONE\AppData", new InvalidOperationException("device '4a111fdas000z1' not found"));

        string line = string.Join('\n', ReadLines("PixelDesktopBridge-2026-12-24.log"));
        Assert.DoesNotContain("4A111FDAS000Z1", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("someone", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"<phone> offline, see %USERPROFILE%\AppData", line, StringComparison.Ordinal);
        Assert.Contains("device '<phone>' not found", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_newest_files_are_kept_and_no_others_are_touched()
    {
        Directory.CreateDirectory(_folder);
        for (int day = 1; day <= 14; day++)
        {
            File.WriteAllText(Path.Combine(_folder, $"PixelDesktopBridge-2026-11-{day:00}.log"), "old");
        }

        File.WriteAllText(Path.Combine(_folder, "mine.log"), "mine");

        new LogBook(_folder, _redactor, _clock).Dispose();

        string[] left = [.. Directory.GetFiles(_folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];
        Assert.Equal(["PixelDesktopBridge-2026-11-05.log", "PixelDesktopBridge-2026-11-06.log"], left[..2]);
        Assert.Equal(11, left.Length);
        Assert.Contains("mine.log", left);
    }

    [Fact]
    public void Memory_is_limited()
    {
        using var book = new LogBook(null, _redactor, _clock);
        for (int i = 0; i < 1200; i++)
        {
            Write(book, LogLevel.Information, $"entry {i}");
        }

        Assert.Equal(1000, book.Recent.Count);
        Assert.EndsWith("entry 1199", book.Recent[^1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Folder_that_cannot_be_used_does_not_stop_anything()
    {
        File.WriteAllText(_folder, "a file where the folder should be");
        using var book = new LogBook(_folder, _redactor, _clock);

        Write(book, LogLevel.Information, "still here");

        Assert.Single(book.Recent);
        File.Delete(_folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static void Write(LogBook book, LogLevel level, string message, Exception? exception = null) =>
        book.CreateLogger("PixelDesktopBridge.Core.Session").Log(level, default, message, exception, static (m, _) => m);

    private string[] ReadLines(string name)
    {
        using var reader = new StreamReader(new FileStream(Path.Combine(_folder, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
