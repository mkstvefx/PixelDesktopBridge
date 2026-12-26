using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Settings;

namespace PixelDesktopBridge.Presentation;

/// <summary>Everything that can be chosen. Every change is saved at once.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppViewModel _app;
    private readonly IPlatform _platform;

    internal SettingsViewModel(AppViewModel app, Engine engine, IPlatform platform, string version)
    {
        _app = app;
        _platform = platform;
        Version = version;
        SettingsStore store = engine.Settings;

        Resolution = new ChoiceSetting<DesktopResolution>(
            store,
            s => s.Resolution,
            (s, v) => s with { Resolution = v },
            [
                (DesktopResolution.MatchWindow, "Match the window (sharpest)"),
                (DesktopResolution.Hd720, "1280 × 720"),
                (DesktopResolution.FullHd1080, "1920 × 1080"),
                (DesktopResolution.QuadHd1440, "2560 × 1440"),
                (DesktopResolution.UltraHd2160, "3840 × 2160"),
            ])
        {
            Title = "Resolution",
            Explanation = "“Match the window” gives Android's desktop exactly the pixels of the window. A fixed size is scaled to fit and keeps its proportions.",
        };
        Scale = new ChoiceSetting<int>(
            store,
            s => s.ScalePercent,
            (s, v) => s with { ScalePercent = v },
            [(AppSettings.AutomaticScale, "Automatic"), .. AppSettings.Scales.Select(p => (p, $"{p} %"))])
        {
            Title = "Scale",
            Explanation = "How large text and buttons are on Android's desktop. Automatic makes them as large as in Windows.",
        };
        FrameRate = new ChoiceSetting<int>(
            store,
            s => s.FrameRate,
            (s, v) => s with { FrameRate = v },
            [(AppSettings.AutomaticFrameRate, "Automatic"), .. AppSettings.FrameRates.Select(f => (f, $"{f} per second"))])
        {
            Title = "Pictures per second",
            Explanation = "Automatic means 120 if your monitor shows more than 75, and 60 otherwise. More pictures move more smoothly, but make the phone warmer.",
        };
        Quality = new ChoiceSetting<VideoQuality>(
            store,
            s => s.Quality,
            (s, v) => s with { Quality = v },
            [(VideoQuality.Economical, "Economical"), (VideoQuality.Balanced, "Balanced"), (VideoQuality.Best, "Best")])
        {
            Title = "Video quality",
            Explanation = "Choose a lower quality if the picture stutters, or if the phone gets warm.",
        };
        Codec = new ChoiceSetting<VideoCodec>(
            store,
            s => s.Codec,
            (s, v) => s with { Codec = v },
            [(VideoCodec.H264, "H.264 (fastest)"), (VideoCodec.H265, "H.265 (sharper)"), (VideoCodec.Av1, "AV1")])
        {
            Title = "Video format",
            Explanation = "H.264 has the lowest delay and works on every computer.",
        };
        HardwareDecoding = new SwitchSetting(store, s => s.UseHardwareDecoding, (s, v) => s with { UseHardwareDecoding = v })
        {
            Title = "Decode video with the graphics card",
            Explanation = "Switch this off if the picture shows errors.",
        };

        Keyboard = new ChoiceSetting<KeyboardMode>(
            store,
            s => s.KeyboardMode,
            (s, v) => s with { KeyboardMode = v },
            [(KeyboardMode.Hardware, "USB keyboard"), (KeyboardMode.Text, "Text only")])
        {
            Title = "Keyboard",
            Explanation = "As a USB keyboard every key and shortcut works, and the phone applies its own layout. “Text only” uses the layout of this computer, but some characters and shortcuts are missing.",
        };
        ClientKey = new ChoiceSetting<ClientKey>(
            store,
            s => s.ClientKey,
            (s, v) => s with { ClientKey = v },
            [
                (Core.Client.ClientKey.RightCtrl, "Right Ctrl"),
                (Core.Client.ClientKey.RightAlt, "Right Alt"),
                (Core.Client.ClientKey.LeftAlt, "Left Alt"),
                (Core.Client.ClientKey.LeftWindows, "Left Windows key"),
                (Core.Client.ClientKey.RightWindows, "Right Windows key"),
            ])
        {
            Title = "Key for the desktop window",
            Explanation = "This key controls the window itself and never reaches the phone. Together with H it means “home”, with B “back”, with S “app overview”.",
        };
        OnScreenKeyboard = new SwitchSetting(store, s => s.ShowsOnScreenKeyboard, (s, v) => s with { ShowsOnScreenKeyboard = v })
        {
            Title = "Show Android's on-screen keyboard as well",
        };
        PointerMovement = new ChoiceSetting<PointerMode>(
            store,
            s => s.PointerMode,
            (s, v) => s with { PointerMode = v },
            [(PointerMode.Seamless, "Windows pointer"), (PointerMode.Captured, "The phone's own pointer")])
        {
            Title = "Trackpad and mouse",
            Explanation = "The Windows pointer moves in and out of the desktop freely. The phone's own pointer looks as it does on a Pixel, with arrows at the edges of windows, and stays in the desktop until you press the key for the desktop window.",
        };

        Clipboard = new SwitchSetting(store, s => s.SyncClipboard, (s, v) => s with { SyncClipboard = v })
        {
            Title = "Share the clipboard",
            Explanation = "Text that is copied on one side can be pasted on the other while a desktop is open. This includes passwords.",
        };
        Audio = new ChoiceSetting<AudioTarget>(
            store,
            s => s.Audio,
            (s, v) => s with { Audio = v },
            [(AudioTarget.Computer, "On this computer"), (AudioTarget.Both, "On both"), (AudioTarget.Phone, "On the phone")])
        {
            Title = "Play the phone's sound",
            Explanation = "With “On both”, apps that do not allow recording are heard on the phone only.",
        };

        SmartSound = new SwitchSetting(store, s => s.SmartSound, (s, v) => s with { SmartSound = v })
        {
            Title = "Smart sound",
            Explanation = "Headphones or a speaker connected to the phone come before this computer. During a call they play videos and music only if the call does not use them. Applies to “On this computer”.",
        };

        StartsAutomatically = new SwitchSetting(store, s => s.StartsAutomatically, (s, v) => s with { StartsAutomatically = v })
        {
            Title = "Open the desktop when the phone is connected",
            Explanation = "PixelDesktopBridge has to be running.",
        };
        StartsWithPanelOff = new SwitchSetting(store, s => s.StartsWithPanelOff, (s, v) => s with { StartsWithPanelOff = v })
        {
            Title = "Turn the phone screen off at the start",
        };
        StartsFullscreen = new SwitchSetting(store, s => s.StartsFullscreen, (s, v) => s with { StartsFullscreen = v })
        {
            Title = "Start in fullscreen",
        };
        MaximizesToFullscreen = new SwitchSetting(store, s => s.MaximizesToFullscreen, (s, v) => s with { MaximizesToFullscreen = v })
        {
            Title = "Maximizing fills the whole screen",
            Explanation = "Covers the taskbar of Windows as well. F11 brings the window back.",
        };
        PowerButtonKeepsDesktop = new SwitchSetting(store, s => s.PowerButtonKeepsDesktop, (s, v) => s with { PowerButtonKeepsDesktop = v })
        {
            Title = "The phone's power button turns only its screen off",
            Explanation = "The desktop and its taskbar stay while the phone's screen is dark. The button then does not lock the phone until the desktop is closed.",
        };
        LocksPhoneAtEnd = new SwitchSetting(store, s => s.LocksPhoneAtEnd, (s, v) => s with { LocksPhoneAtEnd = v })
        {
            Title = "Lock the phone when the desktop is closed",
            Explanation = "Also when the cable is pulled.",
        };

        Hotkeys =
        [
            new HotkeySetting(store, HotkeyAction.TogglePhoneScreen) { Title = "Phone screen off or on" },
            new HotkeySetting(store, HotkeyAction.ShowApplication) { Title = "Show PixelDesktopBridge" },
            new HotkeySetting(store, HotkeyAction.ToggleFullscreen) { Title = "Fullscreen" },
            new HotkeySetting(store, HotkeyAction.StopDesktop) { Title = "Stop desktop" },
        ];
        _all = [Resolution, Scale, FrameRate, Quality, Codec, Keyboard, ClientKey, PointerMovement, Audio];
        _switches = [HardwareDecoding, OnScreenKeyboard, Clipboard, SmartSound, StartsAutomatically, StartsWithPanelOff, StartsFullscreen, MaximizesToFullscreen, PowerButtonKeepsDesktop, LocksPhoneAtEnd];
    }

    private readonly IReadOnlyList<ChoiceSetting> _all;
    private readonly IReadOnlyList<SwitchSetting> _switches;

    public ChoiceSetting Resolution { get; }

    public ChoiceSetting Scale { get; }

    public ChoiceSetting FrameRate { get; }

    public ChoiceSetting Quality { get; }

    public ChoiceSetting Codec { get; }

    public SwitchSetting HardwareDecoding { get; }

    public ChoiceSetting Keyboard { get; }

    public ChoiceSetting ClientKey { get; }

    public SwitchSetting OnScreenKeyboard { get; }

    public ChoiceSetting PointerMovement { get; }

    public SwitchSetting Clipboard { get; }

    public ChoiceSetting Audio { get; }

    public SwitchSetting SmartSound { get; }

    public SwitchSetting StartsAutomatically { get; }

    public SwitchSetting StartsWithPanelOff { get; }

    public SwitchSetting StartsFullscreen { get; }

    public SwitchSetting MaximizesToFullscreen { get; }

    public SwitchSetting PowerButtonKeepsDesktop { get; }

    public SwitchSetting LocksPhoneAtEnd { get; }

    /// <summary>Work everywhere in Windows while a desktop is open.</summary>
    public IReadOnlyList<HotkeySetting> Hotkeys { get; }

    public string Version { get; }

    /// <summary>Changing the phone's keyboard layout takes an open desktop, because Android shows its settings there.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowKeyboardSettingsCommand))]
    public partial bool HasDesktop { get; private set; }

    internal void Update(BridgeState state)
    {
        HasDesktop = state is { Stage: BridgeStage.InSession, Session.Phase: Core.Session.SessionPhase.Running };
        foreach (ChoiceSetting choice in _all)
        {
            choice.Update();
        }

        foreach (SwitchSetting setting in _switches)
        {
            setting.Update();
        }
    }

    internal void ShowTakenHotkeys(IReadOnlyList<HotkeyAction> taken)
    {
        foreach (HotkeySetting hotkey in Hotkeys)
        {
            hotkey.Update(taken.Contains(hotkey.Action));
        }
    }

    /// <summary>Android's page for the layout of the keyboard, on the desktop.</summary>
    [RelayCommand(CanExecute = nameof(HasDesktop))]
    private Task ShowKeyboardSettingsAsync() => _app.TryAsync(async () =>
    {
        if (_app.Session is { } session)
        {
            await session.ShowKeyboardSettingsAsync();
            session.ActivateWindow();
        }
    });

    /// <summary>Opens a folder that belongs to the application.</summary>
    [RelayCommand]
    private void Open(string folder) => _platform.Open(folder);
}
