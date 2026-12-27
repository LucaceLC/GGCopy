using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

// Generates ggcopy.ico (16/24/32/48/64/128/256) with a scissors glyph on a rounded blue tile.
static class IconGen
{
    static void Main(string[] args)
    {
        var sizes = new[] { 16, 24, 32, 48, 64, 128, 256 };
        var pngs = new List<byte[]>();
        foreach (var s in sizes) pngs.Add(RenderPng(s));

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0);    // reserved
        w.Write((ushort)1);    // type: icon
        w.Write((ushort)sizes.Length);
        var offset = 6 + 16 * sizes.Length;
        for (var i = 0; i < sizes.Length; i++)
        {
            var s = sizes[i];
            w.Write((byte)(s >= 256 ? 0 : s));
            w.Write((byte)(s >= 256 ? 0 : s));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write(pngs[i].Length);
            w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
        File.WriteAllBytes(args[0], ms.ToArray());
        Console.WriteLine("icon written: " + args[0]);
    }

    static byte[] RenderPng(int size)
    {
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var r = (float)size * 0.92f;
            var pad = (size - r) / 2f;
            var rect = new RectangleF(pad, pad, r, r);
            var radius = r * 0.26f;
            using var path = Rounded(rect, radius);
            using var bg = new LinearGradientBrush(rect, Color.FromArgb(255, 90, 160), Color.FromArgb(0, 122, 255), 45f);
            g.FillPath(bg, path);
            // Scissors glyph
            var s = r;
            var cx = rect.X + s / 2; var cy = rect.Y + s / 2;
            var stroke = Math.Max(1.2f, s * 0.075f);
            using var pen = new Pen(Color.White, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var a = s * 0.22f; var b = s * 0.28f;
            g.DrawLine(pen, cx - a, cy - b, cx + a, cy + b);
            g.DrawLine(pen, cx + a, cy - b, cx - a, cy + b);
            var ring = s * 0.11f;
            g.DrawEllipse(pen, cx - a - ring * 0.2f, cy + b - ring * 0.9f, ring * 1.6f, ring * 1.6f);
            g.DrawEllipse(pen, cx + a - ring * 1.4f, cy + b - ring * 0.9f, ring * 1.6f, ring * 1.6f);
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    static GraphicsPath Rounded(RectangleF r, float d)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}