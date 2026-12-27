using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

// GGCopy icon generator.
// Design: a rounded "capture frame" tile with a vivid blue→cyan gradient, a soft inner highlight,
// a subtle bottom shadow, and a crisp white scissor glyph made of two tapered blades + two ring handles.
// Renders 7 sizes (16..256). 256 is stored as PNG, the rest as classic BMP DIB entries so every
// shell/GDI+ consumer (including Icon.ToBitmap) can decode them.
static class IconGen
{
    static void Main(string[] args)
    {
        var outPath = args.Length > 0 ? args[0] : "ggcopy.ico";
        var sizes = new[] { 16, 20, 24, 32, 48, 64, 256 };
        var images = new List<(int Size, byte[] Png, byte[] Dib)>();
        foreach (var s in sizes)
        {
            var bmp = Render(s);
            images.Add((s, ToPng(bmp), ToDib(bmp)));
        }

        // Choose the payload per frame: 256px as PNG (compact), smaller ones as classic DIB so
        // every shell/GDI+ consumer (incl. Icon.ToBitmap) can decode them.
        var frames = images.Select(i => (i.Size, Data: i.Size >= 256 ? i.Png : i.Dib)).ToList();

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0);              // reserved
        w.Write((ushort)1);              // type: icon
        w.Write((ushort)frames.Count);
        var offset = 6 + 16 * frames.Count;
        foreach (var (size, data) in frames)
        {
            w.Write((byte)(size >= 256 ? 0 : size));   // width (0 = 256)
            w.Write((byte)(size >= 256 ? 0 : size));   // height
            w.Write((byte)0);                          // palette
            w.Write((byte)0);                          // reserved
            w.Write((ushort)1);                        // planes
            w.Write((ushort)32);                       // bpp
            w.Write(data.Length);
            w.Write(offset);
            offset += data.Length;
        }
        foreach (var (_, data) in frames) w.Write(data);
        File.WriteAllBytes(outPath, ms.ToArray());

