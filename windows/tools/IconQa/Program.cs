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