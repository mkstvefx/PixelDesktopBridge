using System.Text.Json;
using System.Text.Json.Serialization;
using PixelDesktopBridge.Core.Phone;

namespace PixelDesktopBridge.Core.Workspaces;

public enum SavedWindowState
{
    /// <summary>A floating window.</summary>
    Normal,

    Minimized,

    /// <summary>Fills the desktop, with a title bar.</summary>
    Maximized,

    /// <summary>Fills the desktop without a title bar.</summary>
    Fullscreen,
}

/// <summary>One app of a saved desktop. Nothing of what the app shows or knows is in here.</summary>
/// <param name="Package">The app.</param>
/// <param name="Task">Android's number for the window. It survives a restart of the phone as long as the app is among the recent ones.</param>
/// <param name="State">How the window was shown.</param>
/// <param name="Left">Edges in pixels of the saved desktop. Android does not say which size a maximized window had before.</param>
/// <param name="Top">See <paramref name="Left"/>.</param>
/// <param name="Right">See <paramref name="Left"/>.</param>
/// <param name="Bottom">See <paramref name="Left"/>.</param>
public sealed record SavedWindow(string Package, int Task, SavedWindowState State, int Left, int Top, int Right, int Bottom)
{
    /// <summary>Whether it was the one that somebody worked in.</summary>
    public bool IsActive { get; init; }

    /// <summary>Could not be brought back the last time. Kept, so that it can be tried again.</summary>
    public bool IsWaiting { get; init; }
}

/// <summary>
/// A desktop as it was: which apps, where their windows were and in which order. Kept on the phone, see <see cref="WorkspaceStorage"/>.
/// </summary>
public sealed record SavedWorkspace
{
    /// <summary>Raised when an older application could misunderstand the file. Added entries alone are no reason.</summary>
    public const int CurrentVersion = 1;

    /// <summary>More windows than anybody has open, and few enough for one command.</summary>
    internal const int MostWindows = 60;

    private const int LargestEdge = 100_000;

    public int Version { get; init; } = CurrentVersion;

    public DateTimeOffset SavedAt { get; init; }

    /// <summary>How often the phone had been started. After another start its apps are no longer running.</summary>
    public int? BootCount { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public required int Density { get; init; }

    /// <summary>The checksum of the wallpaper that is stored next to this, or null for the one that comes with the application.</summary>
    public string? Wallpaper { get; init; }

    /// <summary>Name of the setting for the size of the desktop, and the scale in percent.</summary>
    public string? Resolution { get; init; }

    public int? ScalePercent { get; init; }

    /// <summary>Topmost first, which includes the minimized ones at the end.</summary>
    public IReadOnlyList<SavedWindow> Windows { get; init; } = [];

    /// <summary>Compares what matters to a person. The time alone is no reason to write to the phone.</summary>
    public bool IsSameAs(SavedWorkspace other) =>
        this with { SavedAt = default, Windows = [] } == other with { SavedAt = default, Windows = [] } && Windows.SequenceEqual(other.Windows);

    internal string ToJson() => JsonSerializer.Serialize(this, WorkspaceJson.Default.SavedWorkspace);

    /// <summary>
    /// Returns null for anything that is not a complete workspace of a version this application knows. Everything in it ends up in requests to Android,
    /// so nothing is taken over unchecked.
    /// </summary>
    internal static SavedWorkspace? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, WorkspaceJson.Default.SavedWorkspace) is
            {
                Version: CurrentVersion, Width: > 0 and < LargestEdge, Height: > 0 and < LargestEdge, Density: > 0 and < 10_000, Windows: not null,
            } saved && (saved.Wallpaper is null || IsChecksum(saved.Wallpaper)) && saved.Windows.Count <= MostWindows && saved.Windows.All(IsValid)
                ? saved
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static bool IsChecksum(string text) => text.Length == 64 && text.All(char.IsAsciiHexDigitLower);

    private static bool IsValid(SavedWindow? window) =>
        window is not null && IsPackage(window.Package) && window.Task >= 0 && Enum.IsDefined(window.State)
        && window.Right > window.Left && window.Bottom > window.Top
        && new[] { window.Left, window.Top, window.Right, window.Bottom }.All(e => e is > -LargestEdge and < LargestEdge);

    /// <summary>Android's own rule for names of packages.</summary>
    internal static bool IsPackage(string? name) =>
        name is { Length: > 0 and <= 255 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_') && name.Contains('.', StringComparison.Ordinal);

    /// <summary>What there is to save of a desktop.</summary>
    /// <param name="windows">As Android lists them.</param>
    /// <param name="desktop">The display they are on.</param>
    internal static SavedWorkspace Capture(DisplayWindows windows, PhoneDisplay desktop)
    {
        var saved = new List<SavedWindow>();
        foreach (AppWindow window in windows.Windows.OrderBy(w => w.IsMinimized))
        {
            SavedWindowState state = window switch
            {
                { IsMinimized: true } => SavedWindowState.Minimized,
                { IsFullscreen: true } => SavedWindowState.Fullscreen,
                _ when FillsDesktop(window, desktop) => SavedWindowState.Maximized,
                _ => SavedWindowState.Normal,
            };
            if (window.WindowingMode == "pinned" || !IsPackage(window.Package) || saved.Count == MostWindows)
            {
                continue; // The small picture of a video goes with the video.
            }

            var entry = new SavedWindow(window.Package, window.TaskId, state, window.Left, window.Top, window.Right, window.Bottom)
            {
                IsActive = saved.Count == 0 && state != SavedWindowState.Minimized,
            };
            saved.Add(entry);
        }

        return new SavedWorkspace { Width = desktop.Width, Height = desktop.Height, Density = desktop.Density, Windows = saved };
    }

    /// <summary>The same place on a desktop of another size or scale.</summary>
    internal SavedWindow Fit(SavedWindow window, PhoneDisplay desktop)
    {
        if (desktop.Width == Width && desktop.Height == Height && desktop.Density == Density)
        {
            return window;
        }

        if (window.State == SavedWindowState.Maximized)
        {
            // Android's bars are as high as the scale makes them, whatever the size of the desktop.
            double scale = (double)desktop.Density / Density;
            int upper = (int)Math.Round(window.Top * scale);
            int lower = desktop.Height - (int)Math.Round((Height - window.Bottom) * scale);
            return window with { Left = 0, Top = upper, Right = desktop.Width, Bottom = Math.Max(upper + 1, lower) };
        }

        double x = (double)desktop.Width / Width;
        double y = (double)desktop.Height / Height;
        int left = (int)Math.Round(window.Left * x);
        int top = (int)Math.Round(window.Top * y);
        return window with
        {
            Left = left,
            Top = top,
            Right = Math.Max(left + 1, (int)Math.Round(window.Right * x)),
            Bottom = Math.Max(top + 1, (int)Math.Round(window.Bottom * y)),
        };
    }

    /// <summary>Between the status bar and the taskbar, from edge to edge.</summary>
    private static bool FillsDesktop(AppWindow window, PhoneDisplay desktop) =>
        window.Left <= 0 && window.Right >= desktop.Width && window.Bottom - window.Top >= desktop.Height * 0.8;
}

[JsonSerializable(typeof(SavedWorkspace))]
[JsonSourceGenerationOptions(UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
internal sealed partial class WorkspaceJson : JsonSerializerContext;
