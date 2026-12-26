using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Wallpapers;

namespace PixelDesktopBridge.Core.Tests.Fakes;

/// <summary>
/// A phone with Android 17 as seen through ADB: it answers the commands of the engine, runs the guardian and lets a scrcpy create
/// a display. What it prints has the format that tests/PixelDesktopBridge.Core.Tests/Samples was recorded in.
/// </summary>
internal sealed partial class FakePhone
{
    public const string Serial = "3A111FDJH000AB";

    private readonly FakeAdbServer _server;
    private readonly Lock _lock = new();
    private readonly List<Window> _windows = [];
    private readonly List<Func<string, Task>> _guardians = [];
    private int _nextDisplay = 2;
    private int _nextTask = 900;
    private int? _desktop;
    private string _desktopSize = "";
    private int _density;

    /// <summary>Android ignores requests for another density.</summary>
    public bool InsistsOnDensity { get; set; }

    /// <summary>What the part of scrcpy on the phone does when the window gets another size.</summary>
    public void Resize(int width, int height, int density)
    {
        lock (_lock)
        {
            (_desktopSize, _density) = ($"{width}x{height}", density);
        }
    }

    public FakePhone(FakeAdbServer server)
    {
        _server = server;
        _server.OnShell = Answer;
        _server.OnInteractiveShell = (serial, command) => StartGuardian(serial, command) ?? StartHelper(command);
        _server.OnClient = RunClientAsync;
    }

    /// <summary>Everything that was done to the phone, in order.</summary>
    public ConcurrentQueue<string> Log { get; } = new();

    /// <summary>What the phone did last. It can notice a moment later that a client is gone, if that one did not end in an orderly way.</summary>
    public string LastWord => Log.Last(l => l != "client gone");

    /// <summary>Every scrcpy that was started, the last one last.</summary>
    public ConcurrentQueue<FakeClient> Clients { get; } = new();

    public bool IsLocked { get; set; }

    /// <summary>Whether the lock screen can only be opened by the person.</summary>
    public bool HasPin { get; set; }

    public bool IsAsleep { get; set; }

    public bool IsPanelOff { get; private set; }

    public bool RefusesPanelOff { get; set; }

    /// <summary>False makes Android treat a new display as an ordinary one.</summary>
    public bool MakesDesktops { get; set; } = true;

    /// <summary>How many of the next displays Android overlooks.</summary>
    public int OverlookedDisplays { get; set; }

    public int BootCount { get; set; } = 41;

    /// <summary>In seconds.</summary>
    public int Uptime { get; set; } = 86400;

    /// <summary>False while Android is still starting.</summary>
    public bool IsStarted { get; set; } = true;

    public int ApiLevel { get; set; } = 37;

    /// <summary>What the phone's Android says about Desktop Mode: true, false or nothing.</summary>
    public string DesktopMode { get; set; } = "true";

    public bool KnowsDesks { get; set; } = true;

    /// <summary>The developer option for the desktop. Android looks at it only while starting.</summary>
    public bool HasDesktopOption { get; set; }

    /// <summary>Whether floating windows are part of this phone's Android.</summary>
    public bool HasFreeformFeature { get; set; } = true;

    /// <summary>The developer option. Android looks at it only while starting.</summary>
    public bool HasFreeformSetting { get; set; }

    public bool DrawsTitleBars { get; set; } = true;

    /// <summary>False for the moment in which Android has started and the part that draws title bars has not.</summary>
    public bool HasWindowShell { get; set; } = true;

    public string DeviceCode { get; set; } = "komodo";

    /// <summary>Whether a session was interrupted together with its guardian, so that nothing on the phone was restored.</summary>
    public bool HasUnfinishedSession { get; set; }

    /// <summary>What a text field on the desktop shows.</summary>
    public string Typed { get; set; } = "";

    /// <summary>What a new scrcpy does instead of showing a desktop.</summary>
    public Func<FakeClient, Task>? ClientScript { get; set; }

    /// <summary>False for an Android that opens its desktop only on real monitors.</summary>
    public bool KnowsDesktopDisplays { get; set; } = true;

    /// <summary>False for a computer without a sound output, on which scrcpy ends unless it is told not to play sound.</summary>
    public bool ComputerPlaysSound { get; set; } = true;

