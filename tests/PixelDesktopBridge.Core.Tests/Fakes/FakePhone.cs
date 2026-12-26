using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Wallpapers;
using PixelDesktopBridge.Core.Workspaces;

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
    private int _lastTask = 1000;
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

    /// <summary>Android locks the phone again as soon as somebody has seen it unlocked, once.</summary>
    public bool LocksAgain { get; set; }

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

    /// <summary>What this application keeps on the phone, by folder and name.</summary>
    public Dictionary<string, byte[]> Files { get; } = [];

    /// <summary>How often a workspace was saved.</summary>
    public int Saves { get; private set; }

    /// <summary>Nothing more can be saved.</summary>
    public bool IsFull { get; set; }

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
            Recent.UnionWith(_windows.Select(w => w.TaskId));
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

    /// <summary>Windows that Android remembers although the app no longer runs.</summary>
    public HashSet<int> Recent { get; } = [];

    /// <summary>Apps that are not installed any more.</summary>
    public HashSet<string> MissingApps { get; } = [];

    /// <summary>Apps whose remembered window closes at once.</summary>
    public HashSet<string> Fleeting { get; } = [];

    /// <summary>Apps that never have a second window.</summary>
    public HashSet<string> SingleWindow { get; } = [];

    /// <summary>Runs when a desktop has been created, before anybody can see it.</summary>
    public Action? OnDesktop { get; set; }

    /// <summary>How often Android gives a window that comes back a place of its own, and then another one although it was told the right one.</summary>
    public int OwnPlaces { get; set; }

    /// <summary>Android carries out the first request to minimize a window only when the next but one has its place, and then it meets that one.</summary>
    public bool MinimizesLate { get; set; }

    /// <summary>What windows were told about their places after they had been opened.</summary>
    public ConcurrentQueue<string> Resized { get; } = [];

    /// <summary>Android does not let windows be moved from outside.</summary>
    public bool RefusesResize { get; set; }

    /// <summary>Apps that open a window only to replace it at once by another one, for which Android chooses the place.</summary>
    public HashSet<string> Replacing { get; } = [];

    /// <summary>Windows on the desktop that Android's window shell has never heard of. Nobody can see or minimize them.</summary>
    public HashSet<int> Unheard { get; } = [];

    /// <summary>Apps whose windows stay unknown to it even if they leave the desktop and come back.</summary>
    public HashSet<string> StaysUnheard { get; } = [];

    /// <summary>How often a window was to be opened although nobody had waited until Android was done with the one before.</summary>
    public int PlacedTooEarly { get; private set; }

    /// <summary>Our own program for workspaces does not work on this phone.</summary>
    public bool RefusesWorkspaces { get; set; }

    /// <summary>Android takes no notice of its shortcuts when they come from the computer.</summary>
    public bool IgnoresShortcuts { get; set; }

    /// <summary>Runs before an app gets its window back.</summary>
    public Func<string, Task>? OnPlace { get; set; }

    /// <summary>The requests to put an app into a window.</summary>
    public ConcurrentQueue<string> Placed { get; } = [];
    /// <summary>Our own programs that lie on the phone, with their size.</summary>
    public ConcurrentDictionary<string, long> HelperFiles { get; } = [];

    /// <summary>Runs when such a file has arrived.</summary>
    public Action? OnHelperFile { get; set; }

    /// <summary>Android ends all apps and forgets their windows.</summary>
    public void CloseAll()
    {
        lock (_lock)
        {
            _windows.Clear();
        }
    }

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

        OnDesktop?.Invoke();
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

        if (command.StartsWith($"umask 077; cat > {WorkspaceStorage.Root}/", StringComparison.Ordinal))
        {
            string file = command.Split(' ')[4][(WorkspaceStorage.Root.Length + 1)..];
            return new InteractiveShell { OnContent = data => { lock (_lock) { Files[file] = data; } }, OnFile = length => $"{length}\n" };
        }

        if (command.StartsWith("CLASSPATH=", StringComparison.Ordinal))
        {
            HelperFiles.TryRemove(command.Split(' ')[0]["CLASSPATH=".Length..], out _); // The program deletes its file as soon as it runs.
        }

        if (command.Contains("com.genymobile.scrcpy.Gallery;", StringComparison.Ordinal))
        {
            return new InteractiveShell { OnStart = send => send("ready\n"), OnLine = AnswerGalleryAsync };
        }

        if (command.Contains("com.genymobile.scrcpy.Workspace;", StringComparison.Ordinal))
        {
            return new InteractiveShell { OnStart = send => send(RefusesWorkspaces ? "error java.lang.NoSuchMethodException\n" : "ready\n"), OnLine = PlaceAsync };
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

    private async Task<int?> PlaceAsync(string line, Func<string, Task> send)
    {
        if (line == "settle")
        {
            _isSettled = true;
            Replace();
            await send("ok settled\n");
            return null;
        }

        if (line.StartsWith("close ", StringComparison.Ordinal))
        {
            lock (_lock)
            {
                int closed = int.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture);
                Recent.Remove(closed);
                _windows.RemoveAll(w => w.TaskId == closed);
            }

            await send("ok closed\n");
            return null;
        }

        if (line.StartsWith("resize ", StringComparison.Ordinal))
        {
            Resized.Enqueue(line);
            if (RefusesResize)
            {
                await send("error java.lang.SecurityException: not allowed\n");
                return null;
            }

            int[] place = [.. line.Split(' ').Skip(1).Select(w => int.Parse(w, CultureInfo.InvariantCulture))];
            lock (_lock)
            {
                int index = _windows.FindIndex(w => w.TaskId == place[0]);
                _windows[index] = _windows[index] with { Left = place[1], Top = place[2], Width = place[3] - place[1], Height = place[4] - place[2] };
                PutElsewhere();
            }

            await send("ok resized\n");
            return null;
        }

        PlacedTooEarly += _isSettled ? 0 : 1;
        _isSettled = false;
        string[] words = line.Split(' ');
        int[] numbers = [.. words.Skip(4).Select(w => int.Parse(w, CultureInfo.InvariantCulture))];
        int task = int.Parse(words[2], CultureInfo.InvariantCulture);
        string package = words[3];
        Placed.Enqueue(line);
        if (OnPlace is { } script)
        {
            await script(package);
        }

        string answer;
        lock (_lock)
        {
            if (MissingApps.Contains(package))
            {
                answer = $"error java.lang.IllegalStateException: not installed: {package}\n";
            }
            else
            {
                Window? known = _windows.FirstOrDefault(w => w.TaskId == task) ?? (Recent.Contains(task) ? new Window(task, package, 0) : null);
                bool isKept = known is not null;
                known ??= (SingleWindow.Contains(package) ? _windows.FirstOrDefault(w => w.Package == package) : null) ?? new Window(++_lastTask, package, 0);
                _windows.Remove(known);
                if (!isKept || !Fleeting.Contains(package))
                {
                    _windows.Insert(0, known with
                    {
                        Display = int.Parse(words[1], CultureInfo.InvariantCulture),
                        Left = numbers[1],
                        Top = numbers[2],
                        Width = numbers[3] - numbers[1],
                        Height = numbers[4] - numbers[2],
                        IsFullscreen = numbers[0] == 1,
                        IsLost = false,
                        IsMinimized = false,
                    });
                    if (words[1] == "0" && !StaysUnheard.Contains(package))
                    {
                        Unheard.Remove(known.TaskId);
                    }

                    PutElsewhere();
                    if (!isKept && Replacing.Contains(package))
                    {
                        _toReplace.Add(known.TaskId);
                    }

                    if (MinimizesLate && ++_placedSince == 2)
                    {
                        MinimizesLate = false;
                        _windows[0] = _windows[0] with { IsMinimized = true };
                    }
                }

                answer = $"name {Convert.ToBase64String(Encoding.UTF8.GetBytes("App " + package))}\nok {(isKept ? "kept" : "opened")}\n";
            }
        }

        await send(answer);
        return null;
    }

    private bool _isSettled;

    private readonly HashSet<int> _toReplace = [];

    private int _placedSince;

    private void Replace()
    {
        lock (_lock)
        {
            foreach (int place in _toReplace.Select(task => _windows.FindIndex(w => w.TaskId == task)).Where(place => place >= 0).ToArray())
            {
                _windows[place] = _windows[place] with { TaskId = ++_lastTask, Left = 231, Top = 84 };
            }

            _toReplace.Clear();
        }
    }

    private void PutElsewhere()
    {
        if (OwnPlaces > 0)
        {
            OwnPlaces--;
            _windows[0] = _windows[0] with { Left = 231, Top = 84 + OwnPlaces };
        }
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

        if (command == PhoneShell.DeskTasksCommand)
        {
            lock (_lock)
            {
                return new ShellReply(0, $"          Desk Roots:\n              children=[{string.Join(", ", _windows.Where(w => w.Display != 0 && !Unheard.Contains(w.TaskId)).Select(w => w.TaskId))}]\n                children=[]\n");
            }
        }

        if (command.Contains(WorkspaceStorage.Root, StringComparison.Ordinal))
        {
            return AnswerStorage(command);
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
        else if ((command.StartsWith("input keyboard -d ", StringComparison.Ordinal) && !IgnoresShortcuts) || command.StartsWith("input mouse -d ", StringComparison.Ordinal))
        {
            lock (_lock)
            {
                if (_windows.FindIndex(w => w.Display == _desktop && !w.IsMinimized) is >= 0 and int top && !Unheard.Contains(_windows[top].TaskId))
                {
                    _windows[top] = _windows[top] with { IsMinimized = true };
                }
            }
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
        else if (command.EndsWith(" android.intent.category.HOME", StringComparison.Ordinal))
        {
            // The home screen is not a window of the desktop.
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

    private ShellReply AnswerStorage(string command)
    {
        string folder = FolderCommand().Match(command).Groups["name"].Value;
        lock (_lock)
        {
            if (command.StartsWith("rm -rf ", StringComparison.Ordinal))
            {
                Files.Clear();
                return new ShellReply(0, "");
            }

            if (command.StartsWith("base64 -w 0 ", StringComparison.Ordinal))
            {
                string file = command.Split(' ')[3][(WorkspaceStorage.Root.Length + 1)..];
                return Files.TryGetValue(file, out byte[]? picture) ? new ShellReply(0, Convert.ToBase64String(picture)) : new ShellReply(1, "");
            }

            if (command.StartsWith("mv -f ", StringComparison.Ordinal))
            {
                string[] files = [.. command.Split(' ').Skip(2).Take(2).Select(f => f[(WorkspaceStorage.Root.Length + 1)..])];
                Files.Remove(files[0], out byte[]? picture);
                Files[files[1]] = picture!;
                return new ShellReply(0, "saved\n");
            }

            if (command.Contains("for f in wallpaper-*.jpg", StringComparison.Ordinal))
            {
                string wanted = command.Split("[ $f = ")[1].Split(' ')[0];
                string saved = string.Concat(Files.Where(f => f.Key.EndsWith(".json", StringComparison.Ordinal)).Select(f => Encoding.UTF8.GetString(f.Value)));
                foreach (string old in Files.Keys.Where(f => f.EndsWith(".jpg", StringComparison.Ordinal) && !f.EndsWith(wanted, StringComparison.Ordinal)
                    && !saved.Contains(f[^68..^4], StringComparison.Ordinal)).ToArray())
                {
                    Files.Remove(old);
                }

                return new ShellReply(0, Files.ContainsKey($"{folder}/{wanted}") ? "there\ndone\n" : "done\n");
            }

            if (command.StartsWith("for f in session previous;", StringComparison.Ordinal))
            {
                string Read(string file) => Files.TryGetValue($"{folder}/{file}.json", out byte[]? data) ? Convert.ToBase64String(data) : "-";
                return new ShellReply(0, $"{Read("session")}\n{Read("previous")}\n");
            }

            if (IsFull)
            {
                return new ShellReply(1, "sh: write error: No space left on device\n");
            }

            if (Files.Remove($"{folder}/session.json", out byte[]? last))
            {
                Files[$"{folder}/previous.json"] = last;
            }

            Files[$"{folder}/session.json"] = Convert.FromBase64String(SaveCommand().Match(command).Groups["data"].Value);
            Saves++;
            return new ShellReply(0, "saved\n");
        }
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
            if (LocksAgain && !IsLocked)
            {
                LocksAgain = false;
                IsLocked = true;
            }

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

                foreach (Window window in _windows.Where(w => w.Display == id && !w.IsMinimized).OrderBy(w => w.IsLost).Concat(_windows.Where(w => w.Display == id && w.IsMinimized)))
                {
                    string own = window.IsFullscreen ? "fullscreen" : mode;
                    if (window.IsMinimized)
                    {
                        text.Append(CultureInfo.InvariantCulture, $"   │     │  ├─ Task={DeskOf(id) + 1000}(MinimizedDesk_{DeskOf(id)}) type=undefined mode=FREEFORM override-mode=FREEFORM bounds=[0,0][1920,1080]\n");
                    }

                    text.Append(CultureInfo.InvariantCulture, $"   │     │  {(window.IsLost ? "" : "│  ")}├─ Task={window.TaskId} type=standard mode={own} override-mode=undefined bounds=[{window.Left},{window.Top}][{window.Left + window.Width},{window.Top + window.Height}]\n");
                    text.Append(CultureInfo.InvariantCulture, $$"""   │     │  │  │  └─ ActivityRecord{1 u0 {{window.Package}}/.Main t{{window.TaskId}}} type=standard{{"\n"}}""");
                }
            }
        }

        return text.ToString();
    }

    [GeneratedRegex("/pixeldesktopbridge/(?<name>[a-z0-9-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex FolderCommand();

    [GeneratedRegex(@"&& echo (?<data>[A-Za-z0-9+/=]+) \| base64 -d > new\.json", RegexOptions.CultureInvariant)]
    private static partial Regex SaveCommand();

    [GeneratedRegex(@"desktopmode moveTaskToDesk (?<task>\d+) (?<desk>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex MoveCommand();

    [GeneratedRegex(@"\[\^""\]\*(?<word>[^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex WordCommand();

    private sealed record Window(int TaskId, string Package, int Display, int Left = 10, int Top = 20, int Width = 800, int Height = 600, bool IsLost = false, bool IsFullscreen = false, bool IsMinimized = false);
}
