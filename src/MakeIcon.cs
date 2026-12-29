// Build step: writes the program icon from the same drawing the tray uses.
using System.Drawing; using System.Drawing.Imaging; using System.IO;
static class MakeIcon
{
    static void Main(string[] a)
    {
        int[] sizes = { 16, 20, 24, 32, 48, 64, 256 };
        if (a.Length > 1) using (Bitmap b = Art.Draw(512)) b.Save(a[1], ImageFormat.Png);
        using (BinaryWriter w = new BinaryWriter(File.Create(a[0])))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            byte[][] data = new byte[sizes.Length][];
            int at = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap b = Art.Draw(sizes[i])) using (MemoryStream m = new MemoryStream()) { b.Save(m, ImageFormat.Png); data[i] = m.ToArray(); }
                w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); w.Write((short)0); w.Write((short)1); w.Write((short)32);
                w.Write(data[i].Length); w.Write(at); at += data[i].Length;
            }
            foreach (byte[] d in data) w.Write(d);
        }
    }
}