    /// <summary>The volume of the sound that goes to the computer. Android has none until it is set or used.</summary>
    public int? ComputerVolume { get; set; }

    public bool RefusesVolume { get; set; }

    /// <summary>The desk is always this number above the display's.</summary>
    public static int DeskOf(int display) => display + 100;

    /// <param name="state">The state as ADB names it. Anything but DEVICE is a phone that does not answer.</param>
    /// <param name="others">More entries of the device list.</param>
    public Task PlugInAsync(string state = "DEVICE", string others = "") => _server.SetDevicesAsync(
        "device { serial: \"" + Serial + "\" state: " + state + (state == "DEVICE" ? " model: \"Pixel_9_Pro_XL\"" : "")
            + " connection_type: USB negotiated_speed: 10000 max_speed: 10000 }" + others,
        Serial + " device model:Pixel_9_Pro_XL\n" + others);

    /// <summary>What happens on the phone between a restart and the moment the cable makes contact again.</summary>
    public void Restart()
    {
        lock (_lock)
        {
            _windows.Clear();
        }

        BootCount++;
        Uptime = 40;
        DrawsTitleBars = HasFreeformFeature || HasFreeformSetting;
        IsStarted = false;
    }

    /// <summary>Pulls the cable: the phone vanishes, what ran over the connection ends, and Android takes its display back.</summary>
    public async Task UnplugAsync()
    {
        await _server.SetDevicesAsync("", "");
        _server.DropShells();
        foreach (FakeClient client in Clients)
        {
            await client.ExitAsync(2);
        }

        RemoveDesktop();
    }

    /// <summary>Opens an app, on the desktop if there is one.</summary>
    public void Open(int taskId, string package)
    {
        lock (_lock)
        {
            _windows.Insert(0, new Window(taskId, package, _desktop ?? 0));
        }
    }

    /// <summary>Android gives a new window its final place only after a moment.</summary>
    public bool ArrangesWindowsLate { get; set; }

    /// <summary>Opens an app that Android puts next to the desk, where nobody can see it.</summary>
    public void OpenBehind(int taskId, string package)
    {
        lock (_lock)
        {
            _windows.Insert(0, new Window(taskId, package, _desktop ?? 0, IsLost: true));
        }
    }

    /// <summary>Opens an app that fills the display, or lets one that is open fill it.</summary>
    public void OpenFullscreen(int taskId, string package)
    {
        lock (_lock)
        {
            _windows.RemoveAll(w => w.TaskId == taskId);
            _windows.Insert(0, new Window(taskId, package, _desktop ?? 0, IsLost: true, IsFullscreen: true));
        }
    }

    /// <summary>How many of the first desktops get no taskbar.</summary>
    public int DesktopsWithoutTaskbar { get; set; }

    /// <summary>Whether the launcher takes the taskbar away from the desktop that is open.</summary>
    public bool HidesTaskbar { get; set; }

    /// <summary>The launcher draws no taskbar until it is started again.</summary>
    public bool IsLauncherStuck { get; set; }

    /// <summary>How many of the next requests to move a window Android skips.</summary>
    public int SkippedMoves { get; set; }

    /// <summary>Our own programs that lie on the phone, with their size.</summary>
    public ConcurrentDictionary<string, long> HelperFiles { get; } = [];

    /// <summary>Runs when such a file has arrived.</summary>
    public Action? OnHelperFile { get; set; }

    /// <summary>Called between the moment that a status describes and its arrival at the computer.</summary>
    public Action? OnStatusTaken { get; set; }

    /// <summary>The same for the answer to what the phone is.</summary>
    public Action? OnDetailsTaken { get; set; }

    /// <summary>What happens when the person drags a window.</summary>
    public void Drag(string package, int x, int y)
    {
        lock (_lock)
        {
            int i = _windows.FindIndex(w => w.Package == package);
            _windows[i] = _windows[i] with { Left = _windows[i].Left + x, Top = _windows[i].Top + y };
        }
    }

    /// <summary>Apps on a display, topmost first.</summary>
    public IReadOnlyList<string> AppsOn(int display)
    {
        lock (_lock)
        {
            return [.. _windows.Where(w => w.Display == display && !w.IsLost).Select(w => w.Package)];
        }
    }

