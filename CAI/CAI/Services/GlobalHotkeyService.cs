using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace CAI.Services
{
    public class GlobalHotkeyService : IDisposable
    {
        // P/Invoke declarations
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CreateWindowEx(
            uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
            int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
            IntPtr hInstance, IntPtr lpParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int pt_x;
            public int pt_y;
        }

        private const uint WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 9000;

        // Modifiers
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_WIN = 0x0008;
        private const uint MOD_NOREPEAT = 0x4000;

        // Copilot key is usually Shift + Win + F23
        private const uint VK_F23 = 0x86;

        public event EventHandler? HotkeyPressed;

        private IntPtr _hwnd;
        private System.Threading.Thread? _messageLoopThread;

        public void Start()
        {
            _messageLoopThread = new System.Threading.Thread(MessageLoop);
            _messageLoopThread.IsBackground = true;
            _messageLoopThread.SetApartmentState(System.Threading.ApartmentState.STA);
            _messageLoopThread.Start();
        }

        private void MessageLoop()
        {
            // Create a message-only window
            _hwnd = CreateWindowEx(0, "Static", "CAI_HotkeyWindow", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

            if (_hwnd != IntPtr.Zero)
            {
                // Register Copilot Key (Shift + Win + F23)
                // Note: Some keyboards might just send LWin + C. We will register both to be safe.
                RegisterHotKey(_hwnd, HOTKEY_ID, MOD_SHIFT | MOD_WIN | MOD_NOREPEAT, VK_F23);
                RegisterHotKey(_hwnd, HOTKEY_ID + 1, MOD_WIN | MOD_NOREPEAT, 0x43); // Win + C

                MSG msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0))
                {
                    if (msg.message == WM_HOTKEY)
                    {
                        // Fire event on UI thread
                        if (Application.Current is App app)
                        {
                            // In WinUI 3, we don't have a global Dispatcher easily accessible, 
                            // but we can just fire the event and let the subscriber handle marshaling 
                            // if they are bound to a specific window, or we can use the DispatcherQueue.
                        }
                        HotkeyPressed?.Invoke(this, EventArgs.Empty);
                    }
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
            }
        }

        public void Dispose()
        {
            if (_hwnd != IntPtr.Zero)
            {
                UnregisterHotKey(_hwnd, HOTKEY_ID);
                UnregisterHotKey(_hwnd, HOTKEY_ID + 1);
                DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
        }
    }
}
