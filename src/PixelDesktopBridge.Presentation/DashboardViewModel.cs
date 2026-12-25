using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PixelDesktopBridge.Core.Adb;
using PixelDesktopBridge.Core.Client;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Settings;

namespace PixelDesktopBridge.Presentation;

/// <summary>One line of facts.</summary>
public sealed record Fact(string Label, string Value, Tone Tone = Tone.Neutral);

/// <summary>Everything about the phone and the session at a glance.</summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    /// <summary>What to do on a phone that has never been used with a computer in this way.</summary>
    public IReadOnlyList<string> FirstSteps { get; } =
    [
        "On the phone, open Settings, About phone, and tap Build number seven times.",
        "Go back, open System, Developer options, and switch on USB debugging.",
        "Connect the phone and answer “Allow” when it asks about USB debugging.",
    ];

    [ObservableProperty]
    public partial bool ShowsFirstSteps { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<Fact> Facts { get; private set; } = [];

    internal static string DescribeSpeed(AdbDevice device) => device.NegotiatedSpeedMbps switch
    {
        null => "USB",
        >= 1000 and { } fast => string.Create(CultureInfo.CurrentCulture, $"USB, {fast / 1000.0:0.#} Gbit/s"),
        { } slow => string.Create(CultureInfo.CurrentCulture, $"USB, {slow} Mbit/s"),
    };

    internal static string DescribeSize(PhoneDisplay display) =>
        string.Create(CultureInfo.CurrentCulture, $"{display.Width} × {display.Height} at {display.Density * 100 / 160} %");

    internal void Update(BridgeState state, AppSettings settings)
    {
        ShowsFirstSteps = state.Stage is BridgeStage.NoPhone;
        List<Fact> facts =
        [
            new("Phone", state.Phone?.Name ?? "Not connected", state.Phone is null ? Tone.Neutral : Tone.Good),
            new("Android", DescribeAndroid(state.Phone?.Details)),
            DescribeConnection(state.Phone),
            DescribeDesktop(state),
            new("Phone screen", DescribePhoneScreen(state)),
            new("Resolution", state.Session?.Desktop is { } desktop ? DescribeSize(desktop) : DescribeNextSize(settings)),
            new("Input", DescribeInput(state, settings)),
        ];
        if (!facts.SequenceEqual(Facts))
        {
            Facts = facts;
        }
    }

    private static string DescribeAndroid(PhoneDetails? details)
    {
        if (details is null)
        {
            return "–";
        }

        string patch = DateOnly.TryParseExact(details.SecurityPatch, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            ? string.Create(CultureInfo.CurrentCulture, $", security update of {date:D}")
            : "";
        return $"Android {details.AndroidRelease} (API {details.FullApiLevel}){patch}";
    }

    private static Fact DescribeConnection(ConnectedPhone? phone)
    {
        const string Label = "Connection";
        return phone switch
        {
            null => new(Label, "–"),
            { IsConnected: false } => new(Label, "Interrupted", Tone.Attention),
            { Device.State: AdbDeviceState.Unauthorized or AdbDeviceState.NoPermission } => new(Label, "Waiting for permission", Tone.Attention),
            { Device.IsOnline: false } => new(Label, "Connecting"),
            { Device.Connection: AdbConnectionType.Network } => new(Label, "Network, not supported", Tone.Problem),
            { Device.Connection: AdbConnectionType.Emulator } => new(Label, "Emulator", Tone.Attention),
            { Details: { BatteryLevel: > 0 } details } => new(
                Label,
                string.Create(CultureInfo.CurrentCulture, $"{DescribeSpeed(phone.Device)}, {(details.IsUsbPowered ? "charging" : "not charging")}, battery at {details.BatteryLevel} %"),
                Tone.Good),
            _ => new(Label, DescribeSpeed(phone.Device), Tone.Good),
        };
    }

    private static Fact DescribeDesktop(BridgeState state)
    {
        const string Label = "Desktop";
        if (state is not { Stage: BridgeStage.InSession, Session: { } session })
        {
            return new(Label, "Closed");
        }

        return session.Phase switch
        {
            SessionPhase.Running => new(
                Label,
                string.Create(CultureInfo.CurrentCulture, $"Open since {session.RunningSince?.ToLocalTime():t}, {Count(session.Windows.Count)}"),
                Tone.Good),
            SessionPhase.WaitingForUnlock => new(Label, "Waiting for the phone to be unlocked", Tone.Attention),
            SessionPhase.Reconnecting => new(Label, "Interrupted", Tone.Attention),
            SessionPhase.Stopping or SessionPhase.Ended => new(Label, "Closing"),
            _ => new(Label, "Opening"),
        };

        static string Count(int windows) => windows switch { 0 => "no apps open", 1 => "one app open", _ => $"{windows} apps open" };
    }

    private static string DescribePhoneScreen(BridgeState state) => state switch
    {
        { Stage: BridgeStage.InSession, Session: { Phase: SessionPhase.Running } session } =>
            session.IsPhoneAsleep ? "Asleep"
            : (session.IsPanelOff ? "Off" : "On") + (session.IsPhoneLocked ? ", locked" : ""),
        _ => "Controlled by the phone",
    };

    private static string DescribeNextSize(AppSettings settings)
    {
        if (settings.Resolution == DesktopResolution.MatchWindow)
        {
            return "Follows the window";
        }

        (int width, int height) = DesktopGeometry.SizeOf(settings.Resolution);
        return string.Create(CultureInfo.CurrentCulture, $"{width} × {height}");
    }

    private static string DescribeInput(BridgeState state, AppSettings settings)
    {
        string how = (settings.KeyboardMode == KeyboardMode.Hardware ? "Keyboard as USB keyboard" : "Keyboard as text")
            + (settings.PointerMode == PointerMode.Seamless ? ", free pointer" : ", captured pointer");
        return state.Session is { Phase: SessionPhase.Running } ? $"{how}, connected" : how;
    }
}
