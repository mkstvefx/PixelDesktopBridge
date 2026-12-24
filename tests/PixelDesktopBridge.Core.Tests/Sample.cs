namespace PixelDesktopBridge.Core.Tests;

/// <summary>Output recorded from real Android 17 systems, see .github/workflows/android17-validation.yml.</summary>
internal static class Sample
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name));
}
