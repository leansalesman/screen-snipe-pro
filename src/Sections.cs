using System;
using System.Collections.Generic;
using System.Drawing;

/// <summary>
/// Finds sections by looking at the frozen picture, so it works in any browser or app.
/// It cuts an area along its empty gaps (or full-length dividing edges), then cuts each piece again.
/// </summary>
sealed unsafe class Sections
{
    const int Tol = 4; // how different two colors may be and still count as the same

    sealed class Node { public Rectangle Core, Show; public List<Node> Kids; }

    readonly int* px;
    readonly int stride;
    readonly Rectangle all;
    readonly Dictionary<Rectangle, Node> roots = new Dictionary<Rectangle, Node>();

    public Sections(IntPtr pixels, int width, int height) { px = (int*)pixels; stride = width; all = new Rectangle(0, 0, width, height); }

    /// <summary>The nested sections of an area under a point, largest first.</summary>
    public List<Rectangle> At(Rectangle area, Point p, float scale)
    {
        List<Rectangle> found = new List<Rectangle>();
        area.Intersect(all);
        if (area.Width < 40 || area.Height < 40) return found;
        Node n;
        if (!roots.TryGetValue(area, out n)) { n = new Node(); n.Core = n.Show = area; roots[area] = n; }
        for (int depth = 0; depth < 16; depth++)
        {
            if (n.Kids == null) n.Kids = Split(n.Core, scale);
            Node next = null;
            foreach (Node k in n.Kids) if (k.Show.Contains(p)) { next = k; break; }
            if (next == null) break;
            n = next;
            found.Add(n.Show);
        }
        return found;
    }

    static bool Same(int a, int b)
    {
        int r = ((a >> 16) & 255) - ((b >> 16) & 255), g = ((a >> 8) & 255) - ((b >> 8) & 255), c = (a & 255) - (b & 255);
        return r <= Tol && r >= -Tol && g <= Tol && g >= -Tol && c <= Tol && c >= -Tol;
    }

    /// <summary>The single color of a row or column, or -1 when it has more than one.</summary>
    int Flat(Rectangle r, int i, bool row)
    {
        int* q = row ? px + (long)i * stride + r.Left : px + (long)r.Top * stride + i;
        int n = row ? r.Width : r.Height, step = row ? 1 : stride, first = *q & 0xFFFFFF;
        for (int k = 1; k < n; k++) { q += step; if (!Same(*q, first)) return -1; }
        return first;
    }

    List<Node> Split(Rectangle r, float s)
    {
        List<Node> kids = Cut(r, s);
        // A scroll bar or a border can hide the gaps, so look again just inside them
        if (kids.Count == 0) { Rectangle q = r; q.Width -= (int)(20 * s); kids = Cut(q, s); }
        if (kids.Count == 0) kids = Cut(Rectangle.Inflate(r, -(int)(4 * s), -(int)(4 * s)), s);
        if (kids.Count == 0) kids = Edges(r, s);
        return kids;
    }

    /// <summary>Cuts along empty gaps, using whichever direction has the wider ones.</summary>
    List<Node> Cut(Rectangle r, float s)
    {
        if (r.Width < 40 * s || r.Height < 30 * s) return new List<Node>();
        int gapR, gapC;
        List<Node> rows = Along(r, true, s, out gapR), cols = Along(r, false, s, out gapC);
        if (rows.Count == 0) return cols;
        if (cols.Count == 0) return rows;
        return gapR >= gapC ? rows : cols;
    }

