using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int L, T, R, B;
        public Rectangle ToRect() { return Rectangle.FromLTRB(L, T, Math.Max(L, R), Math.Max(T, B)); }
    }
    public delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, int f);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int t, out uint x, out uint y);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int n);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
    [DllImport("dwmapi.dll")] public static extern int DwmFlush();
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, int[] header, uint use, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] public static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int op);
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint f, IntPtr t, out IntPtr p);

    /// <summary>An off-screen bitmap that can be copied to and from quickly.</summary>
    public sealed class Surface : IDisposable
    {
        public readonly IntPtr Dc;
        public readonly int Width, Height;
        /// <summary>32-bit pixels, top row first.</summary>
        public readonly IntPtr Bits;
        IntPtr bmp, old;

        public Surface(int w, int h)
        {
            Width = w; Height = h;
            IntPtr screen = GetDC(IntPtr.Zero);
            Dc = CreateCompatibleDC(screen);
            bmp = CreateDIBSection(screen, new int[] { 40, w, -h, 1 | (32 << 16), 0, 0, 0, 0, 0, 0 }, 0, out Bits, IntPtr.Zero, 0);
            ReleaseDC(IntPtr.Zero, screen);
            if (bmp == IntPtr.Zero) { DeleteDC(Dc); throw new OutOfMemoryException("Could not create a bitmap."); }
            old = SelectObject(Dc, bmp);
        }
        public void Dispose()
        {
            if (bmp == IntPtr.Zero) return;
            SelectObject(Dc, old); DeleteObject(bmp); DeleteDC(Dc);
            bmp = IntPtr.Zero;
        }
    }

    public static void Copy(IntPtr to, Rectangle r, IntPtr from, int sx, int sy)
    {
        if (r.Width > 0 && r.Height > 0) BitBlt(to, r.X, r.Y, r.Width, r.Height, from, sx, sy, 0x00CC0020);
    }

    public static Surface CaptureScreen(Rectangle r)
    {
        Surface s = new Surface(r.Width, r.Height);
        IntPtr screen = GetDC(IntPtr.Zero);
        try { Copy(s.Dc, new Rectangle(0, 0, r.Width, r.Height), screen, r.X, r.Y); }
        finally { ReleaseDC(IntPtr.Zero, screen); }
        return s;
    }

    public static float ScaleAt(Point p)
    {
        uint x, y;
        try { if (GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out x, out y) == 0) return x / 96f; }
        catch (DllNotFoundException) { }
        return 1f;
    }

    public static string Downloads()
    {
        IntPtr p;
        if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0)
        {
            string s = Marshal.PtrToStringUni(p);
            Marshal.FreeCoTaskMem(p);
            return s;
        }
        return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    static string ClassOf(IntPtr h)
    {
        StringBuilder b = new StringBuilder(64);
        GetClassName(h, b, 64);
        return b.ToString();
    }

    /// <summary>The monitor being worked on: the one with the active window, else the one with the mouse.</summary>
    public static Rectangle ActiveScreen()
    {
        IntPtr h = GetForegroundWindow();
        if (h != IntPtr.Zero && IsWindowVisible(h) && !IsIconic(h))
        {
            string c = ClassOf(h);
            RECT r;
            if (c != "Progman" && c != "WorkerW" && !c.StartsWith("Shell_") && GetWindowRect(h, out r) && r.ToRect().Width > 0)
                return Screen.FromRectangle(r.ToRect()).Bounds;
        }
        return Screen.FromPoint(Cursor.Position).Bounds;
    }

    /// <summary>A window on screen plus the panels inside it.</summary>
    public sealed class Target
    {
        public Rectangle Bounds;
        public List<Rectangle> Panels = new List<Rectangle>();
    }

    /// <summary>Visible windows, front to back, in screen coordinates.</summary>
    public static List<Target> FindTargets()
    {
        List<Target> list = new List<Target>();
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            int cloaked;
            if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
            if ((GetWindowLong(h, -20) & 0x20) != 0) return true; // click-through overlays
            string c = ClassOf(h);
            if (c == "Progman" || c == "WorkerW") return true;
            RECT r;
            if (DwmGetWindowAttribute(h, 9, out r, 16) != 0 && !GetWindowRect(h, out r)) return true;
            Target t = new Target();
            t.Bounds = r.ToRect();
            if (t.Bounds.Width < 24 || t.Bounds.Height < 24) return true;
            EnumChildWindows(h, delegate(IntPtr k, IntPtr l2)
            {
                RECT q;
                if (IsWindowVisible(k) && GetWindowRect(k, out q))
                {
                    Rectangle b = Rectangle.Intersect(q.ToRect(), t.Bounds);
                    if (b.Width >= 60 && b.Height >= 40 && b != t.Bounds && !t.Panels.Contains(b)) t.Panels.Add(b);
                }
                return true;
            }, IntPtr.Zero);
            list.Add(t);
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
