using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Cue.App;

static class Layered
{
    public static readonly Color Accent = Color.FromRgb(220, 31, 58), OnAccent = Color.FromRgb(255, 243, 236);
    public static bool Moves => SystemParameters.ClientAreaAnimation;

    public static void Setup(Window w)
    {
        w.WindowStyle = WindowStyle.None; w.ResizeMode = ResizeMode.NoResize; w.AllowsTransparency = true; w.Background = Brushes.Transparent;
        w.ShowInTaskbar = false; w.ShowActivated = false; w.Topmost = true; w.Focusable = false; w.IsHitTestVisible = false; w.UseLayoutRounding = true;
        var h = new WindowInteropHelper(w).EnsureHandle();
        SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | 0x08000000 | 0x80 | 0x20 | 0x8);
    }

    public static double Scale(double x, double y) =>
        GetDpiForMonitor(MonitorFromPoint(new NativePoint { X = (int)x, Y = (int)y }, 2), 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;

    public static void Put(Window w, double x, double y, double width, double height)
    {
        var h = new WindowInteropHelper(w).Handle;
        for (int i = 0; i < 2; i++) SetWindowPos(h, -1, (int)Math.Round(x), (int)Math.Round(y), (int)Math.Ceiling(width), (int)Math.Ceiling(height), 0x0010);
    }

    [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll")] static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(NativePoint p, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
}
