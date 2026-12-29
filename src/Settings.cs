using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

/// <summary>Choices kept in a small text file next to the program.</summary>
sealed class Settings
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Screen Snipe Pro";

    public Keys Snip = Keys.PrintScreen;
    public Keys Full = Keys.Control | Keys.PrintScreen;
    public string Folder = "Downloads"; // Downloads, Pictures, or a full path
    public bool CloseAfter; // finish a snip without showing the toolbar
    public bool FirstRun;

    static string FilePath { get { return Path.ChangeExtension(Application.ExecutablePath, ".ini"); } }

    public static Settings Load()
    {
        Settings s = new Settings();
        try
        {
            if (!File.Exists(FilePath)) { s.FirstRun = true; return s; }
            foreach (string line in File.ReadAllLines(FilePath))
            {
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string k = line.Substring(0, i).Trim().ToLowerInvariant(), v = line.Substring(i + 1).Trim();
                int n;
                if (k == "snip" && int.TryParse(v, out n)) s.Snip = (Keys)n;
                else if (k == "full" && int.TryParse(v, out n)) s.Full = (Keys)n;
                else if (k == "closeafter") s.CloseAfter = v == "1";
                else if (k == "folder" && v != "") s.Folder = v;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return s;
    }

    public bool Save()
    {
        try
        {
            File.WriteAllLines(FilePath, new string[] { "snip=" + (int)Snip, "full=" + (int)Full, "folder=" + Folder, "closeafter=" + (CloseAfter ? 1 : 0) });
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public string FolderPath
    {
        get
        {
            if (Folder == "Downloads") return Native.Downloads();
            if (Folder == "Pictures") return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
            return Folder;
        }
    }

    public static bool AutoStart
    {
        get
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && string.Equals(k.GetValue(RunName) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (value) k.SetValue(RunName, Command); else k.DeleteValue(RunName, false);
        }
    }
    static string Command { get { return "\"" + Application.ExecutablePath + "\" --quiet"; } }

    public static string Name(Keys k)
    {
        if (k == Keys.None) return "Not set";
        string s = "";
        if ((k & Keys.Control) != 0) s += "Ctrl + ";
        if ((k & Keys.Alt) != 0) s += "Alt + ";
        if ((k & Keys.Shift) != 0) s += "Shift + ";
        Keys c = k & Keys.KeyCode;
        if (c == Keys.PrintScreen) return s + "PrtScn";
        if (c >= Keys.D0 && c <= Keys.D9) return s + (char)c;
        return s + new KeysConverter().ConvertToString(c);
    }

    /// <summary>Keys that are safe to take over without Ctrl, Alt or Shift.</summary>
    public static bool Allowed(Keys k)
    {
        Keys c = k & Keys.KeyCode;
        return (k & (Keys.Control | Keys.Alt)) != 0 || c == Keys.PrintScreen || c == Keys.Pause || c == Keys.Scroll || (c >= Keys.F1 && c <= Keys.F24);
    }
}

/// <summary>A flat black and white button. When recording, it takes the next key press.</summary>
sealed class FlatKey : Button
{
    public bool Recording;
    public Action<Keys> Picked; // Keys.None means cancelled
    public FlatKey()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderColor = Color.White;
        FlatAppearance.MouseOverBackColor = Color.FromArgb(48, 48, 48);
        FlatAppearance.MouseDownBackColor = Color.FromArgb(80, 80, 80);
        BackColor = Color.Black; ForeColor = Color.White;
        UseVisualStyleBackColor = false;
    }
    public void Invert(bool on)
    {
        BackColor = on ? Color.White : Color.Black;
        ForeColor = on ? Color.Black : Color.White;
        FlatAppearance.MouseOverBackColor = on ? Color.White : Color.FromArgb(48, 48, 48);
    }
    public void Pick(Keys k) { Recording = false; Picked(k); }
    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        if (!Recording) return base.ProcessCmdKey(ref m, k);
        Keys c = k & Keys.KeyCode;
        if (c == Keys.Escape) Pick(Keys.None);
        else if (c != Keys.ControlKey && c != Keys.ShiftKey && c != Keys.Menu && c != Keys.LWin && c != Keys.RWin && c != Keys.PrintScreen) Pick(k);
        return true;
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        // Windows only reports Print Screen when it is released
        if (Recording && e.KeyCode == Keys.PrintScreen) Pick(e.KeyData);
        else base.OnKeyUp(e);
    }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); if (Recording) Pick(Keys.None); }
}