    /// <summary>What the guardian reports by itself, for example "event panel on".</summary>
    public async Task ReportAsync(string line)
    {
        Func<string, Task>[] guardians;
        lock (_lock)
        {
            guardians = [.. _guardians];
        }

        if (line == "event panel on")
        {
            IsPanelOff = false;
        }

        foreach (Func<string, Task> send in guardians)
        {
            await send(line + "\n");
        }
    }

    private async Task RunClientAsync(FakeClient client)
    {
        Clients.Enqueue(client);
        if (ClientScript is { } script)
        {
            await script(client);
            return;
        }

        if (client.IsForPhoneScreen)
        {
            Log.Enqueue("phone screen shown");
            await client.PrintAsync("INFO: Texture: 448x1000");
            await client.Gone;
            Log.Enqueue("phone screen closed");
            return;
        }

        int display;
        string size = client.Option("--new-display")!;
        lock (_lock)
        {
            display = _nextDisplay++;
            _desktop = display;
            _desktopSize = size.Split('/')[0];
            _density = int.Parse(size.Split('/')[1], CultureInfo.InvariantCulture);
        }

        Log.Enqueue($"display {display} {size}");
        if (!KnowsDesktopDisplays)
        {
            await client.PrintAsync("[server] WARN: This Android does not know virtual displays for its desktop");
        }

        await client.PrintAsync($"[server] INFO: New display: {size} (id={display})");
        await client.PrintAsync("INFO: Renderer: direct3d11");
        await client.PrintAsync("INFO: Interop: d3d11va");
        await client.PrintAsync("INFO: Video decoding: d3d11va");
        await client.PrintAsync("INFO: FPS counter started");
        await client.PrintAsync($"INFO: Texture (D3D11VA): {_desktopSize}");
        await client.PrintAsync("INFO: 60 fps");
        if (!ComputerPlaysSound && !client.Arguments.Contains("--no-audio"))
        {
            await client.PrintErrorAsync("ERROR: Could not open audio device: No default audio device available");
            await client.PrintErrorAsync("ERROR: Demuxer error");
            await client.ExitAsync(1);
        }

        await client.Gone;
        RemoveDesktop();
        Log.Enqueue("client gone");
        client.SetLogged();
    }

    private void RemoveDesktop()
    {
        lock (_lock)
        {
            for (int i = 0; i < _windows.Count; i++)
            {
                _windows[i] = _windows[i] with { Display = 0 };
            }

            _desktop = null;
        }
    }

    private InteractiveShell? StartGuardian(string serial, string command)
    {
        if (!command.Contains("PixelDesktopBridge guardian", StringComparison.Ordinal))
        {
            return null;
        }

        Func<string, Task>? output = null;
        void End(string how)
        {
            lock (_lock)
            {
                _guardians.Remove(output!);
            }

            IsPanelOff = false;
            Log.Enqueue("restored " + how);
        }

        return new InteractiveShell
        {
            OnStart = async send =>
            {
                output = send;
                lock (_lock)
                {
                    _guardians.Add(send);
                }

                Log.Enqueue("guardian started");
                if (HasUnfinishedSession)
                {
                    HasUnfinishedSession = IsPanelOff = false;
                    await send("recovered\n");
                }

                await send("ready\n");
            },
            OnClosed = () => End("by itself"),
            OnLine = async (line, send) =>
            {
                if (line == "end")
                {
                    // The news that a client has ended comes over another connection and can be a moment behind. One that has not ended at all
                    // is not waited for any longer than that.
                    await Task.WhenAny(Task.WhenAll(Clients.Where(c => !c.IsForPhoneScreen).Select(c => c.Logged)), Task.Delay(1000));
                }

                if (line != "ping")
                {
                    Log.Enqueue(line);
                }

                switch (line)
                {
                    case "ping":
                        await send("ok ping\n");
                        return null;
                    case "panel off" when RefusesPanelOff:
                        await send("error panel off\n");
                        return null;
                    case "panel off" or "panel on":
                        IsPanelOff = line == "panel off";
                        await send($"ok {line}\n");
                        return null;
                    case "end":
                        End("on request");
                        await send("restored\n");
                        return 0;
                    default:
                        await send(line.StartsWith("set ", StringComparison.Ordinal) ? $"ok set {line.Split(' ')[2]}\n" : $"ok {line}\n");
                        return null;
                }
            },
        };
    }

