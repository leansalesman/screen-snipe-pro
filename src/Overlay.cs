using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

/// <summary>The frozen screen you pick an area on, adjust, and mark up.</summary>
sealed class Overlay : Form
{
    enum Mode { Pick, Pressed, Dragging, Ready, Moving, Resizing, Drawing }
    enum Cmd { None, Marker, Undo, Copy, Save, Close }
    [Flags] enum Edge { None = 0, L = 1, T = 2, R = 4, B = 8 }

    sealed class Stroke { public List<Point> Pts = new List<Point>(); public float Width; }
    sealed class Item { public Cmd Cmd; public string Text; public Rectangle Box; }

    static readonly Color Red = Color.FromArgb(255, 0, 0);

    /// <summary>Called with the finished picture; the flag is true when it should also be saved.</summary>
    public Action<Bitmap, bool> Done;
    /// <summary>Puts a picture on the clipboard; returns false if that failed.</summary>
    public Func<Bitmap, bool> CopyNow = delegate { return false; };
    /// <summary>Finish as soon as an area is chosen, with no toolbar.</summary>
    public bool CloseAfter;
    /// <summary>True when the clipboard already holds the picture as it stands.</summary>
    public bool Copied;
    /// <summary>True once an area was picked and a copy was attempted.</summary>
    public bool Tried;
    /// <summary>True when closing by Done or Save, which report for themselves.</summary>
    public bool Finished;
    readonly Timer later = new Timer();

    readonly Native.Surface shot, dim, back;
    readonly Rectangle area;
    readonly List<Native.Target> targets;
    readonly Sections sections;
    readonly List<Stroke> strokes = new List<Stroke>();
    readonly List<Item> items = new List<Item>();
    Font font;
    float scale = 1f, fontScale = 0f, penSize = 4f;
    Mode mode = Mode.Pick;
    Rectangle sel, startSel, bar, tag, lastDamage;
    Point start, mouse;
    Edge edge;
    bool marker, rightDown;
    enum Kind { Section, Panel, Window, Screen }
    struct Pick { public Rectangle Box; public Kind Kind; }
    Kind level = Kind.Section; // Window or Screen once the wheel reaches them, so it stays there
    int step;                  // wheel steps away from the automatic choice
    Kind kind;
    Cmd hot = Cmd.None, down = Cmd.None;

    public Overlay(Native.Surface screenshot, Rectangle screenArea, List<Native.Target> windows)
    {
        shot = screenshot; area = screenArea; targets = windows;
        dim = new Native.Surface(area.Width, area.Height);
        back = new Native.Surface(area.Width, area.Height);
        Rectangle all = new Rectangle(0, 0, area.Width, area.Height);
        Native.GdiFlush();
        sections = new Sections(shot.Bits, shot.Width, shot.Height);
        Native.Copy(dim.Dc, all, shot.Dc, 0, 0);
        using (Graphics g = Graphics.FromHdc(dim.Dc))
        using (Brush b = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillRectangle(b, all);

        Text = "Screen Snipe Pro";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        Bounds = area;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);

        later.Interval = 350;
        later.Tick += delegate { CopyPending(); };
        Add(Cmd.Marker, "Marker"); Add(Cmd.Undo, "Undo"); Add(Cmd.Copy, "Done"); Add(Cmd.Save, "Save PNG"); Add(Cmd.Close, "\u2715");
        mouse = new Point(Cursor.Position.X - area.X, Cursor.Position.Y - area.Y);
        Hover();
    }

    void Add(Cmd c, string t) { Item i = new Item(); i.Cmd = c; i.Text = t; items.Add(i); }

