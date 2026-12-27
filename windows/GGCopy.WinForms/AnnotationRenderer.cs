using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using GGCopy.Core;

namespace GGCopy;

/// <summary>
/// Draws annotations into a given rectangle. Annotations are normalized (0..1) so the same
/// drawing works for both the on-screen overlay preview and the final export — mirrors AnnotationRenderer.swift.
/// </summary>
internal static class AnnotationRenderer
{
    public static Color ToColor(AnnotationColor c, float alpha = 1f) =>
        Color.FromArgb((int)Math.Clamp(c.A * alpha * 255, 0, 255), (int)(c.R * 255), (int)(c.G * 255), (int)(c.B * 255));

    public static void Draw(Graphics g, IEnumerable<Annotation> annotations, RectangleF rect, Bitmap? mosaicSource, float imageScale = 1f)
    {
        foreach (var a in annotations)
        {
            var p1 = Point(a.X1, a.Y1, rect);
            var p2 = Point(a.X2, a.Y2, rect);
            var color = ToColor(a.Color);
            switch (a.Kind)
            {
                case ToolKind.Rect:
                case ToolKind.Highlight:
                {
                    var r = Normalize(p1, p2);
                    if (a.Kind == ToolKind.Highlight)
                    {
                        using var b = new SolidBrush(ToColor(a.Color, 0.35f));
                        g.FillRectangle(b, r);
                    }
                    else if (a.Filled)
                    {
                        using var b = new SolidBrush(ToColor(a.Color, 0.35f));
                        g.FillRectangle(b, r);
                        using var pen = new Pen(color, (float)a.StrokeWidth);
                        g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                    }
                    else
                    {
                        using var pen = new Pen(color, (float)a.StrokeWidth);
                        g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                    }
                    break;
                }
                case ToolKind.Ellipse:
                {
                    var r = Normalize(p1, p2);
                    if (a.Filled)
                    {
                        using var b = new SolidBrush(ToColor(a.Color, 0.35f));
                        g.FillEllipse(b, r);
                    }
                    using var pen = new Pen(color, (float)a.StrokeWidth);
                    g.DrawEllipse(pen, r.X, r.Y, r.Width, r.Height);
                    break;
                }
                case ToolKind.Line:
                {
                    using var pen = new Pen(color, (float)a.StrokeWidth);
                    g.DrawLine(pen, p1, p2);
                    break;
                }
                case ToolKind.Arrow:
                    DrawArrow(g, p1, p2, color, (float)a.StrokeWidth);
                    break;
                case ToolKind.Pen:
                {
                    if (a.Points.Count < 2) break;
                    using var pen = new Pen(color, (float)a.StrokeWidth)
                    {
                        StartCap = LineCap.Round,
                        EndCap = LineCap.Round,
                        LineJoin = LineJoin.Round
                    };
                    var pts = a.Points.Select(p => Point(p.X, p.Y, rect)).ToArray();
                    g.DrawLines(pen, pts);
                    break;
                }
                case ToolKind.Mosaic:
                {
                    var r = Normalize(p1, p2);
                    DrawMosaic(g, r, rect, mosaicSource, imageScale);
                    break;
                }
                case ToolKind.Text:
                    DrawText(g, a.Text, p1, (float)a.FontSize, color);
                    break;
                case ToolKind.Number:
                    DrawNumber(g, a.Text, p1, Math.Max(22f, (float)a.FontSize + 6f), color);
                    break;
            }
        }
    }