    /// <summary>The pictures in the gallery, newest first.</summary>
    public List<PhonePicture> Pictures { get; } = [];

    /// <summary>What a picture from the gallery looks like as a file.</summary>
    public static byte[] FileOf(long picture) => [0xFF, 0xD8, 0xFF, .. Enumerable.Range(0, 70000).Select(i => (byte)((i + picture) % 251)), 0xFF, 0xD9];

    /// <summary>The wallpaper that the person has given the phone. Nothing here changes it.</summary>
    public string Wallpaper { get; set; } = "the phone's own";

    /// <summary>What lies between the phone's wallpaper and the windows of the desktop, if anything.</summary>
    public byte[]? DesktopPicture { get; private set; }

    /// <summary>What Android says instead of showing a wallpaper of ours.</summary>
    public string? RefusesDesktopPicture { get; set; }

    /// <summary>One of our own programs, see packaging/scrcpy/additions.</summary>
    private InteractiveShell? StartHelper(string command)
    {
        if (command.StartsWith("umask 077; cat > /data/local/tmp/pixeldesktopbridge-", StringComparison.Ordinal))
        {
            string path = command.Split(' ')[4];
            return new InteractiveShell
            {
                OnFile = length =>
                {
                    HelperFiles[path] = length;
                    OnHelperFile?.Invoke();
                    return $"{length}\n";
                },
            };
        }

        if (command.StartsWith("CLASSPATH=", StringComparison.Ordinal))
        {
            HelperFiles.TryRemove(command.Split(' ')[0]["CLASSPATH=".Length..], out _); // The program deletes its file as soon as it runs.
        }

        if (command.Contains("com.genymobile.scrcpy.Gallery;", StringComparison.Ordinal))
        {
            return new InteractiveShell { OnStart = send => send("ready\n"), OnLine = AnswerGalleryAsync };
        }

        if (!command.Contains($"com.genymobile.scrcpy.DesktopWallpaper {_desktop};", StringComparison.Ordinal))
        {
            return null;
        }

        return new InteractiveShell
        {
            OnStart = send => send(RefusesDesktopPicture is { } reason ? $"error {reason}\n" : "ready\n"),
            OnClosed = () => DesktopPicture = null,
            OnLine = async (line, send) =>
            {
                DesktopPicture = Convert.FromBase64String(line["picture ".Length..]);
                await send("ok picture 1920x1080\n");
                return null;
            },
        };
    }

    private async Task<int?> AnswerGalleryAsync(string line, Func<string, Task> send)
    {
        string[] words = line.Split(' ');
        int number = int.Parse(words[1], CultureInfo.InvariantCulture);
        if (words[0] == "list")
        {
            foreach (PhonePicture picture in Pictures.Skip(number).Take(int.Parse(words[2], CultureInfo.InvariantCulture)))
            {
                await send($"picture {picture.Id} {picture.Width} {picture.Height} {Convert.ToBase64String(Encoding.UTF8.GetBytes(picture.Name))}\n");
            }
        }
        else if (Pictures.Any(p => p.Id == number))
        {
            foreach (byte[] part in FileOf(number).Chunk(30 * 1024))
            {
                await send($"part {Convert.ToBase64String(part)}\n");
            }
        }
        else
        {
            await send("error java.io.FileNotFoundException: No item\n");
            return null;
        }

        await send($"ok {words[0]}\n");
        return null;
    }

    private bool HasGuardian()
    {
        lock (_lock)
        {
            return _guardians.Count > 0;
        }
    }