    protected override CreateParams CreateParams
    {
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80; return p; } // keep out of Alt+Tab
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x02E0) return; // spanning monitors with different scaling: keep our size
        base.WndProc(ref m);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Native.SetForegroundWindow(Handle);
        Activate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            later.Dispose();
            shot.Dispose(); dim.Dispose(); back.Dispose();
            if (font != null) font.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---- choosing ---------------------------------------------------------

    int S(float v) { return (int)Math.Round(v * scale); }
    Point ToScreen(Point p) { return new Point(p.X + area.X, p.Y + area.Y); }
    Rectangle Local(Rectangle r) { r.Offset(-area.X, -area.Y); return Rectangle.Intersect(r, new Rectangle(0, 0, area.Width, area.Height)); }
    Rectangle ScreenOf(Point local) { return Local(Screen.FromPoint(ToScreen(local)).Bounds); }

    /// <summary>Everything under the mouse that could be snipped, smallest first.</summary>
    List<Pick> Picks(out int auto)
    {
        List<Pick> picks = new List<Pick>();
        Point p = ToScreen(mouse);
        float s = Native.ScaleAt(p);
        foreach (Native.Target t in targets)
        {
            if (!t.Bounds.Contains(p)) continue;
            List<Rectangle> panels = new List<Rectangle>();
            foreach (Rectangle r in t.Panels) if (r.Contains(p)) panels.Add(Local(r));
            panels.Sort(delegate(Rectangle a, Rectangle b) { return ((long)a.Width * a.Height).CompareTo((long)b.Width * b.Height); });
            Rectangle window = Local(t.Bounds);
            List<Rectangle> found = sections.At(panels.Count > 0 ? panels[0] : window, mouse, s);
            for (int i = found.Count - 1; i >= 0; i--) Offer(picks, found[i], Kind.Section);
            foreach (Rectangle r in panels) Offer(picks, r, Kind.Panel);
            Offer(picks, window, Kind.Window);
            break;
        }
        Offer(picks, ScreenOf(mouse), Kind.Screen);
        // Start on something worth snipping, not a single word
        auto = 0;
        while (auto < picks.Count - 1 && picks[auto].Kind == Kind.Section && (picks[auto].Box.Width < 120 * s || picks[auto].Box.Height < 48 * s)) auto++;
        return picks;
    }

    static void Offer(List<Pick> picks, Rectangle r, Kind k)
    {
        if (picks.Count > 0)
        {
            // Skip steps too small to notice, keeping the larger one
            Rectangle q = picks[picks.Count - 1].Box;
            if (Math.Abs(q.Left - r.Left) + Math.Abs(q.Top - r.Top) + Math.Abs(q.Right - r.Right) + Math.Abs(q.Bottom - r.Bottom) < 24) picks.RemoveAt(picks.Count - 1);
        }
        Pick n; n.Box = r; n.Kind = k;
        picks.Add(n);
    }

    static int IndexOf(List<Pick> picks, Kind k)
    {
        for (int i = 0; i < picks.Count; i++) if (picks[i].Kind >= k) return i;
        return picks.Count - 1;
    }

    /// <summary>Highlights a section, or its window with Shift held or after scrolling up to it.</summary>
    void Hover(int wheel = 0)
    {
        int auto;
        List<Pick> picks = Picks(out auto);
        int i = level != Kind.Section ? IndexOf(picks, level) : Math.Max(0, Math.Min(IndexOf(picks, Kind.Window), auto + step));
        if (wheel != 0)
        {
            i = Math.Max(0, Math.Min(picks.Count - 1, i + wheel));
            level = picks[i].Kind >= Kind.Window ? picks[i].Kind : Kind.Section;
            step = level == Kind.Section ? i - auto : 0;
        }
        else if (WindowKey()) i = IndexOf(picks, Kind.Window);
        sel = picks[i].Box;
        kind = picks[i].Kind;
    }

    /// <summary>Shift picks the whole window. Replaced in tests.</summary>
    public Func<bool> WindowKey = delegate { return (ModifierKeys & Keys.Shift) != 0; };

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); ShiftChanged(e); }
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); ShiftChanged(e); }
    void ShiftChanged(KeyEventArgs e) { if (e.KeyCode == Keys.ShiftKey && mode == Mode.Pick) { Hover(); Refresh2(); } }
    Rectangle Between(Point a, Point b)
    {
        return Rectangle.Intersect(new Rectangle(0, 0, area.Width, area.Height),
            Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1));
    }

    Edge EdgeAt(Point p)
    {
        int d = Math.Max(6, S(7));
        if (marker && sel.Contains(p)) return Edge.None;
        if (!Rectangle.Inflate(sel, d, d).Contains(p)) return Edge.None;
        // Small areas keep a middle you can grab to move
        int dx = Math.Min(d, sel.Width / 4), dy = Math.Min(d, sel.Height / 4);
        Edge e = Edge.None;
        if (p.X < sel.Left + dx) e |= Edge.L; else if (p.X >= sel.Right - dx) e |= Edge.R;
        if (p.Y < sel.Top + dy) e |= Edge.T; else if (p.Y >= sel.Bottom - dy) e |= Edge.B;
        return e;
    }

    Cmd CmdAt(Point p)
    {
        if (mode == Mode.Ready) foreach (Item i in items) if (i.Box.Contains(p)) return i.Cmd;
        return Cmd.None;
    }

    // ---- mouse ------------------------------------------------------------

    protected override void OnMouseDown(MouseEventArgs e)
    {
        mouse = e.Location;
        if (e.Button == MouseButtons.Right) { rightDown = true; return; }
        if (e.Button != MouseButtons.Left) return;
        start = e.Location;
        if (mode == Mode.Pick) { mode = Mode.Pressed; return; }
        if (mode != Mode.Ready) return;

        down = CmdAt(e.Location);
        if (down != Cmd.None || bar.Contains(e.Location)) return;
        startSel = sel;
        edge = EdgeAt(e.Location);
        if (edge != Edge.None) mode = Mode.Resizing;
        else if (sel.Contains(e.Location))
        {
            if (marker)
            {
                Stroke s = new Stroke();
                s.Width = penSize * scale;
                s.Pts.Add(e.Location);
                strokes.Add(s);
                mode = Mode.Drawing;
            }
            else if (e.Clicks == 2) { Finish(false); return; }
            else mode = Mode.Moving;
        }
        else if (strokes.Count == 0) { marker = false; level = Kind.Section; step = 0; mode = Mode.Pressed; }
        Refresh2();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (e.Location == mouse && mode != Mode.Pick) return;
        mouse = e.Location;
        int dx = mouse.X - start.X, dy = mouse.Y - start.Y;
        switch (mode)
        {
            case Mode.Pick:
                Rectangle was = sel;
                Hover();
                if (was == sel) return;
                break;
            case Mode.Pressed:
                if (Math.Abs(dx) < 4 && Math.Abs(dy) < 4) return;
                mode = Mode.Dragging;
                sel = Between(start, mouse);
                break;
            case Mode.Dragging:
                sel = Between(start, mouse);
                break;
            case Mode.Moving:
                sel.X = Math.Max(0, Math.Min(area.Width - sel.Width, startSel.X + dx));
                sel.Y = Math.Max(0, Math.Min(area.Height - sel.Height, startSel.Y + dy));
                break;
            case Mode.Resizing:
                sel = Stretch(startSel, edge, dx, dy);
                break;
            case Mode.Drawing:
                List<Point> pts = strokes[strokes.Count - 1].Pts;
                if ((ModifierKeys & Keys.Shift) != 0) // straight line
                {
                    pts.RemoveRange(1, pts.Count - 1);
                }
                pts.Add(mouse);
                break;
            case Mode.Ready:
                Cmd h = CmdAt(mouse);
                SetCursor();
                if (h == hot) return;
                hot = h;
                break;
        }
        Refresh2();
    }

    Rectangle Stretch(Rectangle r, Edge e, int dx, int dy)
    {
        int l = r.Left, t = r.Top, rt = r.Right, b = r.Bottom;
        if ((e & Edge.L) != 0) l += dx;
        if ((e & Edge.R) != 0) rt += dx;
        if ((e & Edge.T) != 0) t += dy;
        if ((e & Edge.B) != 0) b += dy;
        Rectangle n = Rectangle.FromLTRB(Math.Min(l, rt), Math.Min(t, b), Math.Max(l, rt), Math.Max(t, b));
        n = Rectangle.Intersect(n, new Rectangle(0, 0, area.Width, area.Height));
        if (n.Width < 2) n.Width = 2;
        if (n.Height < 2) n.Height = 2;
        n.X = Math.Min(n.X, area.Width - n.Width);
        n.Y = Math.Min(n.Y, area.Height - n.Height);
        return n;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        // Right-click puts everything away. Waiting for the release keeps the click from reaching the window below.
        if (e.Button == MouseButtons.Right && rightDown) { Close(); return; }
        if (e.Button != MouseButtons.Left) return;
        mouse = e.Location;
        if (mode == Mode.Pressed)
        {
            // A plain click takes whatever is highlighted
            Hover();
            mode = Mode.Ready;
            Chosen();
            if (IsDisposed || !Visible) return;
        }
        else if (mode == Mode.Ready)
        {
            Cmd c = down; down = Cmd.None;
            if (c != Cmd.None && c == CmdAt(e.Location)) { Run(c); if (IsDisposed || !Visible) return; }
        }
        else if (mode == Mode.Dragging) { mode = Mode.Ready; Chosen(); if (IsDisposed || !Visible) return; }
        else if (mode != Mode.Pick) { mode = Mode.Ready; Changed(); }
        SetCursor();
        Refresh2();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int d = e.Delta > 0 ? 1 : -1;
        if (mode == Mode.Pick) { Hover(d); Refresh2(); }
        else if (marker) { penSize = Math.Max(2, Math.Min(24, penSize + d)); Refresh2(); }
    }

    void SetCursor()
    {
        Cursor c = Cursors.Cross;
        if (mode == Mode.Ready)
        {
            Edge e = EdgeAt(mouse);
            if (bar.Contains(mouse)) c = Cursors.Default;
            else if (e == Edge.L || e == Edge.R) c = Cursors.SizeWE;
            else if (e == Edge.T || e == Edge.B) c = Cursors.SizeNS;
            else if (e == (Edge.L | Edge.T) || e == (Edge.R | Edge.B)) c = Cursors.SizeNWSE;
            else if (e != Edge.None) c = Cursors.SizeNESW;
            else if (!marker && sel.Contains(mouse)) c = Cursors.SizeAll;
        }
        if (Cursor != c) Cursor = c;
    }

    // ---- keys and commands --------------------------------------------------

    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        bool ready = mode == Mode.Ready;
        switch (k)
        {
            case Keys.Escape: Close(); return true;
            case Keys.Enter:
            case Keys.Control | Keys.C: if (ready) Finish(false); return true;
            case Keys.S:
            case Keys.Control | Keys.S: if (ready) Finish(true); return true;
            case Keys.M: if (ready) Run(Cmd.Marker); return true;
            case Keys.Control | Keys.Z: if (ready) Run(Cmd.Undo); return true;
        }
        Keys key = k & Keys.KeyCode;
        int dx = key == Keys.Left ? -1 : key == Keys.Right ? 1 : 0, dy = key == Keys.Up ? -1 : key == Keys.Down ? 1 : 0;
        if (ready && (dx != 0 || dy != 0))
        {
            if ((k & Keys.Shift) != 0) sel = Stretch(sel, Edge.R | Edge.B, dx, dy);
            else
            {
                sel.X = Math.Max(0, Math.Min(area.Width - sel.Width, sel.X + dx));
                sel.Y = Math.Max(0, Math.Min(area.Height - sel.Height, sel.Y + dy));
            }
            Changed();
            Refresh2();
            return true;
        }
        return base.ProcessCmdKey(ref m, k);
    }

    void Run(Cmd c)
    {
        if (c == Cmd.Marker) marker = !marker;
        else if (c == Cmd.Undo) { if (strokes.Count > 0) { strokes.RemoveAt(strokes.Count - 1); Changed(); } }
        else if (c == Cmd.Copy) { Finish(false); return; }
        else if (c == Cmd.Save) { Finish(true); return; }
        else if (c == Cmd.Close) { Close(); return; }
        SetCursor();
        Refresh2();
    }

    /// <summary>A new area was picked: copy it straight away.</summary>
    void Chosen()
    {
        if (CloseAfter) { Finish(false); return; }
        Refresh2(); // show the result first, then copy
        Changed();
        CopyPending();
    }

    /// <summary>The picture changed. Waits for a pause, so a run of edits is copied once.</summary>
    void Changed() { Copied = false; later.Stop(); later.Start(); }

    void CopyPending()
    {
        if (!later.Enabled || mode != Mode.Ready) return;
        later.Stop();
        using (Bitmap b = Render2()) Copied = CopyNow(b);
        Tried = true;
        if (Visible) Refresh2();
    }

    protected override void OnFormClosing(FormClosingEventArgs e) { CopyPending(); base.OnFormClosing(e); }

    Bitmap Render2()
    {
        Bitmap b = new Bitmap(sel.Width, sel.Height, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(b))
        {
            IntPtr dc = g.GetHdc();
            Native.Copy(dc, new Rectangle(0, 0, sel.Width, sel.Height), shot.Dc, sel.X, sel.Y);
            g.ReleaseHdc(dc);
            g.TranslateTransform(-sel.X, -sel.Y);
            DrawStrokes(g);
        }
        return b;
    }

    void Finish(bool save)
    {
        later.Stop();
        Finished = true;
        Bitmap b = Render2();
        Hide();
        Action<Bitmap, bool> done = Done;
        Close();
        if (done != null) done(b, save); else b.Dispose();
    }

    // ---- drawing ------------------------------------------------------------

    void Layout2()
    {
        if (sel.Width < 1 || sel.Height < 1) return;
        Point anchor = new Point(Math.Max(0, sel.Right - 1), Math.Max(0, sel.Bottom - 1));
        scale = Native.ScaleAt(ToScreen(anchor));
        if (font == null || fontScale != scale)
        {
            if (font != null) font.Dispose();
            font = new Font("Segoe UI", 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            fontScale = scale;
        }
        Rectangle scr = ScreenOf(anchor);
        int h = S(34), gap = S(8), w = 0;
        foreach (Item i in items) { i.Box.Width = i.Cmd == Cmd.Marker ? S(86) : i.Cmd == Cmd.Save ? S(80) : i.Cmd == Cmd.Close ? S(36) : S(56); w += i.Box.Width; }
        int y = sel.Bottom + gap;
        if (y + h > scr.Bottom) y = sel.Top - gap - h;
        if (y < scr.Top) y = Math.Min(sel.Bottom, scr.Bottom) - gap - h; // no room outside
        int x = Math.Max(scr.Left + gap, Math.Min(scr.Right - gap, sel.Right) - w);
        bar = new Rectangle(x, y, w, h);
        foreach (Item i in items) { i.Box = new Rectangle(x, y, i.Box.Width, h); x += i.Box.Width; }

        int tw = S(mode == Mode.Pick || Copied ? 160 : 96), th = S(22), ty = sel.Top - th - S(6);
        Rectangle top = ScreenOf(sel.Location);
        if (ty < top.Top) ty = sel.Top + S(6);
        tag = new Rectangle(Math.Min(sel.Left, top.Right - tw), ty, tw, th);
        if (mode == Mode.Ready && tag.IntersectsWith(bar)) tag.X = Math.Max(top.Left, bar.Left - tw - gap);
    }

    /// <summary>Repaints only what changed.</summary>
    void Refresh2()
    {
        Layout2();
        Rectangle now = Rectangle.Union(Rectangle.Inflate(sel, S(12), S(12)), tag);
        if (mode == Mode.Ready) now = Rectangle.Union(now, bar);
        now.Inflate(2, 2);
        Invalidate(lastDamage.IsEmpty ? ClientRectangle : Rectangle.Union(now, lastDamage));
        lastDamage = now;
        Update();
    }

    void DrawStrokes(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (Stroke s in strokes)
            using (Pen p = new Pen(Red, s.Width))
            using (Brush b = new SolidBrush(Red))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                if (s.Pts.Count == 1) g.FillEllipse(b, s.Pts[0].X - s.Width / 2, s.Pts[0].Y - s.Width / 2, s.Width, s.Width);
                else if (s.Pts.Count == 2) g.DrawLine(p, s.Pts[0], s.Pts[1]);
                else g.DrawCurve(p, s.Pts.ToArray(), 0.4f);
            }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (font == null) Layout2();
        Rectangle clip = e.ClipRectangle;
        Native.Copy(back.Dc, clip, dim.Dc, clip.X, clip.Y);
        Rectangle lit = Rectangle.Intersect(clip, sel);
        if (!lit.IsEmpty) Native.Copy(back.Dc, lit, shot.Dc, lit.X, lit.Y);

        using (Graphics g = Graphics.FromHdc(back.Dc))
        {
            g.SetClip(Rectangle.Intersect(clip, sel));
            DrawStrokes(g);
            g.SetClip(clip);
            DrawChrome(g);
        }
        IntPtr dc = e.Graphics.GetHdc();
        Native.Copy(dc, clip, back.Dc, clip.X, clip.Y);
        e.Graphics.ReleaseHdc(dc);
    }

    void DrawChrome(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.None;
        // White line with a black one outside it, so it shows on any background
        using (Pen w = new Pen(Color.White)) using (Pen k = new Pen(Color.Black))
        {
            g.DrawRectangle(w, sel.X - 1, sel.Y - 1, sel.Width + 1, sel.Height + 1);
            g.DrawRectangle(k, sel.X - 2, sel.Y - 2, sel.Width + 3, sel.Height + 3);
        }
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using (StringFormat mid = new StringFormat(StringFormatFlags.NoWrap))
        {
            mid.Alignment = mid.LineAlignment = StringAlignment.Center;
            g.FillRectangle(Brushes.Black, tag);
            g.DrawString((mode == Mode.Pick ? kind + "   " : "") + sel.Width + " \u00D7 " + sel.Height + (mode == Mode.Ready && Copied ? "   Copied" : ""), font, Brushes.White, tag, mid);
            if (mode != Mode.Ready) return;

            int d = S(4);
            int[] xs = { sel.Left, sel.Left + sel.Width / 2, sel.Right }, ys = { sel.Top, sel.Top + sel.Height / 2, sel.Bottom };
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++)
            {
                if (i == 1 && j == 1) continue;
                Rectangle q = new Rectangle(xs[i] - d, ys[j] - d, d * 2, d * 2);
                g.FillRectangle(Brushes.White, q);
                g.DrawRectangle(Pens.Black, q);
            }

            g.FillRectangle(Brushes.Black, bar);
            foreach (Item i in items)
            {
                bool on = i.Cmd == Cmd.Marker && marker, off = i.Cmd == Cmd.Undo && strokes.Count == 0;
                if (on) g.FillRectangle(Brushes.White, i.Box);
                else if (hot == i.Cmd && !off) using (Brush b = new SolidBrush(Color.FromArgb(56, 56, 56))) g.FillRectangle(b, i.Box);
                Rectangle t = i.Box;
                if (i.Cmd == Cmd.Marker)
                {
                    float r = Math.Max(4, Math.Min(18, penSize * 1.5f + 3)) * scale;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (Brush b = new SolidBrush(Red)) g.FillEllipse(b, t.X + S(16) - r / 2, t.Y + t.Height / 2f - r / 2, r, r);
                    g.SmoothingMode = SmoothingMode.None;
                    t.X += S(24); t.Width -= S(26);
                }
                g.DrawString(i.Text, font, on ? Brushes.Black : off ? Brushes.Gray : Brushes.White, t, mid);
            }
            g.DrawRectangle(Pens.White, bar.X, bar.Y, bar.Width - 1, bar.Height - 1);
        }
    }
}
