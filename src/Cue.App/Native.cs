using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Cue.App;

static unsafe partial class Native
{
    public const nint OwnKeys = 0x7AB7AB;

    [StructLayout(LayoutKind.Sequential)] public struct KeyboardHook { public uint Vk, Scan, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public KeyInput Key; long pad; }
    [StructLayout(LayoutKind.Sequential)] struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    public delegate nint HookProc(int code, nint wParam, nint lParam);
    delegate bool EnumProc(nint hwnd, nint lParam);

    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, Input* inputs, int size);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint parent, EnumProc proc, nint lParam);
    [DllImport("user32.dll")] static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint w, nint l, uint flags, uint ms, out nint result);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);

    public static string Title(nint hwnd) { var b = new StringBuilder(512); GetWindowTextW(hwnd, b, 512); return b.ToString(); }

    public static string App(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; }
    }

    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(nint dc, int x, int y);
    public static System.Windows.Media.Color? Pixel(int x, int y)
    {
        var dc = GetDC(0); var c = GetPixel(dc, x, y); ReleaseDC(0, dc);
        return c == 0xFFFFFFFF ? null : System.Windows.Media.Color.FromRgb((byte)c, (byte)(c >> 8), (byte)(c >> 16));
    }

    static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    public static bool Modifiers() => Down(0x10) || Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C);
    public static TimeSpan Idle()
    {
        var i = new LastInput { Size = (uint)sizeof(LastInput) };
        return GetLastInputInfo(ref i) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.Time)) : TimeSpan.Zero;
    }

    public static void WakeAccessibility(nint top)
    {
        void Ask(nint h) { SendMessageTimeoutW(h, 0x003D, 0, 1, 2, 300, out _); SendMessageTimeoutW(h, 0x003D, 0, -4, 2, 300, out _); }
        Ask(top);
        EnumProc each = (h, _) => { Ask(h); return true; };
        EnumChildWindows(top, each, 0);
        GC.KeepAlive(each);
    }

    public static void Press(int vk, nint tag, bool down = true, bool up = true)
    {
        var list = new List<Input>();
        uint right = vk == 0xA3 ? 1u : 0;
        if (down) list.Add(Make((ushort)vk, 0, right, tag));
        if (up) list.Add(Make((ushort)vk, 0, 2 | right, tag));
        Send(list);
    }

    public static bool Type(string text, nint tag, Func<bool> stillThere)
    {
        if (text.Any(char.IsControl)) throw new ArgumentException("Text to type holds a control character.");
        if (!stillThere()) return false;
        Send([.. text.SelectMany(c => new[] { Make(0, c, 4, tag), Make(0, c, 6, tag) })]);
        return true;
    }
    static Input Make(ushort vk, ushort scan, uint flags, nint tag) => new() { Type = 1, Key = new() { Vk = vk, Scan = scan, Flags = flags, Extra = tag } };
    static void Send(List<Input> list)
    {
        fixed (Input* p = CollectionsMarshal.AsSpan(list)) SendInput((uint)list.Count, p, sizeof(Input));
    }
    public static int InputSize => sizeof(Input);
}