    private static RectangleF Normalize(PointF p1, PointF p2) => new(
        Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y), Math.Abs(p2.X - p1.X), Math.Abs(p2.Y - p1.Y));

    public static PointF Point(double nx, double ny, RectangleF rect) => new(
        rect.X + (float)nx * rect.Width,
        rect.Y + (float)ny * rect.Height);

    private static void DrawArrow(Graphics g, PointF from, PointF to, Color color, float width)
    {
        using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, from, to);
        var angle = MathF.Atan2(to.Y - from.Y, to.X - from.X);
        var head = Math.Max(10f, width * 4f);
        var a1 = angle + MathF.PI * 0.82f;
        var a2 = angle - MathF.PI * 0.82f;
        var pts = new[]
        {
            to,
            new PointF(to.X + head * MathF.Cos(a1), to.Y + head * MathF.Sin(a1)),
            new PointF(to.X + head * MathF.Cos(a2), to.Y + head * MathF.Sin(a2))
        };
        using var b = new SolidBrush(color);
        g.FillPolygon(b, pts);
    }

    private static void DrawMosaic(Graphics g, RectangleF r, RectangleF rect, Bitmap? source, float imageScale)
    {
        if (source == null || r.Width <= 1 || r.Height <= 1)
        {
            using var b = new SolidBrush(Color.FromArgb(153, 217, 217, 217));
            g.FillRectangle(b, r);
            return;
        }
        const float blockSize = 12f;
        var cols = Math.Max(1, (int)(r.Width / blockSize));
        var rows = Math.Max(1, (int)(r.Height / blockSize));
        var local = new RectangleF(r.X - rect.X, r.Y - rect.Y, r.Width, r.Height);
        var sx = Math.Max(0f, local.X * imageScale);
        var sy = Math.Max(0f, local.Y * imageScale);
        var sw = Math.Max(1f, local.Width * imageScale);
        var sh = Math.Max(1f, local.Height * imageScale);
        sx = Math.Min(sx, source.Width - 1);
        sy = Math.Min(sy, source.Height - 1);
        sw = Math.Min(sw, source.Width - sx);
        sh = Math.Min(sh, source.Height - sy);
        if (sw <= 0 || sh <= 0) return;

        using var small = new Bitmap(cols, rows, PixelFormat.Format32bppPArgb);
        using (var sg = Graphics.FromImage(small))
        {
            sg.InterpolationMode = InterpolationMode.HighQualityBilinear;
            sg.PixelOffsetMode = PixelOffsetMode.Half;
            sg.DrawImage(source, new RectangleF(0, 0, cols, rows), new RectangleF(sx, sy, sw, sh), GraphicsUnit.Pixel);
        }
        var oldMode = g.InterpolationMode;
        var oldOffset = g.PixelOffsetMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(small, new RectangleF(r.X, r.Y, r.Width, r.Height),
            new RectangleF(0, 0, cols, rows), GraphicsUnit.Pixel);
        g.InterpolationMode = oldMode;
        g.PixelOffsetMode = oldOffset;
    }

    private static void DrawText(Graphics g, string text, PointF at, float fontSize, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var font = new Font("Microsoft YaHei UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var b = new SolidBrush(color);
        g.DrawString(text, font, b, at);
    }

    private static void DrawNumber(Graphics g, string text, PointF at, float diameter, Color color)
    {
        var r = new RectangleF(at.X - diameter / 2, at.Y - diameter / 2, diameter, diameter);
        using var b = new SolidBrush(color);
        g.FillEllipse(b, r);
        using var font = new Font("Microsoft YaHei UI", diameter * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel);
        var size = g.MeasureString(text, font);
        using var wb = new SolidBrush(Color.White);
        g.DrawString(text, font, wb, at.X - size.Width / 2, at.Y - size.Height / 2);
    }

    /// <summary>Bounding box of an annotation in pixels (for hit testing / eraser).</summary>
    public static RectangleF BoundsOf(Annotation a, RectangleF rect)
    {
        var b = a.Bounds;
        return new RectangleF(
            rect.X + (float)b.MinX * rect.Width,
            rect.Y + (float)b.MinY * rect.Height,
            (float)(b.MaxX - b.MinX) * rect.Width,
            (float)(b.MaxY - b.MinY) * rect.Height);
    }
}