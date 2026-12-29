// Drives the overlay off-screen with a made-up screenshot, so nothing on the real screen is touched.
using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Imaging; using System.Reflection; using System.Windows.Forms;
static class OverlayTest
{
    static Overlay o; static Bitmap got; static bool saved, shift; static int copies; static int bad;
    static Rectangle area = new Rectangle(-9000, -9000, 1200, 700);
    static void Call(string n, object a) { typeof(Overlay).GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, new object[] { a }); }
    static void M(string n, int x, int y, int clicks = 1, MouseButtons b = MouseButtons.Left, int delta = 0) { Call(n, new MouseEventArgs(b, clicks, x, y, delta)); }
    static void Drag(int x, int y, int x2, int y2) { M("OnMouseDown", x, y); M("OnMouseMove", (x + x2) / 2, (y + y2) / 2 + 9); M("OnMouseMove", x2, y2); M("OnMouseUp", x2, y2); }
    static void Key(Keys k) { object[] a = { new Message(), k }; typeof(Overlay).GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, a); }
    static Rectangle Sel { get { return (Rectangle)typeof(Overlay).GetField("sel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); } }
    static Point Button(int i)
    {
        object it = ((System.Collections.IList)typeof(Overlay).GetField("items", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o))[i];
        Rectangle r = (Rectangle)it.GetType().GetField("Box").GetValue(it);
        return new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
    }
    static void Click(int i) { Point p = Button(i); M("OnMouseMove", p.X, p.Y); M("OnMouseDown", p.X, p.Y); M("OnMouseUp", p.X, p.Y); }
    static void Is(string what, object a, object b) { bool ok = a.Equals(b); if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (ok ? "" : ": got " + a + ", wanted " + b)); }
    static void Open(bool show = true)
    {
        Native.Surface s = new Native.Surface(area.Width, area.Height);
        using (Graphics g = Graphics.FromHdc(s.Dc))
        {
            g.Clear(Color.White);
            using (Font f = new Font("Segoe UI", 20)) for (int y = 0; y < 700; y += 50) g.DrawString("Sample screen text, row " + y, f, Brushes.DimGray, 40 + y % 300, y);
        }
        Native.Target t = new Native.Target(); t.Bounds = new Rectangle(-8900, -8900, 600, 400); t.Panels.Add(new Rectangle(-8880, -8800, 300, 250));
        got = null; saved = false;
        o = new Overlay(s, area, new List<Native.Target> { t });
        o.Done = delegate(Bitmap b, bool sv) { got = b; saved = sv; };
        copies = 0; shift = false; o.WindowKey = delegate { return shift; };
        o.CopyNow = delegate(Bitmap b) { copies++; return true; };
        if (show) o.Show();
    }
    static void Shot(string p) { using (Bitmap b = new Bitmap(1200, 700)) using (Graphics g = Graphics.FromImage(b)) { using (PaintEventArgs e = new PaintEventArgs(g, new Rectangle(0, 0, 1200, 700))) Call("OnPaint", e); b.Save(p); } }
    [STAThread] static int Main(string[] a)
    {
        Open();
        Is("overlay size", o.Size, area.Size);
        M("OnMouseMove", 200, 250); Is("hover picks panel", Sel, new Rectangle(120, 200, 300, 250));
        M("OnMouseWheel", 200, 250, 0, MouseButtons.None, 120); Is("wheel picks window", Sel, new Rectangle(100, 100, 600, 400));
        M("OnMouseDown", 200, 250); M("OnMouseUp", 200, 250); Is("click keeps highlighted window", Sel, new Rectangle(100, 100, 600, 400));
        Key(Keys.Enter); Is("enter copies size", got.Size, new Size(600, 400)); Is("enter does not save", saved, false); Is("closed", o.IsDisposed, true);

        Open(); Drag(200, 150, 699, 449); Is("drag area", Sel, Rectangle.FromLTRB(200, 150, 700, 450));
        Drag(699, 449, 799, 499); Is("resize corner", Sel, Rectangle.FromLTRB(200, 150, 800, 500));
        Drag(400, 300, 410, 320); Is("move", Sel, new Rectangle(210, 170, 600, 350));
        Key(Keys.Left); Key(Keys.Shift | Keys.Down); Is("arrow keys", Sel, new Rectangle(209, 170, 600, 351));
        Click(0); Drag(300, 250, 600, 400); Drag(320, 420, 500, 300);
        Shot(a[0]);
        Click(1); // undo second stroke
        Rectangle before = Sel; Drag(900, 100, 1000, 200); Is("outside drag can't lose marks", Sel, before);
        Click(3); Is("save button saves", saved, true); Is("saved size", got.Size, before.Size);
        Is("red mark is in picture", got.GetPixel(600 - 209, 400 - 170).ToArgb(), Color.Red.ToArgb());
        Is("undone mark is not", got.GetPixel(500 - 209, 300 - 170).R == 255 && got.GetPixel(500 - 209, 300 - 170).G == 0, false);

        Open(); Drag(500, 300, 100, 100); Is("backwards drag", Sel, Rectangle.FromLTRB(100, 100, 501, 301));
        Drag(700, 500, 900, 600); Is("new area outside", Sel, Rectangle.FromLTRB(700, 500, 901, 601));
        Key(Keys.Escape); Is("escape closes", got == null && o.IsDisposed, true);
        Open(); Drag(500, 300, 100, 100); M("OnMouseDown", 200, 200, 1, MouseButtons.Right); Is("right press waits for release", o.IsDisposed, false);
        M("OnMouseUp", 200, 200, 1, MouseButtons.Right); Is("right-click closes a drawn area", o.IsDisposed && copies == 1, true);
        Open(); M("OnMouseDown", 200, 200, 1, MouseButtons.Right); M("OnMouseUp", 200, 200, 1, MouseButtons.Right); Is("right-click closes before drawing", o.IsDisposed && copies == 0, true);
        Open(); Drag(0, 0, 1199, 699); Is("whole area", Sel, new Rectangle(0, 0, 1200, 700)); Shot(a[1]); Click(4); Is("X closes, no picture", got == null && o.IsDisposed, true);
        Open(); shift = true; M("OnMouseMove", 201, 251); Is("shift picks window", Sel, new Rectangle(100, 100, 600, 400)); shift = false;
        M("OnMouseMove", 202, 252); Is("letting go goes back", Sel, new Rectangle(120, 200, 300, 250));
        M("OnMouseWheel", 202, 252, 0, MouseButtons.None, 120); M("OnMouseMove", 500, 300); M("OnMouseMove", 203, 253); Is("wheel choice sticks to windows", Sel, new Rectangle(100, 100, 600, 400)); o.Close();
        Open(); Drag(200, 150, 699, 449); Is("copied on release", copies == 1 && o.Copied, true);
        Click(0); Drag(300, 250, 600, 400); Is("marking waits", copies, 1);
        DateTime until = DateTime.Now.AddMilliseconds(900); while (DateTime.Now < until) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
        Is("then copies the marked version", copies, 2);
        Drag(300, 200, 600, 200); Key(Keys.Escape); Is("closing copies the last change", copies, 3);
        Open(); o.CloseAfter = true; Drag(200, 150, 699, 449); Is("just copy closes at once", o.IsDisposed && got != null && !saved, true);
        Open(); Key(Keys.Escape); Is("cancel copies nothing", copies, 0);
        // Layout at real coordinates, drawn to a file but never shown
        area = new Rectangle(0, 0, 1200, 700);
        Open(false); Drag(300, 150, 899, 449); Click(0); Drag(400, 250, 700, 380); Shot(a[2]); o.Dispose();
        Open(false); Drag(0, 0, 1199, 699); Is("toolbar stays on screen", new Rectangle(0, 0, 1200, 700).Contains(Button(0)) && new Rectangle(0, 0, 1200, 700).Contains(Button(4)), true); Shot(a[1]); o.Dispose();
        using (Icon ic = Art.Make(32)) using (SettingsForm sf = new SettingsForm(new Settings(), delegate { }, delegate { return ""; }, ic))
        using (Bitmap b = new Bitmap(sf.Width, sf.Height)) { sf.Location = new Point(-9000, -9000); sf.Show(); Application.DoEvents(); sf.DrawToBitmap(b, new Rectangle(Point.Empty, sf.Size)); b.Save(a[3]); }
        Console.WriteLine(bad == 0 ? "ALL PASS" : bad + " FAILED"); return bad;
    }
}
