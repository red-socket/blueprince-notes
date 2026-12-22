using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace BluePrinceNotes.Util;

/// <summary>
/// Reads a picture from the Windows clipboard, which Unity can't do (it only knows text). Windows and Wine offer
/// every bitmap on the clipboard as CF_DIB, whatever format the other program used.
/// </summary>
internal static class ClipboardImage
{
    private const uint CF_DIB = 8;
    private const long MaxBytes = 512L * 1024 * 1024;

    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr mem);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr mem);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr mem);

    /// <summary>The clipboard holds a picture. Cheap: doesn't open the clipboard.</summary>
    public static bool Available => IsClipboardFormatAvailable(CF_DIB);

    /// <summary>The clipboard's picture as a packed DIB. Throws if it can't be read.</summary>
    public static byte[] ReadDib()
    {
        // Another program (a clipboard manager, the snipping tool) may hold the clipboard for a moment.
        for (int tries = 0; !OpenClipboard(IntPtr.Zero); tries++)
        {
            if (tries == 5) throw new IOException($"the clipboard is busy (error {Marshal.GetLastWin32Error()})");
            Thread.Sleep(10);
        }
        try
        {
            IntPtr mem = GetClipboardData(CF_DIB);
            if (mem == IntPtr.Zero) throw new IOException($"no picture on the clipboard (error {Marshal.GetLastWin32Error()})");
            long size = (long)GlobalSize(mem).ToUInt64();
            if (size <= 0 || size > MaxBytes) throw new InvalidDataException($"unexpected clipboard size ({size} bytes)");
            IntPtr p = GlobalLock(mem);
            if (p == IntPtr.Zero) throw new IOException($"can't read the clipboard (error {Marshal.GetLastWin32Error()})");
            try
            {
                var data = new byte[size];
                Marshal.Copy(p, data, 0, data.Length);
                return data;
            }
            finally { GlobalUnlock(mem); }
        }
        finally { CloseClipboard(); }
    }
}
