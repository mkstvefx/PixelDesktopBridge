using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace PixelDesktopBridge.Core.Settings;

/// <summary>Keeps the settings in a readable file. A file that cannot be read never stops the application.</summary>
public sealed partial class SettingsStore
{
    private readonly string _path;
    private readonly ILogger<SettingsStore> _logger;
    private readonly Lock _lock = new();

    public SettingsStore(string path, ILogger<SettingsStore> logger)
    {
        _path = path;
        _logger = logger;
        Current = Load();
    }

    /// <summary>Raised after every change, on the thread that made it.</summary>
    public event EventHandler? Changed;

    public AppSettings Current { get; private set; }

    /// <summary>Changes the settings and saves them at once.</summary>
    public void Update(Func<AppSettings, AppSettings> change)
    {
        lock (_lock)
        {
            AppSettings next = change(Current);
            if (next == Current)
            {
                return;
            }

            if (next.Resolution != Current.Resolution || next.ScalePercent != Current.ScalePercent)
            {
                next = next with { DesktopSizeChosenAt = DateTimeOffset.Now };
            }

            Current = next;
            Save(next);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The settings as they stand in the file, for the diagnostic report.</summary>
    internal static string Format(AppSettings settings) => JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings);

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                return Parse(File.ReadAllText(_path));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            LogUnreadable(e.Message);
            KeepCopy();
        }

        return new AppSettings();
    }

    /// <summary>
    /// Lays the file over the defaults. Read on its own, a setting that a file from an earlier version does not have would become
    /// "off" or 0 instead of its default.
    /// </summary>
    private static AppSettings Parse(string text)
    {
        var skipComments = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        JsonObject all = JsonSerializer.SerializeToNode(new AppSettings(), SettingsJson.Default.AppSettings)!.AsObject();
        Lay(JsonNode.Parse(text, documentOptions: skipComments)?.AsObject() ?? [], all);
        return all.Deserialize(SettingsJson.Default.AppSettings)!.Normalize();

        static void Lay(JsonObject source, JsonObject target)
        {
            foreach ((string name, JsonNode? value) in source)
            {
                if (value is JsonObject inner && target[name] is JsonObject below)
                {
                    Lay(inner, below);
                }
                else
                {
                    target[name] = value?.DeepClone();
                }
            }
        }
    }

    /// <summary>The next change overwrites the file. Whoever edited it by hand should find the text again.</summary>
    private void KeepCopy()
    {
        try
        {
            File.Copy(_path, _path + ".unreadable", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogNotSaved(e.Message);
        }
    }

    private void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            // Written to the side first, so that a crash or a full disk leaves the old file intact.
            string temporary = _path + ".new";
            File.WriteAllText(temporary, Format(settings));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogNotSaved(e.Message);
        }
    }

    [LoggerMessage(LogLevel.Warning, "The settings could not be read, the defaults are used: {Reason}")]
    private partial void LogUnreadable(string reason);

    [LoggerMessage(LogLevel.Warning, "The settings could not be saved: {Reason}")]
    private partial void LogNotSaved(string reason);
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(
    WriteIndented = true,
    UseStringEnumConverter = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class SettingsJson : JsonSerializerContext;