        // Also export a 256px PNG preview for visual QA.
        File.WriteAllBytes(Path.ChangeExtension(outPath, ".preview.png"), images[^1].Png);
        Console.WriteLine($"icon written: {outPath}  ({new FileInfo(outPath).Length} bytes, {images.Count} frames)");
    }

    // ----- rendering -------------------------------------------------------------------

    static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        // Render at 4x and downscale for crisp anti-aliased small sizes.
        var ss = size <= 64 ? 4 : 1;
        var hi = new Bitmap(size * ss, size * ss, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(hi))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);
            DrawIcon(g, size * ss);
        }
        using (var g2 = Graphics.FromImage(bmp))
        {
            g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g2.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g2.DrawImage(hi, new Rectangle(0, 0, size, size));
        }
        hi.Dispose();
        return bmp;
    }

    static void DrawIcon(Graphics g, int S)
    {
        // Small sizes need a bolder, simplified glyph: a detailed scissor turns into mush at 16px.
        // S is supersampled x4 for sizes <= 64, so convert back to output pixels.
        var outSize = S <= 64 * 4 ? S / 4 : S;
        var small = outSize <= 32;
        var u = S / 100f;   // design unit: canvas is 100x100
        var pad = 4f * u;
        var rect = new RectangleF(pad, pad, S - 2 * pad, S - 2 * pad);
        var radius = 24f * u;

        // 1) Drop shadow under the tile (gives depth on light and dark desktops)
        {
            var shadowRect = new RectangleF(rect.X, rect.Y + 3f * u, rect.Width, rect.Height);
            using var sp = Rounded(shadowRect, radius);
            using var sb = new PathGradientBrush(sp)
            {
                CenterColor = Color.FromArgb(70, 8, 20, 40),
                SurroundColors = new[] { Color.FromArgb(0, 8, 20, 40) }
            };
            g.FillPath(sb, sp);
        }

        // 2) Tile: diagonal gradient blue -> cyan, with a lighter top-left
        using (var path = Rounded(rect, radius))
        {
            using var bg = new LinearGradientBrush(rect, Color.FromArgb(255, 46, 110, 245), Color.FromArgb(255, 20, 200, 230), 55f);
            // Blend a brighter corner in for a glossy feel.
            var blend = new ColorBlend
            {
                Positions = new[] { 0f, 0.45f, 1f },
                Colors = new[]
                {
                    Color.FromArgb(255, 92, 150, 255),
                    Color.FromArgb(255, 40, 120, 250),
                    Color.FromArgb(255, 14, 196, 236)
                }
            };
            bg.InterpolationColors = blend;
            g.FillPath(bg, path);

            // 3) Inner top highlight (glass sheen)
            using var sheen = new LinearGradientBrush(
                new RectangleF(rect.X, rect.Y, rect.Width, rect.Height * 0.55f),
                Color.FromArgb(60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f);
            g.FillPath(sheen, path);

            // 4) Inner border for crispness
            using var inner = new Pen(Color.FromArgb(60, 255, 255, 255), 1.6f * u);
            var innerRect = new RectangleF(rect.X + 1.2f * u, rect.Y + 1.2f * u, rect.Width - 2.4f * u, rect.Height - 2.4f * u);
            using var ip = Rounded(innerRect, radius - 1.2f * u);
            g.DrawPath(inner, ip);
        }

        // 5) Scissor glyph, centered, white with a soft dark edge for contrast
        var cx = rect.X + rect.Width / 2f;
        var cy = rect.Y + rect.Height / 2f;
        DrawScissors(g, cx, cy, u, small);
    }

    /// <summary>
    /// Scissor glyph. <paramref name="small"/> = bold simplified variant for 16..32px where a
    /// detailed scissor would collapse into noise: thicker strokes, no ring outlines (solid discs
    /// with a punched hole), and a tighter spread so the silhouette reads at a glance.
    /// </summary>
    static void DrawScissors(Graphics g, float cx, float cy, float u, bool small)
    {
        var pivotX = cx;
        var pivotY = cy + (small ? 1.5f : 2f) * u;

        // Blade/handle geometry — tighter spread for the small variant so it fills the tile.
        var bladeLen = (small ? 34f : 30f) * u;
        var halfAngle = small ? 27f : 24f;         // degrees from vertical
        var handleR = (small ? 12.5f : 10.5f) * u;
        var stroke = (small ? 9.5f : 5.2f) * u;    // much bolder when small
        var ringStroke = (small ? 5.5f : 3.6f) * u;

        var a1 = (90f - halfAngle) * MathF.PI / 180f;
        var a2 = (90f + halfAngle) * MathF.PI / 180f;
        var tip1 = new PointF(pivotX + bladeLen * MathF.Cos(a1), pivotY - bladeLen * MathF.Sin(a1));
        var tip2 = new PointF(pivotX + bladeLen * MathF.Cos(a2), pivotY - bladeLen * MathF.Sin(a2));
        var hx = (bladeLen * 0.90f) * MathF.Cos(-a1);
        var hy = -(bladeLen * 0.90f) * MathF.Sin(-a1);
        var h1 = new PointF(pivotX + hx, pivotY + hy);
        var h2 = new PointF(pivotX - hx, pivotY + hy);

        using var haloPen = new Pen(Color.FromArgb(small ? 50 : 70, 6, 28, 70), stroke + 2.6f * u)
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var white = new Pen(Color.White, stroke)
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        // Blades: tip on one side -> handle on the opposite side (a real crossing).
        g.DrawLine(haloPen, tip1, h2);
        g.DrawLine(haloPen, tip2, h1);
        g.DrawLine(white, tip1, h2);
        g.DrawLine(white, tip2, h1);

        if (small)
        {
            // Solid discs with a punched hole read better than thin rings at 16px.
            using var disc = new SolidBrush(Color.White);
            g.FillEllipse(disc, h1.X - handleR, h1.Y - handleR, handleR * 2, handleR * 2);
            g.FillEllipse(disc, h2.X - handleR, h2.Y - handleR, handleR * 2, handleR * 2);
            using var hole = new SolidBrush(Color.FromArgb(255, 40, 120, 250));
            var hr = handleR * 0.42f;
            g.FillEllipse(hole, h1.X - hr, h1.Y - hr, hr * 2, hr * 2);
            g.FillEllipse(hole, h2.X - hr, h2.Y - hr, hr * 2, hr * 2);
        }
        else
        {
            using var ringHalo = new Pen(Color.FromArgb(70, 6, 28, 70), ringStroke + 2.4f * u);
            using var ring = new Pen(Color.White, ringStroke);
            g.DrawEllipse(ringHalo, h1.X - handleR, h1.Y - handleR, handleR * 2, handleR * 2);
            g.DrawEllipse(ringHalo, h2.X - handleR, h2.Y - handleR, handleR * 2, handleR * 2);
            g.DrawEllipse(ring, h1.X - handleR, h1.Y - handleR, handleR * 2, handleR * 2);
            g.DrawEllipse(ring, h2.X - handleR, h2.Y - handleR, handleR * 2, handleR * 2);
        }

        // Pivot screw
        var pr = (small ? 4.2f : 3.2f) * u;
        using var pivotB = new SolidBrush(Color.White);
        g.FillEllipse(pivotB, pivotX - pr, pivotY - pr, pr * 2, pr * 2);
        using var pivotDot = new SolidBrush(Color.FromArgb(255, 40, 120, 250));
        var pdr = pr * 0.44f;
        g.FillEllipse(pivotDot, pivotX - pdr, pivotY - pdr, pdr * 2, pdr * 2);
    }
    static GraphicsPath Rounded(RectangleF r, float d)
    {
        var p = new GraphicsPath();
        d = Math.Min(d, Math.Min(r.Width, r.Height) / 2f);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ----- encoders ----------------------------------------------------------------------

    static byte[] ToPng(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    /// <summary>Classic ICO DIB (BITMAPINFOHEADER, height doubled, 32bpp BGRA + AND mask).</summary>
    static byte[] ToDib(Bitmap bmp)
    {
        var w = bmp.Width; var h = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var stride = data.Stride;
        var pixels = new byte[stride * h];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        bmp.UnlockBits(data);

        var maskRow = ((w + 31) / 32) * 4;
        var maskSize = maskRow * h;
        var headerSize = 40;
        var total = headerSize + w * h * 4 + maskSize;
        var ms = new MemoryStream(total);
        using var bw = new BinaryWriter(ms);
        bw.Write(headerSize);
        bw.Write(w);
        bw.Write(h * 2);          // XOR + AND
        bw.Write((ushort)1);
        bw.Write((ushort)32);
        bw.Write(0);              // BI_RGB
        bw.Write(w * h * 4 + maskSize);
        bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);

        // Pixels bottom-up, BGRA
        for (var y = h - 1; y >= 0; y--)
        {
            var row = y * stride;
            bw.Write(pixels, row, w * 4);
        }
        // AND mask: 1 = transparent (we use alpha, so mask is all zeros)
        bw.Write(new byte[maskSize]);
        return ms.ToArray();
    }
}