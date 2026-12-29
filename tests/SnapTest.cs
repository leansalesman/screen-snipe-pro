// Shows what smart snap picks at chosen points of a picture: SnapTest in.png out.png x,y x,y ...
using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing;
static class SnapTest
{
    static void Main(string[] a)
    {
        using (Bitmap b = new Bitmap(a[0])) using (Native.Surface s = new Native.Surface(b.Width, b.Height))
        {
            using (Graphics g = Graphics.FromHdc(s.Dc)) g.DrawImage(b, 0, 0, b.Width, b.Height);
            Native.GdiFlush();
            Sections f = new Sections(s.Bits, b.Width, b.Height);
            using (Graphics g = Graphics.FromImage(b)) using (Font n = new Font("Segoe UI", 16, FontStyle.Bold))
            for (int i = 2; i < a.Length; i++)
            {
                string[] q = a[i].Split(','); Point p = new Point(int.Parse(q[0]), int.Parse(q[1]));
                Stopwatch w = Stopwatch.StartNew();
                List<Rectangle> r = f.At(new Rectangle(0, 0, b.Width, b.Height), p, 1f);
                long ms = w.ElapsedMilliseconds;
                r.Reverse();
                Rectangle pick = r.Find(delegate(Rectangle z) { return z.Width >= 160 && z.Height >= 48; });
                Console.WriteLine((i - 1) + " @" + p + " " + ms + "ms pick " + pick + " of " + r.Count + ": " + string.Join(" ", r.ConvertAll<string>(delegate(Rectangle z) { return z.Width + "x" + z.Height; }).ToArray()));
                using (Pen k = new Pen(Color.Red, 3)) { if (!pick.IsEmpty) g.DrawRectangle(k, pick); }
                g.FillEllipse(Brushes.Red, p.X - 5, p.Y - 5, 10, 10); g.DrawString((i - 1).ToString(), n, Brushes.Magenta, p.X + 5, p.Y - 14);
            }
            b.Save(a[1]);
        }
    }
}