    List<Node> Along(Rectangle r, bool row, float s, out int widest)
    {
        List<Node> kids = new List<Node>();
        widest = 0;
        int from = row ? r.Top : r.Left, n = row ? r.Height : r.Width;
        int[] c = new int[n];
        Dictionary<int, int> tally = new Dictionary<int, int>();
        int bg = -1, most = 0;
        for (int i = 0; i < n; i++)
        {
            c[i] = Flat(r, from + i, row);
            if (c[i] < 0) continue;
            int t; tally.TryGetValue(c[i], out t); tally[c[i]] = ++t;
            if (t > most) { most = t; bg = c[i]; }
        }
        if (bg < 0) return kids;

        // Follow the background outward from where it is most common, so slow gradients still count as empty
        bool[] blank = new bool[n];
        int seed = Array.IndexOf(c, bg), near = bg;
        for (int i = seed; i < n; i++) if (c[i] >= 0 && (Same(c[i], near) || Same(c[i], bg))) { blank[i] = true; near = c[i]; }
        near = bg;
        for (int i = seed; i >= 0; i--) if (c[i] >= 0 && (Same(c[i], near) || Same(c[i], bg))) { blank[i] = true; near = c[i]; }

        // Pieces of content and the empty runs between them
        List<int> starts = new List<int>(), ends = new List<int>();
        int at = -1;
        for (int i = 0; i <= n; i++)
        {
            bool empty = i == n || blank[i];
            if (!empty && at < 0) at = i;
            if (empty && at >= 0) { starts.Add(at); ends.Add(i); at = -1; }
        }
        if (starts.Count == 0) return kids;
        for (int i = 1; i < starts.Count; i++) widest = Math.Max(widest, starts[i] - ends[i - 1]);
        int min = Math.Max((int)((row ? 10 : 7) * s), widest / 2);

        int a = starts[0];
        for (int i = 0; i < starts.Count; i++)
        {
            if (i + 1 < starts.Count && starts[i + 1] - ends[i] < min) continue;
            Rectangle k = row ? Rectangle.FromLTRB(r.Left, from + a, r.Right, from + ends[i]) : Rectangle.FromLTRB(from + a, r.Top, from + ends[i], r.Bottom);
            int around = a > 0 ? c[a - 1] : ends[i] < n ? c[ends[i]] : bg;
            k = Trim(k, !row, around);
            if (k.Width >= 12 && k.Height >= 8) kids.Add(Make(k, r, around, s));
            if (i + 1 < starts.Count) a = starts[i + 1];
        }
        // One piece the same size as before is no progress
        if (kids.Count == 1 && kids[0].Core.Width > r.Width - 6 && kids[0].Core.Height > r.Height - 6) kids.Clear();
        return kids;
    }

    Rectangle Trim(Rectangle r, bool row, int bg)
    {
        int a = row ? r.Top : r.Left, b = row ? r.Bottom : r.Right, c;
        while (b - a > 1 && (c = Flat(r, a, row)) >= 0 && Same(c, bg)) a++;
        while (b - a > 1 && (c = Flat(r, b - 1, row)) >= 0 && Same(c, bg)) b--;
        return row ? Rectangle.FromLTRB(r.Left, a, r.Right, b) : Rectangle.FromLTRB(a, r.Top, b, r.Bottom);
    }

    /// <summary>Boxes keep their exact edge. Loose text and pictures get a little breathing room.</summary>
    Node Make(Rectangle k, Rectangle within, int bg, float s)
    {
        Node n = new Node();
        n.Core = n.Show = k;
        Rectangle mid = new Rectangle(k.Left + k.Width / 5, k.Top, Math.Max(1, k.Width * 3 / 5), k.Height);
        int t = Flat(mid, k.Top, true), b = Flat(mid, k.Bottom - 1, true);
        if (t < 0 || b < 0 || Same(t, bg) || Same(b, bg))
        {
            int pad = (int)(6 * s);
            n.Show = Rectangle.Intersect(Rectangle.Inflate(k, pad, pad), within);
        }
        return n;
    }

    /// <summary>Cuts along edges that run nearly the whole way across, such as a header or side bar.</summary>
    List<Node> Edges(Rectangle r, float s)
    {
        List<Node> kids = new List<Node>();
        int min = (int)(28 * s);
        if (r.Width < min * 2 || r.Height < min * 2) return kids;
        int[] down = new int[r.Width], across = new int[r.Height];
        for (int y = r.Top; y < r.Bottom; y++)
        {
            int* q = px + (long)y * stride;
            int count = 0;
            for (int x = r.Left; x < r.Right; x++)
            {
                if (y > r.Top && !Same(q[x], q[x - stride])) count++;
                if (x > r.Left && !Same(q[x], q[x - 1])) down[x - r.Left]++;
            }
            across[y - r.Top] = count;
        }
        List<int> h = Lines(across, r.Width, min), v = Lines(down, r.Height, min);
        bool row = h.Count > 0;
        List<int> cuts = row ? h : v;
        if (cuts.Count == 0) return kids;
        cuts.Insert(0, 0); cuts.Add(row ? r.Height : r.Width);
        for (int i = 1; i < cuts.Count; i++)
        {
            Node n = new Node();
            n.Core = n.Show = row ? new Rectangle(r.X, r.Y + cuts[i - 1], r.Width, cuts[i] - cuts[i - 1]) : new Rectangle(r.X + cuts[i - 1], r.Y, cuts[i] - cuts[i - 1], r.Height);
            kids.Add(n);
        }
        return kids;
    }

    static List<int> Lines(int[] changed, int length, int min)
    {
        List<int> cuts = new List<int>();
        int last = 0;
        for (int i = min; i <= changed.Length - min; i++)
            if (changed[i] >= length * 0.85 && i - last >= min) { cuts.Add(i); last = i; }
        return cuts;
    }
}
