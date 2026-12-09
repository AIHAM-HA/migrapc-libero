// Genera resources\MigraPC.ico (frecce tra due PC). Uso: MakeIcon.exe <file.ico>
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcon
{
    static byte[] Png(int size)
    {
        using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float s = size;
            RectangleF bg = new RectangleF(s * 0.03f, s * 0.03f, s * 0.94f, s * 0.94f);
            using (GraphicsPath path = Rounded(bg, s * 0.2f))
            using (LinearGradientBrush br = new LinearGradientBrush(bg, Color.FromArgb(40, 130, 235), Color.FromArgb(20, 70, 170), 90f))
                g.FillPath(br, path);
            // due schermi stilizzati
            using (Brush w = new SolidBrush(Color.White))
            using (Pen p = new Pen(Color.White, Math.Max(1f, s * 0.05f)))
            {
                g.DrawRectangle(p, s * 0.14f, s * 0.2f, s * 0.26f, s * 0.2f);
                g.DrawRectangle(p, s * 0.60f, s * 0.2f, s * 0.26f, s * 0.2f);
                g.FillRectangle(w, s * 0.22f, s * 0.44f, s * 0.10f, s * 0.04f);
                g.FillRectangle(w, s * 0.68f, s * 0.44f, s * 0.10f, s * 0.04f);
                // freccia verso destra
                PointF[] arrow = {
                    new PointF(s*0.18f, s*0.62f), new PointF(s*0.58f, s*0.62f), new PointF(s*0.58f, s*0.54f),
                    new PointF(s*0.82f, s*0.70f), new PointF(s*0.58f, s*0.86f), new PointF(s*0.58f, s*0.78f),
                    new PointF(s*0.18f, s*0.78f) };
                g.FillPolygon(w, arrow);
            }
            using (MemoryStream ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
        }
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static int Main(string[] args)
    {
        if (args.Length != 1) { Console.Error.WriteLine("Uso: MakeIcon <file.ico>"); return 2; }
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        List<byte[]> imgs = new List<byte[]>();
        foreach (int sz in sizes) imgs.Add(Png(sz));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        using (FileStream fs = new FileStream(args[0], FileMode.Create))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(imgs[i].Length); w.Write(offset);
                offset += imgs[i].Length;
            }
            foreach (byte[] b in imgs) w.Write(b);
        }
        return 0;
    }
}
