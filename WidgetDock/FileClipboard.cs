using System.Runtime.InteropServices;
using System.Text;

namespace Cai.WidgetDock;

static class FileClipboard
{
    const uint FileDrop = 15;
    internal const int Capacity = 64;

    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);
    [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint DragQueryFile(IntPtr drop, uint index, StringBuilder? path, uint capacity);

    internal static bool TryRead(out string[] paths)
    {
        paths = [];
        if (!IsClipboardFormatAvailable(FileDrop)) return true;
        if (!OpenClipboard(IntPtr.Zero)) return false;
        try
        {
            var drop = GetClipboardData(FileDrop);
            if (drop == IntPtr.Zero) return !IsClipboardFormatAvailable(FileDrop);
            var count = Math.Min(DragQueryFile(drop, uint.MaxValue, null, 0), Capacity);
            var result = new List<string>();
            for (uint index = 0; index < count; index++)
            {
                var length = DragQueryFile(drop, index, null, 0);
                if (length == 0 || length > 32767) continue;
                var path = new StringBuilder((int)length + 1);
                if (DragQueryFile(drop, index, path, (uint)path.Capacity) != 0) result.Add(path.ToString());
            }
            paths = result.ToArray();
            return true;
        }
        finally { CloseClipboard(); }
    }

    internal static bool TryCopy(IntPtr owner, string[] paths)
    {
        var memory = AllocateDrop(paths);
        if (memory == IntPtr.Zero) return false;
        try
        {
            if (!OpenClipboard(owner)) return false;
            try
            {
                if (!EmptyClipboard() || SetClipboardData(FileDrop, memory) == IntPtr.Zero) return false;
                memory = IntPtr.Zero;
                return true;
            }
            finally { CloseClipboard(); }
        }
        finally { if (memory != IntPtr.Zero) GlobalFree(memory); }
    }

    static IntPtr AllocateDrop(string[] paths)
    {
        var fileList = Encoding.Unicode.GetBytes(string.Join('\0', paths) + "\0\0");
        // DROPFILES header followed by the double-null-terminated UTF-16 paths.
        const int headerSize = 20;
        var bytes = new byte[headerSize + fileList.Length];
        bytes[0] = headerSize;
        bytes[16] = 1;
        fileList.CopyTo(bytes, headerSize);
        var storage = GlobalAlloc(2, (UIntPtr)bytes.Length);
        if (storage == IntPtr.Zero) return IntPtr.Zero;
        var address = GlobalLock(storage);
        if (address == IntPtr.Zero) { GlobalFree(storage); return IntPtr.Zero; }
        try { Marshal.Copy(bytes, 0, address, bytes.Length); }
        finally { GlobalUnlock(storage); }
        return storage;
    }
}
