using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace CaiDesktop
{
    internal sealed class ReservedSidebar : IDisposable
    {
        const uint New = 0, Remove = 1, QueryPosition = 2, SetPosition = 3, Activate = 6, WindowPositionChanged = 9;
        readonly Window window;
        readonly HwndSource source;
        readonly IntPtr handle;
        readonly int callback = RegisterWindowMessage("CAI.Desktop.AppBar");
        readonly int taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        string device;
        bool right, registered, negotiating, queued, disposed;
        double width;
        Rect reserved;

        [StructLayout(LayoutKind.Sequential)]
        struct Rect
        {
            public int Left, Top, Right, Bottom;
            public bool Same(Rect other) => Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct AppBarData
        {
            public int Size;
            public IntPtr Window;
            public int Callback, Edge;
            public Rect Rect;
            public IntPtr Param;
        }

        [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int left, int top, int width, int height, uint flags);

        internal ReservedSidebar(Window window)
        {
            this.window = window;
            handle = new WindowInteropHelper(window).Handle;
            source = HwndSource.FromHwnd(handle);
            source.AddHook(Hook);
            window.IsVisibleChanged += VisibilityChanged;
            window.StateChanged += StateChanged;
            window.Closed += Closed;
        }

        internal void Dock(Forms.Screen screen, bool rightEdge, double widthDip)
        {
            if (device != screen.DeviceName || right != rightEdge) Unregister();
            device = screen.DeviceName;
            right = rightEdge;
            width = widthDip;
            Update();
        }

        internal void Release()
        {
            device = null;
            Unregister();
        }

        AppBarData Data() => new AppBarData { Size = Marshal.SizeOf(typeof(AppBarData)), Window = handle, Callback = callback, Edge = right ? 2 : 0 };

        void Unregister()
        {
            if (!registered) return;
            registered = false;
            reserved = default;
            var data = Data();
            SHAppBarMessage(Remove, ref data);
        }

        void Update()
        {
            if (disposed || negotiating || device == null) return;
            if (!window.IsVisible || window.WindowState != WindowState.Normal) { Unregister(); return; }
            negotiating = true;
            try
            {
                var data = Data();
                if (!registered)
                {
                    registered = SHAppBarMessage(New, ref data) != UIntPtr.Zero;
                    if (!registered) return;
                }
                var screen = Forms.Screen.AllScreens.FirstOrDefault(m => m.DeviceName == device) ?? Forms.Screen.FromHandle(handle);
                var bounds = screen.Bounds;
                device = screen.DeviceName;
                var pixels = Math.Max(1, Math.Min(bounds.Width - 1, (int)Math.Round(width * source.CompositionTarget.TransformToDevice.M11)));
                // Start from the full monitor. WorkingArea already excludes this sidebar.
                data.Rect = new Rect { Left = bounds.Left, Right = bounds.Right, Top = bounds.Top, Bottom = bounds.Bottom };
                if (right) data.Rect.Left = bounds.Right - pixels;
                else data.Rect.Right = bounds.Left + pixels;
                SHAppBarMessage(QueryPosition, ref data);
                if (right) data.Rect.Left = data.Rect.Right - pixels;
                else data.Rect.Right = data.Rect.Left + pixels;
                if (!data.Rect.Same(reserved))
                {
                    SHAppBarMessage(SetPosition, ref data);
                    reserved = data.Rect;
                }
                if (!GetWindowRect(handle, out var current) || !reserved.Same(current))
                    SetWindowPos(handle, IntPtr.Zero, reserved.Left, reserved.Top, reserved.Right - reserved.Left,
                        reserved.Bottom - reserved.Top, 0x14); // Preserve activation and z-order.
            }
            finally { negotiating = false; }
        }

        void Schedule()
        {
            if (queued || disposed || device == null) return;
            queued = true;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { queued = false; Update(); }));
        }

        IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (device == null) return IntPtr.Zero;
            if (message == taskbarCreated)
            {
                registered = false;
                reserved = default;
                Schedule();
            }
            else if (message == 0x007E || message == 0x02E0) Schedule(); // Display layout or DPI changed.
            else if (message == callback && wParam == new IntPtr(1)) Schedule(); // ABN_POSCHANGED
            else if (registered && (message == 0x0006 || message == 0x0047))
            {
                var data = Data();
                SHAppBarMessage(message == 0x0006 ? Activate : WindowPositionChanged, ref data);
            }
            else if (message == 0x0002) Release(); // WM_DESTROY
            return IntPtr.Zero;
        }

        void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => Update();
        void StateChanged(object sender, EventArgs args) => Update();
        void Closed(object sender, EventArgs args) => Dispose();
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Release();
            window.IsVisibleChanged -= VisibilityChanged;
            window.StateChanged -= StateChanged;
            window.Closed -= Closed;
            if (!source.IsDisposed) source.RemoveHook(Hook);
        }
    }
}