    private ShellReply Answer(string serial, string command)
    {
        if (command == PhoneDetails.Command)
        {
            string details = $"""
                ro.product.manufacturer=Google
                ro.product.model=Pixel 9 Pro XL
                ro.product.device={DeviceCode}
                ro.build.version.release={(ApiLevel >= 37 ? 17 : ApiLevel - 20)}
                ro.build.version.sdk={ApiLevel}
                sys.boot_completed={(IsStarted ? 1 : 0)}
                desktop={DesktopMode}
                secondary=true
                option={(HasDesktopOption ? "1" : "null")}
                desks={(KnowsDesks ? 12 : 0)}
                panel=1
                keyboards=1
                freeform_feature={(HasFreeformFeature ? "true" : "false")}
                freeform_setting={(HasFreeformSetting ? "1" : "null")}
                {(HasWindowShell ? "window_shell=1" : "")}
                {(HasWindowShell && DrawsTitleBars ? "freeform_shell=1" : "")}
                boot_count={BootCount}
                uptime={Uptime}
                {(HasUnfinishedSession || HasGuardian() ? "unfinished=1" : "")}
                """;
            OnDetailsTaken?.Invoke();
            return new ShellReply(0, details);
        }

        if (command == PhoneStatus.Command)
        {
            string status = DescribeStatus();
            OnStatusTaken?.Invoke();
            return new ShellReply(0, status);
        }

        if (command == PhoneSecurity.Command)
        {
            return new ShellReply(0, "2000\ngreen\n1\n");
        }

        if (command.StartsWith("dumpsys audio", StringComparison.Ordinal))
        {
            string computer = ComputerVolume is { } volume ? $"8000 (remote_submix): {volume}, " : "";
            return new ShellReply(0, $"- STREAM_MUSIC:\n   Muted: false\n   Min: 0\n   Max: 25\n   streamVolume:5\n   Current: 2 (speaker): 5, {computer}40000000 (default): 5\n   Devices: speaker(2)\n");
        }

        Log.Enqueue(command);
        if (command.StartsWith("cmd audio set-device-volume 3 ", StringComparison.Ordinal))
        {
            if (RefusesVolume)
            {
                return new ShellReply(255, "Unknown command: set-device-volume\n");
            }

            ComputerVolume = int.Parse(command.Split(' ')[4], CultureInfo.InvariantCulture);
        }
        else if (command.EndsWith("enable_freeform_support 1", StringComparison.Ordinal) || command.EndsWith("delete global enable_freeform_support", StringComparison.Ordinal))
        {
            HasFreeformSetting = command.EndsWith('1');
        }
        else if (command.EndsWith("override_desktop_experience_features 1", StringComparison.Ordinal) || command.EndsWith("delete global override_desktop_experience_features", StringComparison.Ordinal))
        {
            HasDesktopOption = command.EndsWith('1');
        }
        else if (command == "am force-stop com.google.android.apps.nexuslauncher")
        {
            IsLauncherStuck = false;
        }
        else if (command == "input keyevent 224")
        {
            IsAsleep = false;
        }
        else if (command.StartsWith("rm -f /data/local/tmp/", StringComparison.Ordinal))
        {
            HelperFiles.TryRemove(command["rm -f ".Length..], out _);
        }
        else if (command.StartsWith("wm density ", StringComparison.Ordinal))
        {
            _density = InsistsOnDensity ? _density : int.Parse(command.Split(' ')[2], CultureInfo.InvariantCulture);
        }
        else if (command == "wm dismiss-keyguard")
        {
            IsLocked = IsLocked && HasPin;
        }
        else if (command.StartsWith("am start --display", StringComparison.Ordinal))
        {
            string app = command.EndsWith("/root/downloads", StringComparison.Ordinal) ? "com.google.android.documentsui" : "com.android.settings";
            Open(_nextTask++, app);
            if (ArrangesWindowsLate)
            {
                _ = Task.Delay(60).ContinueWith(_ => Drag(app, 30, 30), TaskScheduler.Default);
            }
        }
        else if (command.StartsWith("dumpsys window windows", StringComparison.Ordinal))
        {
            // The phone's own screen has one too.
            const string Entry = "  Window #{0} Window{{95369c{0} u0 {1}}}:\n    mDisplayId={2} rootTaskId=1 mSession=Session{{1}}\n";
            string windows = string.Format(CultureInfo.InvariantCulture, Entry, 1, "Taskbar", 0) + string.Format(CultureInfo.InvariantCulture, Entry, 2, "StatusBar", _desktop ?? 0);
            return new ShellReply(0, Clients.Count > DesktopsWithoutTaskbar && !HidesTaskbar && !IsLauncherStuck ? windows + string.Format(CultureInfo.InvariantCulture, Entry, 3, "Taskbar", _desktop ?? 0) : windows);
        }
        else if (command.StartsWith("uiautomator dump", StringComparison.Ordinal))
        {
            string word = WordCommand().Match(command).Groups["word"].Value;
            return new ShellReply(0, Typed.Contains(word, StringComparison.Ordinal) ? "1\n" : "0\n");
        }
        else if (MoveCommand().Match(command) is { Success: true } move)
        {
            int task = int.Parse(move.Groups["task"].Value, CultureInfo.InvariantCulture);
            lock (_lock)
            {
                if (SkippedMoves > 0)
                {
                    SkippedMoves--;
                    return new ShellReply(0, "");
                }

                Window window = _windows.First(w => w.TaskId == task);
                _windows.Remove(window);
                _windows.Insert(0, window with { Display = int.Parse(move.Groups["desk"].Value, CultureInfo.InvariantCulture) - 100, IsLost = false, IsFullscreen = false });
            }
        }

        return new ShellReply(0, "");
    }

