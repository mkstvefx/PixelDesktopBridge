using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Diagnostics;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Phone;

namespace PixelDesktopBridge.Presentation;

/// <summary>One line of the log as it is shown.</summary>
public sealed record LogLine(string Time, string Text, Tone Tone);

/// <summary>Everything that helps to find out why something does not work.</summary>
public sealed partial class DiagnosticsViewModel : ObservableObject, IDisposable
{
    private const int LinesShown = 300;

    private readonly AppViewModel _app;
    private readonly Engine _engine;
    private readonly IPlatform _platform;
    private readonly string _version;
    private readonly Lock _lock = new();
    private readonly List<LogEntry> _waiting = [];

    internal DiagnosticsViewModel(AppViewModel app, Engine engine, IPlatform platform, string version)
    {
        _app = app;
        _engine = engine;
        _platform = platform;
        _version = version;
        HardwareTest = new HardwareTestViewModel(app, engine, platform, version);
        Log = [.. engine.Log.Recent.TakeLast(LinesShown).Select(ToLine)];
        engine.Log.Added += OnLogged;
    }

    public HardwareTestViewModel HardwareTest { get; }

    /// <summary>Oldest first.</summary>
    public ObservableCollection<LogLine> Log { get; }

    [ObservableProperty]
    public partial IReadOnlyList<Fact> Checks { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Fact> Facts { get; private set; } = [];

    /// <summary>Android's own list of displays. Empty until <see cref="ReadDisplaysCommand"/> was used.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Fact> Displays { get; private set; } = [];

    /// <summary>Floating windows were switched on for this application, or by the person, and can be switched off again.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoPreparationCommand))]
    public partial bool CanUndoPreparation { get; private set; }

    /// <summary>A desktop is saved on the phone, and none is open.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ForgetDesktopCommand))]
    public partial bool HasSavedDesktop { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReadDisplaysCommand))]
    public partial bool HasPhone { get; private set; }

    public void Dispose() => _engine.Log.Added -= OnLogged;

    internal static LogLine ToLine(LogEntry entry) => new(
        entry.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
        entry.Message,
        entry.Level switch { >= LogLevel.Error => Tone.Problem, LogLevel.Warning => Tone.Attention, _ => Tone.Neutral });

    internal void Update(BridgeState state)
    {
        HasPhone = state.Phone is { IsConnected: true, Device.IsOnline: true };
        CanUndoPreparation = HasPhone && state.Phone!.Details is { FreeformSettingEnabled: true } or { DesktopOptionEnabled: true };
        HasSavedDesktop = HasPhone && state is { Stage: not BridgeStage.InSession, Phone.Workspace: not null };
        SetIfChanged(Checks, [.. (state.Phone?.Checks ?? []).Select(ToFact)], v => Checks = v);
        SetIfChanged(Facts, Describe(state), v => Facts = v);
        HardwareTest.Update(state);
        if (!HasPhone)
        {
            Displays = [];
        }
    }

    private static Fact ToFact(CompatibilityCheck check) => new(
        check.Title,
        check.Explanation,
        check.Outcome switch { CheckOutcome.Passed => Tone.Good, CheckOutcome.Warning => Tone.Attention, _ => Tone.Problem });

    private static void SetIfChanged(IReadOnlyList<Fact> before, List<Fact> now, Action<IReadOnlyList<Fact>> set)
    {
        if (!now.SequenceEqual(before))
        {
            set(now);
        }
    }

    private static Fact ToFact(PhoneDisplay display, PhoneStatus status)
    {
        DisplayWindows? windows = status.FindWindows(display.Id);
        string power = display.CommittedState != DisplayPower.Unknown ? display.CommittedState.ToString() : display.State.ToString();
        string kind = display.Id == PhoneDisplay.BuiltIn ? "Phone screen" : windows is { IsDesktop: true } ? "Desktop" : display.Type.ToLowerInvariant();
        return new(
            string.Create(CultureInfo.CurrentCulture, $"Display {display.Id}"),
            string.Create(CultureInfo.CurrentCulture, $"{kind}, {DashboardViewModel.DescribeSize(display)}, {power.ToLowerInvariant()}, windows: {windows?.Windows.Count ?? 0}"),
            windows is { IsDesktop: true } ? Tone.Good : Tone.Neutral);
    }

    private List<Fact> Describe(BridgeState state)
    {
        List<Fact> facts =
        [
            new("ADB server", state.AdbProblem ?? (state.Stage == BridgeStage.Starting
                ? "Starting"
                : string.Create(CultureInfo.CurrentCulture, $"Running, reachable from this computer only (127.0.0.1:{_engine.Adb.Port})")),
                state.AdbProblem is null ? Tone.Good : Tone.Problem),
            new("Phones", state.Phones.Count(p => p.IsConnected).ToString(CultureInfo.CurrentCulture)),
        ];
        if (_engine.Installation.FindMissingFiles() is { Count: > 0 } missing)
        {
            facts.Add(new("Missing files", string.Join(", ", missing.Select(Path.GetFileName)), Tone.Problem));
        }

        if (state.Phone?.Details is { } details)
        {
            facts.Add(new("Android build", details.BuildId));
        }

        return facts;
    }

    /// <summary>Entries come from any thread and often in bursts, so they are handed over in groups.</summary>
    private void OnLogged(LogEntry entry)
    {
        lock (_lock)
        {
            _waiting.Add(entry);
            if (_waiting.Count > 1)
            {
                return;
            }
        }

        _platform.Post(() =>
        {
            LogEntry[] entries;
            lock (_lock)
            {
                entries = [.. _waiting];
                _waiting.Clear();
            }

            foreach (LogEntry next in entries)
            {
                Log.Add(ToLine(next));
            }

            while (Log.Count > LinesShown)
            {
                Log.RemoveAt(0);
            }
        });
    }

    [RelayCommand(CanExecute = nameof(HasPhone))]
    private Task ReadDisplaysAsync() => _app.TryAsync(async () =>
    {
        if (_app.State.Phone is { } phone)
        {
            PhoneStatus status = await _engine.Shell.GetStatusAsync(phone.Device.Serial);
            Displays = [.. status.Displays.Select(d => ToFact(d, status))];
        }
    });

    [RelayCommand(CanExecute = nameof(CanUndoPreparation))]
    private Task UndoPreparationAsync() => _app.TryAsync(async () =>
    {
        var question = new Question(
            "Take the preparation of the phone back?",
            "The developer options that PixelDesktopBridge has switched on for floating windows and Desktop Mode are switched off again. The desktop may not open without them. The phone follows with its next restart.",
            "Switch off",
            "Cancel");
        if (await _platform.AskAsync(question))
        {
            await _engine.Bridge.UndoPreparationAsync();
        }
    });

    [RelayCommand(CanExecute = nameof(HasSavedDesktop))]
    private Task ForgetDesktopAsync() => _app.TryAsync(async () =>
    {
        var question = new Question(
            "Delete the saved desktop from the phone?",
            "The phone forgets which apps were on the desktop and where their windows were. The apps and what is in them stay as they are.",
            "Delete",
            "Cancel");
        if (await _platform.AskAsync(question))
        {
            await _engine.Bridge.ForgetWorkspaceAsync();
        }
    });

    [RelayCommand]
    private void OpenLogFolder()
    {
        Directory.CreateDirectory(_engine.LogFolder);
        _platform.Open(_engine.LogFolder);
    }

    [RelayCommand]
    private Task SaveReportAsync() => _app.TryAsync(async () =>
    {
        string name = string.Create(CultureInfo.InvariantCulture, $"PixelDesktopBridge-report-{DateTime.Now:yyyy-MM-dd-HHmm}.txt");
        if (await _platform.ChooseFileAsync(name) is { } path)
        {
            await File.WriteAllTextAsync(path, await CreateReportAsync());
        }
    });

    internal async Task<string> CreateReportAsync()
    {
        BridgeState state = _app.State;
        PhoneStatus? status = null;
        int? adbVersion = null;
        try
        {
            adbVersion = await _engine.Adb.GetServerVersionAsync();
            status = HasPhone ? await _engine.Shell.GetStatusAsync(state.Phone!.Device.Serial) : null;
        }
        catch (AdbException)
        {
            // The report says what is known without it.
        }

        return DiagnosticReport.Create(
            new ReportContent
            {
                Version = _version,
                Settings = _engine.Settings.Current,
                AdbVersion = adbVersion,
                AdbProblem = state.AdbProblem,
                Device = state.Phone?.Device,
                Details = state.Phone?.Details,
                Status = status,
                Session = state.Session,
                Screens = _engine.GetScreens(),
                Log = _engine.Log.Recent,
            },
            _engine.Redactor);
    }
}
