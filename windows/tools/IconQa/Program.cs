using System.Drawing.Drawing2D;
using System.Drawing;
using System.Drawing.Imaging;

// Renders a QA sheet: every icon frame on light + dark desktops, plus a desktop-shortcut mock
// and a 16px tray mock. Usage: dotnet run -- <ggcopy.ico> <out.png>
var icoPath = args[0];
var outPath = args[1];

var sheet = new Bitmap(1100, 520, PixelFormat.Format32bppPArgb);
using var g = Graphics.FromImage(sheet);
g.SmoothingMode = SmoothingMode.AntiAlias;
g.InterpolationMode = InterpolationMode.HighQualityBicubic;
g.Clear(Color.White);

using (var l = new SolidBrush(Color.FromArgb(245, 246, 248))) g.FillRectangle(l, 0, 0, 550, 520);
using (var d = new SolidBrush(Color.FromArgb(32, 34, 40))) g.FillRectangle(d, 550, 0, 550, 520);

using var font = new Font("Segoe UI", 10);
using var gray = new SolidBrush(Color.FromArgb(120, 120, 128));
using var lightText = new SolidBrush(Color.FromArgb(200, 200, 205));

var sizes = new[] { 16, 20, 24, 32, 48, 64, 128, 256 };
foreach (var (sideX, textBrush) in new[] { (0, gray), (550, lightText) })
{
    float x = sideX + 30;
    float y = 50;
    foreach (var s in sizes)
    {
        if (x + s > sideX + 540) { x = sideX + 30; y += 150; }
        using var ico = new Icon(icoPath, s, s);
        using var bm = ico.ToBitmap();
        g.DrawImage(bm, new RectangleF(x, y, s, s));
        g.DrawString($"{s}", font, textBrush, x, y + s + 4);
        x += s + 18;
    }
}

// Desktop shortcut mock (light side)
using (var ico48 = new Icon(icoPath, 48, 48))
using (var bm48 = ico48.ToBitmap())
{
    g.DrawImage(bm48, new Rectangle(70, 400, 48, 48));
    using var label = new SolidBrush(Color.FromArgb(20, 20, 24));
    g.DrawString("GGCopy", new Font("Segoe UI", 9.5f), label, 66, 450);
    using var sel = new Pen(Color.FromArgb(120, 0, 120, 215), 1f);
    g.DrawRectangle(sel, 62, 394, 64, 68);
}

// Tray mock (dark side)
using (var ico16 = new Icon(icoPath, 16, 16))
using (var bm16 = ico16.ToBitmap())
{
    using var tray = new SolidBrush(Color.FromArgb(24, 26, 30));
    g.FillRectangle(tray, 560, 400, 520, 44);
    g.DrawImage(bm16, new Rectangle(1040, 414, 16, 16));
    g.DrawString("tray 16px", new Font("Segoe UI", 9), lightText, 950, 414);
}

sheet.Save(outPath, ImageFormat.Png);
Console.WriteLine("QA sheet: " + outPath);

// ---- pin glyph colour check ----------------------------------------------------------
// Inlines the geometry of ToolIcons.DrawPin (CaptureToolbar) and measures the ink colour.
var pinPng = Path.Combine(Path.GetDirectoryName(outPath) ?? ".", "pin-glyph.png");
using (var pb = new Bitmap(96, 96, PixelFormat.Format32bppPArgb))
using (var pg = Graphics.FromImage(pb))
{
    pg.SmoothingMode = SmoothingMode.AntiAlias;
    pg.Clear(Color.FromArgb(245, 247, 250));   // toolbar background
    var color = Color.FromArgb(24, 24, 24);
    var box = new Rectangle(0, 0, 96, 96);
    using (var pen = new Pen(color, 1.5f * 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
    using (var b = new SolidBrush(color))
    {
        var cx = box.X + box.Width / 2f;
        var cy = box.Y + box.Height / 2f;
        var s = Math.Min(box.Width, box.Height) / 2f - 3f * 3f;
        var headR = s * 0.62f;
        var headY = cy - s * 0.55f;
        pg.FillEllipse(b, cx - headR, headY - headR * 0.62f, headR * 2, headR * 1.24f);
        var topHalf = s * 0.40f;
        var botHalf = s * 0.10f;
        var bodyTop = headY + headR * 0.30f;
        var bodyBot = cy + s * 0.42f;
        using (var body = new GraphicsPath())
        {
            body.AddPolygon(new[]
            {
                new PointF(cx - topHalf, bodyTop), new PointF(cx + topHalf, bodyTop),
                new PointF(cx + botHalf, bodyBot), new PointF(cx - botHalf, bodyBot)
            });
            body.CloseFigure();
            pg.FillPath(b, body);
        }
        pg.DrawLine(pen, cx, bodyBot - 0.5f, cx, cy + s * 0.98f);
    }
    pb.Save(pinPng, ImageFormat.Png);
}

int dark = 0;
long rr = 0, gg = 0, bb = 0;
using (var chk = new Bitmap(pinPng))
{
    for (var y = 0; y < chk.Height; y++)
    for (var x = 0; x < chk.Width; x++)
    {
        var c = chk.GetPixel(x, y);
        if (c.R < 100 && c.G < 100 && c.B < 100) { dark++; rr += c.R; gg += c.G; bb += c.B; }
    }
}
var denom = Math.Max(1, dark);
Console.WriteLine("pin ink px: " + dark);
Console.WriteLine("pin avg RGB: " + (rr / denom) + "," + (gg / denom) + "," + (bb / denom));
Console.WriteLine("neutral black: " + (Math.Abs(rr - bb) / denom < 6));
