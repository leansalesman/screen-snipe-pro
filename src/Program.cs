using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Screen Snipe Pro")]
[assembly: AssemblyProduct("Screen Snipe Pro")]
[assembly: AssemblyVersion("1.0.2.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

static class Art
{
    /// <summary>The icon: a white camera on black, drawn fresh at each size so it stays sharp.</summary>
    public static Bitmap Draw(int n)
    {
        Bitmap b = new Bitmap(n, n, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b))
        using (GraphicsPath body = new GraphicsPath())
        {
            g.FillRectangle(Brushes.Black, 0, 0, n, n);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            int l = (int)Math.Round(n * 0.11), r = n - l, top = (int)Math.Round(n * 0.31), bot = (int)Math.Round(n * 0.81);
            float c = n * 0.14f, mid = n / 2f;
            body.AddArc(l, top, c, c, 180, 90); body.AddArc(r - c, top, c, c, 270, 90);
            body.AddArc(r - c, bot - c, c, c, 0, 90); body.AddArc(l, bot - c, c, c, 90, 90);
            body.CloseFigure();
            g.FillPath(Brushes.White, body);
            float bump = (int)Math.Round(n * 0.19);
            g.FillPolygon(Brushes.White, new PointF[] { new PointF(n * 0.30f, top + 1), new PointF(n * 0.38f, bump), new PointF(n * 0.62f, bump), new PointF(n * 0.70f, top + 1) });
            float cy = (top + bot) / 2f, lens = n * 0.185f, glass = n * 0.095f;
            g.FillEllipse(Brushes.Black, mid - lens, cy - lens, lens * 2, lens * 2);
            g.FillEllipse(Brushes.White, mid - glass, cy - glass, glass * 2, glass * 2);
        }
        return b;
    }
    public static Icon Make(int n)
    {
        using (Bitmap b = Draw(n))
        {
            IntPtr h = b.GetHicon();
            try { using (Icon i = Icon.FromHandle(h)) return (Icon)i.Clone(); }
            finally { /* the clone shares the handle for the life of the app */ }
        }
    }
}

/// <summary>A small message in the corner. Click it to see the file.</summary>
sealed class Toast : Form
{
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly string file;
    public Toast(string text, string path, Rectangle screen)
    {
        file = path;
        float k = Native.ScaleAt(new Point(screen.X + screen.Width / 2, screen.Y + screen.Height / 2));
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        BackColor = Color.Black; ForeColor = Color.White;
        Font = new Font("Segoe UI", 14 * k, GraphicsUnit.Pixel);
        Text = text;
        Size s = TextRenderer.MeasureText(text, Font);
        Rectangle wa = Screen.FromRectangle(screen).WorkingArea;
        int w = s.Width + (int)(32 * k), h = (int)(40 * k), gap = (int)(16 * k);
        Bounds = new Rectangle(wa.Right - w - gap, wa.Bottom - h - gap, w, h);
        if (file != null) Cursor = Cursors.Hand;
        timer.Interval = 2200;
        timer.Tick += delegate { Close(); };
        timer.Start();
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x8; return p; } // no focus, no Alt+Tab, on top
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.DrawRectangle(Pens.White, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
    protected override void OnClick(EventArgs e)
    {
        Close();
        if (file != null && File.Exists(file)) Process.Start("explorer.exe", "/select,\"" + file + "\"");
    }
    protected override void Dispose(bool d) { if (d) timer.Dispose(); base.Dispose(d); }
}

/// <summary>Lives in the tray, listens for the hotkeys, and delivers finished shots.</summary>
sealed class App : Form
{
    const string CopiedText = "Copied", BusyText = "Clipboard was busy. Nothing copied.";
    const int SnipId = 1, FullId = 2, WM_HOTKEY = 0x0312, WM_RECORD = 0x8001;
    public static readonly int WM_OPEN = Native.RegisterWindowMessage("ScreenSnipePro.Open");

    readonly Settings cfg = Settings.Load();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Icon bigIcon = Art.Make(32);
    Overlay overlay;
    SettingsForm settings;
    Toast toast;
    volatile bool paused; // while a new hotkey is being recorded

    public App(bool quiet)
    {
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        Text = "ScreenSnipeProHost";
        IntPtr force = Handle; // listen without ever showing a window

        tray.Icon = Art.Make(SystemInformation.SmallIconSize.Width);
        tray.Text = "Screen Snipe Pro";
        tray.ContextMenu = new ContextMenu(new MenuItem[] {
            new MenuItem("Snip an area", delegate { Later(Snip); }),
            new MenuItem("Full screen", delegate { Later(Full); }),
            new MenuItem("-"),
            new MenuItem("Open folder", delegate { OpenFolder(); }),
            new MenuItem("Settings", delegate { OpenSettings(); }),
            new MenuItem("-"),
            new MenuItem("Quit", delegate { Quit(); }) });
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Snip(); };
        tray.Visible = true;

        IntPtr me = Handle;
        PrintKey.Pressed = delegate(Keys k)
        {
            if (paused) return Native.PostMessage(me, WM_RECORD, (IntPtr)(int)k, IntPtr.Zero);
            int id = k == cfg.Snip ? SnipId : k == cfg.Full ? FullId : 0;
            return id != 0 && Native.PostMessage(me, WM_HOTKEY, (IntPtr)id, IntPtr.Zero);
        };
        PrintKey.Start();
        string problem = StartKeys();
        if (cfg.FirstRun) { cfg.Save(); OpenSettings(); }
        else if (problem != "") OpenSettings();
        else if (!quiet) Say("Ready: " + Settings.Name(cfg.Snip) + " to snip", null, Screen.PrimaryScreen.Bounds);
    }

    protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY) { if ((int)m.WParam == SnipId) Snip(); else Full(); return; }
        if (m.Msg == WM_RECORD) { if (settings != null && !settings.IsDisposed) settings.TakePrintKey((Keys)(int)m.WParam); return; }
        if (m.Msg == WM_OPEN) { OpenSettings(); return; }
        base.WndProc(ref m);
    }

    // ---- hotkeys ------------------------------------------------------------

    bool Take(int id, Keys k)
    {
        uint mods = 0x4000; // no repeats while held
        if ((k & Keys.Alt) != 0) mods |= 1;
        if ((k & Keys.Control) != 0) mods |= 2;
        if ((k & Keys.Shift) != 0) mods |= 4;
        return Native.RegisterHotKey(Handle, id, mods, (uint)(k & Keys.KeyCode));
    }
    void StopKeys() { Native.UnregisterHotKey(Handle, SnipId); Native.UnregisterHotKey(Handle, FullId); }
    string StartKeys()
    {
        StopKeys();
        paused = false;
        string bad = "";
        if (!Take(SnipId, cfg.Snip)) bad = Settings.Name(cfg.Snip);
        if (!Take(FullId, cfg.Full)) bad += (bad == "" ? "" : " and ") + Settings.Name(cfg.Full);
        return bad == "" ? "" : bad + " is taken by another app. Pick a different key.";
    }

    // ---- shots ----------------------------------------------------------------

    void Later(Action a) // lets the tray menu fade first
    {
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
        t.Interval = 250;
        t.Tick += delegate { t.Dispose(); a(); };
        t.Start();
    }

    void ClearToast()
    {
        if (toast == null || toast.IsDisposed) return;
        toast.Close();
        Native.DwmFlush(); Native.DwmFlush(); // keep our own message out of the picture
    }

    void Snip()
    {
        if (overlay != null) return;
        ClearToast();
        try
        {
            Rectangle all = SystemInformation.VirtualScreen;
            Overlay now = overlay = new Overlay(Native.CaptureScreen(all), all, Native.FindTargets());
            overlay.Done = delegate(Bitmap b, bool save) { Deliver(b, save, Screen.FromPoint(Cursor.Position).Bounds, now.Copied); };
            now.CopyNow = delegate(Bitmap b)
            {
                using (MemoryStream png = new MemoryStream()) { b.Save(png, ImageFormat.Png); return ToClipboard(b, png); }
            };
            now.CloseAfter = cfg.CloseAfter;
            now.FormClosed += delegate
            {
                overlay = null;
                if (now.Tried && !now.Finished) Say(now.Copied ? CopiedText : BusyText, null, Screen.FromPoint(Cursor.Position).Bounds);
            };
            overlay.Show();
        }
        catch (Exception e) { overlay = null; Say("Couldn't capture: " + e.Message, null, Screen.PrimaryScreen.Bounds); }
    }

    void Full()
    {
        if (overlay != null) return;
        ClearToast();
        Rectangle r = Native.ActiveScreen();
        try
        {
            Bitmap b = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
            using (Native.Surface s = Native.CaptureScreen(r))
            using (Graphics g = Graphics.FromImage(b))
            {
                IntPtr dc = g.GetHdc();
                Native.Copy(dc, new Rectangle(0, 0, r.Width, r.Height), s.Dc, 0, 0);
                g.ReleaseHdc(dc);
            }
            Deliver(b, true, r, false);
        }
        catch (Exception e) { Say("Couldn't capture: " + e.Message, null, r); }
    }

    void Deliver(Bitmap b, bool save, Rectangle screen, bool copied)
    {
        string path = null, saveError = null;
        using (b)
        using (MemoryStream png = new MemoryStream())
        {
            b.Save(png, ImageFormat.Png);
            if (save)
            {
                try { path = Write(png); }
                catch (Exception e) { saveError = e.Message; }
            }
            if (!copied) copied = ToClipboard(b, png);
        }
        string msg = saveError != null ? "Not saved: " + saveError
            : path != null ? "Saved to " + new DirectoryInfo(Path.GetDirectoryName(path)).Name + (copied ? " and copied" : ", but the clipboard was busy")
            : copied ? CopiedText : BusyText;
        Say(msg, path, screen);
        GC.Collect();
    }

    static bool ToClipboard(Bitmap b, MemoryStream png)
    {
        try
        {
            DataObject d = new DataObject();
            d.SetData(DataFormats.Bitmap, true, b);
            d.SetData("PNG", false, png);
            Clipboard.SetDataObject(d, true, 10, 60);
            return true;
        }
        catch (ExternalException) { return false; }
    }

    string Write(MemoryStream png)
    {
        string dir = cfg.FolderPath, name = "Snipe " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
        Directory.CreateDirectory(dir);
        string p = Path.Combine(dir, name + ".png");
        for (int i = 2; File.Exists(p); i++) p = Path.Combine(dir, name + " (" + i + ").png");
        using (FileStream f = new FileStream(p, FileMode.CreateNew)) png.WriteTo(f);
        return p;
    }

    // ---- small windows ----------------------------------------------------------

    void Say(string text, string path, Rectangle screen)
    {
        if (toast != null && !toast.IsDisposed) toast.Close();
        toast = new Toast(text, path, screen);
        toast.Show();
    }

    void OpenSettings()
    {
        if (settings == null || settings.IsDisposed) settings = new SettingsForm(cfg, delegate { StopKeys(); paused = true; }, StartKeys, bigIcon);
        settings.Show();
        settings.Activate();
    }

    void OpenFolder()
    {
        try { Directory.CreateDirectory(cfg.FolderPath); Process.Start("explorer.exe", "\"" + cfg.FolderPath + "\""); }
        catch (Exception e) { Say(e.Message, null, Screen.PrimaryScreen.Bounds); }
    }

    void Quit() { StopKeys(); tray.Visible = false; Application.Exit(); }

    protected override void Dispose(bool d) { if (d) tray.Dispose(); base.Dispose(d); }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool first;
        using (Mutex one = new Mutex(true, "ScreenSnipePro.Running", out first))
        {
            if (!first) 
            {
                // Already running: ask that copy to show its settings
                IntPtr host = Native.FindWindow(null, "ScreenSnipeProHost");
                Native.AllowSetForegroundWindow(-1);
                if (host != IntPtr.Zero) Native.PostMessage(host, App.WM_OPEN, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            App app = new App(Array.IndexOf(args, "--quiet") >= 0);
            Application.Run();
            app.Dispose();
        }
    }
}
