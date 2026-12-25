using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using PixelDesktopBridge.Core.Settings;

namespace PixelDesktopBridge.Presentation.Tests;

/// <summary>A thread that does one thing after another, like that of a user interface. "await" it to continue there.</summary>
internal sealed class UiThread : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<Action> _work = [];

    public UiThread() => new Thread(Run) { IsBackground = true, Name = "UI" }.Start();

    public override void Post(SendOrPostCallback d, object? state) => Post(() => d(state));

    public void Post(Action action)
    {
        try
        {
            _work.Add(action);
        }
        catch (InvalidOperationException)
        {
            // The window is closed already.
        }
    }

    public Awaiter GetAwaiter() => new(this);

    public void Dispose() => _work.CompleteAdding();

    private void Run()
    {
        SetSynchronizationContext(this);
        foreach (Action action in _work.GetConsumingEnumerable())
        {
            action();
        }
    }

    public readonly struct Awaiter(UiThread thread) : INotifyCompletion
    {
        public bool IsCompleted => Current == thread;

        public void OnCompleted(Action continuation) => thread.Post(continuation);

        public void GetResult()
        {
        }
    }
}

/// <summary>Windows, as far as the view models know it.</summary>
internal sealed class FakePlatform(UiThread thread) : IPlatform
{
    public event Action<HotkeyAction>? HotkeyPressed;

    public List<Question> Questions { get; } = [];

    /// <summary>What the person answers.</summary>
    public bool Agrees { get; set; } = true;

    /// <summary>The file the person chooses.</summary>
    public string? File { get; set; }

    public List<string> Opened { get; } = [];

    public int WindowShown { get; private set; }

    public bool HasUnknownPhone { get; set; }

    /// <summary>The shortcuts that are registered at the moment.</summary>
    public HotkeySettings? Hotkeys { get; private set; }

    public IReadOnlyList<HotkeyAction> Taken { get; set; } = [];

    public void Post(Action action) => thread.Post(action);

    public Task<bool> AskAsync(Question question)
    {
        Questions.Add(question);
        return Task.FromResult(Agrees);
    }

    public Task<string?> ChooseFileAsync(string suggestedName) => Task.FromResult(File);

    public void Open(string target) => Opened.Add(target);

    public bool CanInstallUpdates { get; set; } = true;

    /// <summary>The installer that was started.</summary>
    public string? Installer { get; private set; }

    public void InstallUpdate(string installer) => Installer = installer;

    public void ShowWindow() => WindowShown++;

    public bool SeesPhoneOnUsb() => HasUnknownPhone;

    public IReadOnlyList<HotkeyAction> UseHotkeys(HotkeySettings? hotkeys)
    {
        Hotkeys = hotkeys;
        return hotkeys is null ? [] : Taken;
    }

    public void Press(HotkeyAction action) => HotkeyPressed?.Invoke(action);
}