    private string DescribeStatus()
    {
        var text = new StringBuilder("Displays:\n");
        lock (_lock)
        {
            string panel = IsPanelOff ? "OFF" : "ON";
            text.Append(CultureInfo.InvariantCulture, $$"""Display id 0: DisplayInfo{"Built-in Screen", displayId 0, displayGroupId 0, FLAG_SECURE, real 1344 x 2992, state ON, committedState {{panel}}, type INTERNAL, density 480 (480.0 x 480.0) dpi, canHostTasks true}{{"\n"}}""");
            if (_desktop is { } display)
            {
                string size = _desktopSize.Replace("x", " x ", StringComparison.Ordinal);
                text.Append(CultureInfo.InvariantCulture, $$"""Display id {{display}}: DisplayInfo{"PixelDesktopBridge", displayId {{display}}, displayGroupId 1, FLAG_ALLOWS_CONTENT_MODE_SWITCH, real {{size}}, state ON, committedState UNKNOWN, type VIRTUAL, density {{_density}} ({{_density}}.0 x {{_density}}.0) dpi, canHostTasks {{(MakesDesktops ? "true" : "false")}}}{{"\n"}}""");
            }

            text.Append(CultureInfo.InvariantCulture, $"#power\n  mWakefulness=Awake\n  powerGroupId: 0\n  current screen policy: {(IsAsleep ? 0 : 3)}\n");
            text.Append(CultureInfo.InvariantCulture, $"#keyguard\n    KeyguardServiceDelegate\n      showing={(IsLocked ? "true" : "false")}\n#windows\n");
            foreach (int id in _desktop is { } desktop ? new[] { desktop, 0 } : [0])
            {
                // Android creates no desktop while the phone is locked.
                bool isDesktop = id != 0 && MakesDesktops && !IsLocked && Clients.Count > OverlookedDisplays;
                string mode = isDesktop ? "FREEFORM" : "fullscreen";
                text.Append(CultureInfo.InvariantCulture, $"   ├─ Display {id} name=\"x\" type=undefined mode=fullscreen\n");
                text.Append(CultureInfo.InvariantCulture, $"   │     ├─ DefaultTaskDisplayArea type=undefined mode={mode} override-mode={mode}\n");
                if (isDesktop)
                {
                    text.Append(CultureInfo.InvariantCulture, $"   │     │  ├─ Task={DeskOf(id)}(Desk) type=standard mode=FREEFORM override-mode=FREEFORM bounds=[0,0][1920,1080]\n");
                }

                foreach (Window window in _windows.Where(w => w.Display == id).OrderBy(w => w.IsLost))
                {
                    string own = window.IsFullscreen ? "fullscreen" : mode;
                    text.Append(CultureInfo.InvariantCulture, $"   │     │  {(window.IsLost ? "" : "│  ")}├─ Task={window.TaskId} type=standard mode={own} override-mode=undefined bounds=[{window.Left},{window.Top}][{window.Left + 800},{window.Top + 600}]\n");
                    text.Append(CultureInfo.InvariantCulture, $$"""   │     │  │  │  └─ ActivityRecord{1 u0 {{window.Package}}/.Main t{{window.TaskId}}} type=standard{{"\n"}}""");
                }
            }
        }

        return text.ToString();
    }

    [GeneratedRegex(@"desktopmode moveTaskToDesk (?<task>\d+) (?<desk>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex MoveCommand();

    [GeneratedRegex(@"\[\^""\]\*(?<word>[^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex WordCommand();

    private sealed record Window(int TaskId, string Package, int Display, int Left = 10, int Top = 20, bool IsLost = false, bool IsFullscreen = false);
}
