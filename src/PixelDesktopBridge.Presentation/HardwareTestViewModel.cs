using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelDesktopBridge.Core.Acceptance;
using PixelDesktopBridge.Core.Hosting;

namespace PixelDesktopBridge.Presentation;

/// <summary>One promise and whether it was kept.</summary>
public sealed record TestLine(string Id, string Title, string Outcome, Tone Tone)
{
    /// <summary>For programs that read the window.</summary>
    public string Name => "Result " + Id;
}

/// <summary>Leads through the hardware test: shows what to do, takes the answers and collects the results.</summary>
public sealed partial class HardwareTestViewModel : ObservableObject, IAcceptanceGuide
{
    private readonly AppViewModel _app;
    private readonly Engine _engine;
    private readonly IPlatform _platform;
    private readonly string _version;
    private AcceptanceTest? _test;
    private CancellationTokenSource? _cancellation;
    private TaskCompletionSource<bool>? _answer;
    private Task _run = Task.CompletedTask;

    internal HardwareTestViewModel(AppViewModel app, Engine engine, IPlatform platform, string version)
    {
        _app = app;
        _engine = engine;
        _platform = platform;
        _version = version;
    }

    /// <summary>What is going on or asked. Empty before the first test.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    /// <summary>The two answers.</summary>
    [ObservableProperty]
    public partial string Yes { get; private set; } = "";

    [ObservableProperty]
    public partial string No { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnswerYesCommand), nameof(AnswerNoCommand))]
    public partial bool IsAsking { get; private set; }

    /// <summary>The test runs and waits for the phone, not for the person.</summary>
    [ObservableProperty]
    public partial bool IsWorking { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(CancelCommand))]
    public partial bool IsRunning { get; private set; }

    /// <summary>There is a result, even if the test was cancelled.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsComplete { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool HasPhone { get; private set; }

    /// <summary>Empty before the first test.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<TestLine> Results { get; private set; } = [];

    internal AcceptanceTimings Timings { get; set; } = new();

    private bool CanStart => HasPhone && !IsRunning;

    /// <summary>Called on any thread.</summary>
    Task<bool> IAcceptanceGuide.AskAsync(AcceptanceQuestion question, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        cancellationToken.Register(() => answer.TrySetCanceled(cancellationToken));
        _platform.Post(() =>
        {
            _answer = answer;
            (Title, Text, Yes, No) = question;
            (IsWorking, IsAsking) = (false, true);
            _platform.ShowWindow();
        });
        return answer.Task;
    }

    /// <summary>Called on any thread.</summary>
    void IAcceptanceGuide.Tell(string title, string text) => _platform.Post(() =>
    {
        if (IsRunning)
        {
            (Title, Text) = (title, text);
            (IsAsking, IsWorking) = (false, true);
        }
    });

    internal void Update(BridgeState state) => HasPhone = state.Stage is BridgeStage.Ready or BridgeStage.InSession;

    /// <summary>Ends a test that runs, for example because the application is closed.</summary>
    internal async Task StopAsync()
    {
        Cancel();
        await _run;
    }

    [RelayCommand(CanExecute = nameof(CanStart), AllowConcurrentExecutions = false)]
    private Task StartAsync() => _run = RunAsync();

    [RelayCommand(CanExecute = nameof(IsAsking))]
    private void AnswerYes() => Answer(true);

    [RelayCommand(CanExecute = nameof(IsAsking))]
    private void AnswerNo() => Answer(false);

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel() => _cancellation?.Cancel();

    [RelayCommand(CanExecute = nameof(IsComplete))]
    private Task SaveAsync() => _app.TryAsync(async () =>
    {
        string name = string.Create(CultureInfo.InvariantCulture, $"PixelDesktopBridge-hardware-test-{DateTime.Now:yyyy-MM-dd-HHmm}.txt");
        if (await _platform.ChooseFileAsync(name) is { } path)
        {
            await File.WriteAllTextAsync(path, CreateReport());
        }
    });

    internal string CreateReport() => AcceptanceReport.Create(_test?.Results ?? [], _app.State.Phone?.Details, _version, _engine.Redactor);

    private void Answer(bool answer)
    {
        (IsAsking, IsWorking) = (false, true);
        _answer?.TrySetResult(answer);
    }

    private async Task RunAsync()
    {
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _test = new AcceptanceTest(_engine.Bridge, _engine.Shell, this) { Timings = Timings };
        _test.Changed += () => _platform.Post(ShowResults);
        (IsRunning, IsWorking, IsComplete) = (true, true, false);
        ShowResults();
        bool isCancelled = false;
        try
        {
            // Not on this thread: the test must go on while the window is busy.
            await Task.Run(() => _test.RunAsync(cancellation.Token), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // By the person. What was found out until then is still shown.
            isCancelled = true;
        }

        _cancellation = null;
        (IsRunning, IsWorking, IsAsking, IsComplete) = (false, false, false, true);
        ShowResults();
        int passed = _test.Results.Count(r => r.Outcome == AcceptanceOutcome.Passed);
        Title = isCancelled ? "The test was stopped" : "The test is complete";
        Text = string.Create(CultureInfo.CurrentCulture, $"{passed} of {_test.Results.Count} passed. The report contains every measurement and answer.");
    }

    private void ShowResults() => Results =
    [
        .. _test!.Results.Select(r => new TestLine(
            r.Id,
            r.Title,
            r.Outcome == AcceptanceOutcome.Open && IsRunning && r.Evidence.Count == 0 ? "" : AcceptanceReport.Name(r.Outcome),
            r.Outcome switch { AcceptanceOutcome.Passed => Tone.Good, AcceptanceOutcome.Failed => Tone.Problem, _ => Tone.Neutral })),
    ];
}
