namespace PixelDesktopBridge.Core.Acceptance;

public enum AcceptanceOutcome
{
    /// <summary>Not tested, or not completely. Says nothing about whether it works.</summary>
    Open,
    Passed,
    Failed,
}

/// <summary>What is known about one thing the project promises.</summary>
/// <param name="Id">The letter it has in docs/HARDWARE_TESTS.md.</param>
/// <param name="Title">The promise.</param>
/// <param name="Outcome">Whether it was kept.</param>
/// <param name="Evidence">Everything the outcome is based on: what was measured, and what the person has answered.</param>
public sealed record AcceptanceResult(string Id, string Title, AcceptanceOutcome Outcome, IReadOnlyList<string> Evidence);

/// <summary>Something only the person can see or do.</summary>
/// <param name="Title">What it is about.</param>
/// <param name="Text">What to do or to look at.</param>
/// <param name="Yes">The answer that counts as success.</param>
/// <param name="No">The other one.</param>
public sealed record AcceptanceQuestion(string Title, string Text, string Yes, string No);

/// <summary>Talks to the person who does the test.</summary>
public interface IAcceptanceGuide
{
    /// <summary>Waits for the answer. True is the first one.</summary>
    Task<bool> AskAsync(AcceptanceQuestion question, CancellationToken cancellationToken);

    /// <summary>Says what is going on while nothing is asked.</summary>
    void Tell(string title, string text);
}

/// <summary>How long the test waits for what.</summary>
public sealed record AcceptanceTimings
{
    /// <summary>For the desktop to open.</summary>
    public TimeSpan Start { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>For the phone to do what it was told.</summary>
    public TimeSpan Reaction { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>How long windows have to stay where they are before somebody is asked to move them.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>How long the phone's screen stays off.</summary>
    public TimeSpan Dark { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Between two looks at the phone during that time.</summary>
    public TimeSpan Sample { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>For the person to pull the cable or to plug it in.</summary>
    public TimeSpan Cable { get; init; } = TimeSpan.FromMinutes(3);
}
