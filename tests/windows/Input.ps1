# Mouse and keyboard as Windows gets them from a trackpad and a keyboard, by way of SendInput. Dot-source this file.

Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
public static class Input32 {
    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int X, Y, Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct KeyInput { public ushort Key, Scan; public int Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] struct Either { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public int Type; public Either Data; }
    [StructLayout(LayoutKind.Sequential)] public struct Area { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Place { public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Area area);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Place place);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr w, string text);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
    delegate bool Visitor(IntPtr window, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor visitor, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Visitor visitor, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    static string ClassOf(IntPtr window) { var name = new StringBuilder(256); GetClassNameW(window, name, 256); return name.ToString(); }
    // The visible dialogs of all programs.
    public static IntPtr[] Dialogs() {
        var found = new List<IntPtr>();
        EnumWindows((w, l) => { if (IsWindowVisible(w) && ClassOf(w) == "#32770") found.Add(w); return true; }, IntPtr.Zero);
        return found.ToArray();
    }
    // The control of a dialog with this class and number, at any depth. Zero if there is none.
    public static IntPtr Control(IntPtr dialog, string type, int id) {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(dialog, (w, l) => { if (GetDlgCtrlID(w) != id || ClassOf(w) != type) return true; found = w; return false; }, IntPtr.Zero);
        return found;
    }
    public static string[] Controls(IntPtr dialog) {
        var all = new List<string>();
        EnumChildWindows(dialog, (w, l) => { all.Add(ClassOf(w) + " " + GetDlgCtrlID(w)); return true; }, IntPtr.Zero);
        return all.ToArray();
    }
    public static void Close(IntPtr window) { PostMessageW(window, 0x0010, IntPtr.Zero, IntPtr.Zero); }
    public static void SetText(IntPtr window, string text) { SendMessageW(window, 0x000C, IntPtr.Zero, text); }
    public static void ClickButton(IntPtr window) { PostMessageW(window, 0x00F5, IntPtr.Zero, IntPtr.Zero); }

    // Set 1 scan codes: the position of a key on the keyboard, whatever is printed on it.
    static readonly Dictionary<string, ushort> Keys = new Dictionary<string, ushort> {
        {"Ctrl", 0x1D}, {"Shift", 0x2A}, {"Alt", 0x38}, {"Enter", 0x1C}, {"Escape", 0x01}, {"Backspace", 0x0E}, {"Tab", 0x0F},
        {"F9", 0x43}, {"F10", 0x44}, {"F11", 0x57}, {"F12", 0x58}, {" ", 0x39}, {"-", 0x0C}, {".", 0x34}, {"/", 0x35}
    };
    static Input32() {
        string[] rows = { "1234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm" }; ushort[] first = { 0x02, 0x10, 0x1E, 0x2C };
        for (int r = 0; r < rows.Length; r++) for (int i = 0; i < rows[r].Length; i++) Keys[rows[r][i].ToString()] = (ushort)(first[r] + i);
    }

    static void Send(Input input) {
        if (SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Input))) != 1) throw new InvalidOperationException("SendInput: error " + Marshal.GetLastWin32Error());
    }
    static void Mouse(int flags, int x = 0, int y = 0, int data = 0) {
        var input = new Input(); input.Data.Mouse = new MouseInput { X = x, Y = y, Data = data, Flags = flags }; Send(input);
    }
    public static void Move(int x, int y) { Mouse(0x8001, (int)((x + 0.5) * 65536 / GetSystemMetrics(0)), (int)((y + 0.5) * 65536 / GetSystemMetrics(1))); }
    public static void Press(bool right = false) { Mouse(right ? 0x0008 : 0x0002); }
    public static void Release(bool right = false) { Mouse(right ? 0x0010 : 0x0004); }
    public static void Wheel(int notches) { Mouse(0x0800, 0, 0, notches * 120); }
    public static void Key(string name, bool down) {
        var input = new Input { Type = 1 }; input.Data.Key = new KeyInput { Scan = Keys[name], Flags = down ? 0x0008 : 0x000A }; Send(input);
    }
    public static int[] ClientArea(IntPtr window) {
        Area area; Place place = new Place(); GetClientRect(window, out area); ClientToScreen(window, ref place);
        return new[] { place.X, place.Y, area.Right, area.Bottom };
    }
}
'@

function Move-Pointer([int]$X, [int]$Y) { [Input32]::Move($X, $Y); Start-Sleep -Milliseconds 150 }

function Send-Click([int]$X, [int]$Y, [switch]$Right) {
    Move-Pointer $X $Y
    [Input32]::Press($Right); Start-Sleep -Milliseconds 80; [Input32]::Release($Right)
}

function Send-Drag([int]$X, [int]$Y, [int]$ToX, [int]$ToY, [int]$Steps = 20) {
    Move-Pointer $X $Y
    [Input32]::Press(); Start-Sleep -Milliseconds 200
    foreach ($i in 1..$Steps) { [Input32]::Move($X + ($ToX - $X) * $i / $Steps, $Y + ($ToY - $Y) * $i / $Steps); Start-Sleep -Milliseconds 40 }
    Start-Sleep -Milliseconds 200; [Input32]::Release()
}

# Send-Keys Ctrl+Shift+F9
function Send-Keys([string]$Combination) {
    $keys = $Combination.Split('+')
    foreach ($key in $keys) { [Input32]::Key($key, $true); Start-Sleep -Milliseconds 40 }
    [array]::Reverse($keys)
    foreach ($key in $keys) { [Input32]::Key($key, $false); Start-Sleep -Milliseconds 40 }
}

# Presses the keys that have these characters on an American keyboard.
function Send-Text([string]$Text) { foreach ($c in $Text.ToCharArray()) { Send-Keys "$c"; Start-Sleep -Milliseconds 60 } }
