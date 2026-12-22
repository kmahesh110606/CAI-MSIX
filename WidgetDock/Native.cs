using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Graphics;

namespace Cai.WidgetDock;

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; public int Width => Right-Left; public int Height => Bottom-Top; }
    [StructLayout(LayoutKind.Sequential)]
    struct Monitor { public int Size; public Rect Bounds, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)]
    struct AppBar { public uint Size; public IntPtr Window; public uint Callback, Edge; public Rect Bounds; public IntPtr Param; }
    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X, Y; }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint mode);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref Monitor info);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message, ref AppBar data);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int key, ref int value, int size);
    delegate IntPtr MouseHook(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int kind, MouseHook callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? module);

    internal static IDisposable? WatchOutsideClick(IntPtr window, Func<int, int, bool> ignore, Action dismiss)
    {
        var watch = new OutsideClick(window, ignore, dismiss);
        return watch.IsInstalled ? watch : null;
    }

    sealed class OutsideClick : IDisposable
    {
        readonly MouseHook callback;
        IntPtr hook;

        internal bool IsInstalled => hook != IntPtr.Zero;

        internal OutsideClick(IntPtr window, Func<int, int, bool> ignore, Action dismiss)
        {
            callback = (code, message, data) =>
            {
                if (code >= 0 && message.ToInt32() is 0x0201 or 0x0204 or 0x0207 or 0x020B &&
                    GetWindowRect(window, out var bounds))
                {
                    var point = Marshal.PtrToStructure<Point>(data);
                    bool inside = point.X >= bounds.Left && point.X < bounds.Right &&
                        point.Y >= bounds.Top && point.Y < bounds.Bottom;
                    if (!inside && !ignore(point.X, point.Y)) dismiss();
                }
                return CallNextHookEx(IntPtr.Zero, code, message, data);
            };
            const int lowLevelMouse = 14;
            hook = SetWindowsHookEx(lowLevelMouse, callback, GetModuleHandle(null), 0);
        }

        public void Dispose()
        {
            if (hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
    }

    internal static IntPtr Foreground() => GetForegroundWindow();
    internal static bool PointerInWindow(IntPtr window, out int x, out int y)
    {
        x = y = 0;
        if (!GetCursorPos(out var point) || GetAncestor(WindowFromPoint(point), 2) != window ||
            !ScreenToClient(window, ref point)) return false;
        x = point.X;
        y = point.Y;
        return true;
    }
    internal static void DisableActivation(IntPtr hwnd)
    {
        SetPassive(hwnd,true);
        StyleCorners(hwnd, 3);
    }

    internal static void StyleCorners(IntPtr hwnd, int corners)
    {
        const int caption = 0x00C00000, thickFrame = 0x00040000;
        const int dialogEdge = 0x0001, windowEdge = 0x0100, clientEdge = 0x0200;
        SetWindowLong(hwnd, -16, GetWindowLong(hwnd, -16) & ~(caption | thickFrame));
        SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) & ~(dialogEdge | windowEdge | clientEdge));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0037); // Recalculate the non-client area without activating the window.
        int noBorder = unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(hwnd, 33, ref corners, sizeof(int));
        DwmSetWindowAttribute(hwnd, 34, ref noBorder, sizeof(int));
    }

    internal static void SetPassive(IntPtr hwnd,bool passive)
    {
        const int noActivate=0x08000000, toolWindow=0x80;
        var style=GetWindowLong(hwnd,-20)|toolWindow;
        SetWindowLong(hwnd,-20,passive?style|noActivate:style&~noActivate);
    }

    internal static string? Context(IntPtr window, IntPtr dock)
    {
        if (window == IntPtr.Zero || window == dock) return null;
        var name = new StringBuilder(80);
        GetClassName(window, name, name.Capacity);
        switch (name.ToString())
        {
            case "CabinetWClass":
            case "ExploreWClass":
                return "Explorer";
            case "Shell_TrayWnd":
            case "Shell_SecondaryTrayWnd":
                return null;
        }
        GetWindowThreadProcessId(window, out var pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName.ToLowerInvariant() switch
            {
                "systemsettings" => "Settings",
                "msedge" or "chrome" or "firefox" or "brave" or "opera" => "Browser",
                _ => ""
            };
        }
        catch (ArgumentException) { return ""; }
    }

    internal static void KeepAboveTaskbar(IntPtr dock,RectInt32 bounds,bool force)
    {
        var hit=GetAncestor(WindowFromPoint(new Point { X=bounds.X+bounds.Width/2,Y=bounds.Y+bounds.Height/2 }),2);
        if(force||hit==FindWindow("Shell_TrayWnd",null))
            SetWindowPos(dock,new IntPtr(-1),0,0,0,0,0x0001|0x0002|0x0010|0x0200);
    }

    internal static RectInt32 ShelfBounds(RectInt32? dock)
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        var monitor = new Monitor { Size = Marshal.SizeOf<Monitor>() };
        if (!GetMonitorInfo(MonitorFromWindow(taskbar, 1), ref monitor)) return new RectInt32(16, 16, 410, 450);
        var scale = Math.Max(1, GetDpiForWindow(taskbar) / 96d);
        var area = monitor.Work;
        int inset = (int)Math.Round(12 * scale);
        int width = Math.Min(area.Width - 2 * inset, (int)Math.Round(426 * scale));
        int height = Math.Min(area.Height - 2 * inset, (int)Math.Round(460 * scale));
        int left = Math.Clamp(dock?.X ?? area.Right - width - inset, area.Left + inset, area.Right - width - inset);
        int top = Math.Clamp((dock?.Y ?? area.Bottom) - height - inset, area.Top + inset, area.Bottom - height - inset);
        return new RectInt32(left, top, width, height);
    }

    internal static bool TryTaskbar(IntPtr foreground, int widthDip, out RectInt32 result)
    {
        result = default;
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar) || !GetWindowRect(taskbar, out var bar)) return false;
        var monitor = new Monitor { Size = Marshal.SizeOf<Monitor>() };
        if (!GetMonitorInfo(MonitorFromWindow(taskbar, 2), ref monitor)) return false;
        var screen = monitor.Bounds;
        int visibleWidth = Math.Min(bar.Right, screen.Right) - Math.Max(bar.Left, screen.Left);
        int visibleHeight = Math.Min(bar.Bottom, screen.Bottom) - Math.Max(bar.Top, screen.Top);
        var data = new AppBar { Size = (uint)Marshal.SizeOf<AppBar>() };
        bool autoHide = (SHAppBarMessage(4, ref data).ToUInt64() & 1) != 0;
        if (visibleWidth < 8 || visibleHeight < 8) return false;
        if (autoHide && GetAncestor(WindowFromPoint(new Point { X=(bar.Left+bar.Right)/2,Y=(bar.Top+bar.Bottom)/2 }), 2) != taskbar)
            return false;
        if (foreground != taskbar && !IsZoomed(foreground) && GetWindowRect(foreground, out var front) &&
            front.Left <= screen.Left && front.Top <= screen.Top && front.Right >= screen.Right && front.Bottom >= screen.Bottom)
            return false;

        var scale = Math.Max(1, GetDpiForWindow(taskbar) / 96d);
        int width = (int)Math.Round(widthDip * scale), height = (int)Math.Round(38 * scale);
        bool bottom = bar.Width > bar.Height && bar.Top > screen.Top;
        bool center = !Equals(Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl", 1), 0);
        int x = Math.Max(screen.Left, bar.Left) + (int)Math.Round(8 * scale);
        int y = bottom && center ? bar.Top + (bar.Height-height)/2 : bottom ? bar.Top-height-3 : Math.Max(bar.Bottom,screen.Top)+3;
        result = new RectInt32(x,y,width,height);
        return true;
    }
}
