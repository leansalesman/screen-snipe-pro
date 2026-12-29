using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

/// <summary>
/// Windows 11 sends Print Screen to Snipping Tool before normal hotkeys see it.
/// This catches that one key first. Every other key is passed straight on, unread.
/// </summary>
static class PrintKey
{
    delegate IntPtr Proc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, Proc p, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);

    /// <summary>Returns true to keep the key. Runs on its own thread, so it must be quick.</summary>
    public static Func<Keys, bool> Pressed;
    static readonly Proc keep = Hook; // must outlive the hook
    static bool held;

    public static void Start()
    {
        // Its own thread, so typing never waits on a capture
        Thread t = new Thread(delegate() { SetWindowsHookEx(13, keep, GetModuleHandle(null), 0); Application.Run(); });
        t.IsBackground = true;
        t.Start();
    }

    static bool Down(int k) { return (GetAsyncKeyState(k) & 0x8000) != 0; }

    static IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        if (code == 0 && Marshal.ReadInt32(l) == 0x2C)
        {
            bool up = ((int)w & 1) == 1; // WM_KEYUP and WM_SYSKEYUP are odd
            if (up) { if (held) { held = false; return (IntPtr)1; } }
            else if (held) return (IntPtr)1; // key repeat
            else if (!Down(0x5B) && !Down(0x5C)) // leave Win + PrtScn to Windows
            {
                Keys k = Keys.PrintScreen;
                if (Down(0x11)) k |= Keys.Control;
                if (Down(0x12)) k |= Keys.Alt;
                if (Down(0x10)) k |= Keys.Shift;
                if (Pressed(k)) { held = true; return (IntPtr)1; }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }
}