sealed class SettingsForm : Form
{
    readonly Settings cfg;
    readonly Action pause;
    readonly Func<string> resume; // turns hotkeys back on; returns a problem or ""
    readonly float k;
    FlatKey snip, full, down, pics, auto, edit, shut;
    Label note;

    public SettingsForm(Settings settings, Action pauseHotkeys, Func<string> resumeHotkeys, Icon icon)
    {
        cfg = settings; pause = pauseHotkeys; resume = resumeHotkeys;
        Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        k = Native.ScaleAt(Cursor.Position);
        AutoScaleMode = AutoScaleMode.None;
        Text = "Screen Snipe Pro"; Icon = icon;
        BackColor = Color.Black; ForeColor = Color.White;
        Font = new Font("Segoe UI", 14 * k, GraphicsUnit.Pixel);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = false;
        ClientSize = new Size(S(420), S(306));
        StartPosition = FormStartPosition.Manual;
        Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);

        snip = Row("Snip an area", 0, 0, 1); full = Row("Full screen", 1, 0, 1);
        edit = Row("After a snip", 2, 0, 2); shut = Row(null, 2, 1, 2);
        down = Row("Save to", 3, 0, 2); pics = Row(null, 3, 1, 2);
        auto = Row("Start with Windows", 4, 0, 1);
        edit.Text = "Show tools"; shut.Text = "Just copy";
        edit.Click += delegate { cfg.CloseAfter = false; Store(); };
        shut.Click += delegate { cfg.CloseAfter = true; Store(); };
        down.Text = "Downloads"; pics.Text = "Pictures";
        note = new Label();
        note.SetBounds(S(20), S(248), S(380), S(46));
        note.ForeColor = Color.FromArgb(190, 190, 190);
        Controls.Add(note);

        Record(snip, true); Record(full, false);
        down.Click += delegate { cfg.Folder = "Downloads"; Store(); };
        pics.Click += delegate { cfg.Folder = "Pictures"; Store(); };
        auto.Click += delegate
        {
            try { Settings.AutoStart = !Settings.AutoStart; Show2(""); }
            catch (Exception) { Show2("Windows didn't allow that change."); }
        };
        Show2(resume());
    }

    int S(float v) { return (int)Math.Round(v * k); }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;
        Native.DwmSetWindowAttribute(Handle, 20, ref on, 4); // dark title bar
    }

    FlatKey Row(string label, int row, int col, int cols)
    {
        int y = S(20 + row * 44), w = S(200) / cols;
        if (label != null)
        {
            Label l = new Label();
            l.Text = label; l.TextAlign = ContentAlignment.MiddleLeft;
            l.SetBounds(S(20), y, S(170), S(32));
            Controls.Add(l);
        }
        FlatKey b = new FlatKey();
        b.SetBounds(S(200) + col * w, y, w, S(32));
        Controls.Add(b);
        return b;
    }

    void Record(FlatKey b, bool isSnip)
    {
        b.Click += delegate
        {
            pause();
            b.Recording = true;
            b.Text = "Press keys\u2026"; b.Invert(true);
            note.Text = "Press the keys you want. Esc cancels.";
        };
        b.Picked = delegate(Keys key)
        {
            string msg = "";
            Keys other = isSnip ? cfg.Full : cfg.Snip;
            if (key != Keys.None)
            {
                if (!Settings.Allowed(key)) msg = "Add Ctrl or Alt, or use PrtScn or an F key.";
                else if (key == other) msg = "That key is already used for the other shot.";
                else { if (isSnip) cfg.Snip = key; else cfg.Full = key; if (!cfg.Save()) msg = "Couldn't save settings next to the app."; }
            }
            string problem = resume();
            Show2(msg != "" ? msg : problem);
        };
    }

    public void TakePrintKey(Keys key) { if (snip.Recording) snip.Pick(key); else if (full.Recording) full.Pick(key); }

    void Store() { Show2(cfg.Save() ? "" : "Couldn't save settings next to the app."); }

    void Show2(string message)
    {
        snip.Text = Settings.Name(cfg.Snip); full.Text = Settings.Name(cfg.Full);
        snip.Invert(false); full.Invert(false);
        edit.Invert(!cfg.CloseAfter); shut.Invert(cfg.CloseAfter);
        down.Invert(cfg.Folder == "Downloads"); pics.Invert(cfg.Folder == "Pictures");
        bool on = Settings.AutoStart;
        auto.Text = on ? "On" : "Off"; auto.Invert(on);
        note.Text = message != "" ? message : "Every shot is copied to the clipboard. Closing this window keeps the app in the tray.";
    }
}
