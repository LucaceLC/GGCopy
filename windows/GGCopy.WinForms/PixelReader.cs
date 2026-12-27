using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace GGCopy;

/// <summary>Fast pixel access helpers for a 32bpp bitmap (magnifier readout and mosaic tiles).</summary>
internal static class PixelReader
{
    public static GGCopy.Core.MagnifierInfo? Read(Bitmap bmp, int x, int y)
    {
        if (x < 0 || y < 0 || x >= bmp.Width || y >= bmp.Height) return null;
        var c = bmp.GetPixel(x, y);
        return new GGCopy.Core.MagnifierInfo(x, y, c.R, c.G, c.B);
    }

    /// <summary>Copy a region of a 32bppPArgb bitmap into a new bitmap without scaling.</summary>
    public static Bitmap Crop(Bitmap source, Rectangle rect)
    {
        rect.Intersect(new Rectangle(0, 0, source.Width, source.Height));
        if (rect.Width <= 0 || rect.Height <= 0) rect = new Rectangle(0, 0, 1, 1);
        var dst = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(dst);
        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
        g.DrawImage(source, new Rectangle(0, 0, rect.Width, rect.Height), rect, GraphicsUnit.Pixel);
        return dst;
    }

    /// <summary>Read a block-averaged color (used by the fast magnifier patch).</summary>
    public static (int R, int G, int B) Average(Bitmap bmp, Rectangle region)
    {
        region.Intersect(new Rectangle(0, 0, bmp.Width, bmp.Height));
        if (region.Width <= 0 || region.Height <= 0) return (0, 0, 0);
        long r = 0, g = 0, b = 0; var n = 0;
        var data = bmp.LockBits(region, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            unsafe
            {
                var stride = data.Stride;
                var p0 = (byte*)data.Scan0;
                for (var y = 0; y < region.Height; y++)
                {
                    var row = p0 + y * stride;
                    for (var x = 0; x < region.Width; x++)
                    {
                        b += row[x * 4]; g += row[x * 4 + 1]; r += row[x * 4 + 2]; n++;
                    }
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return n == 0 ? (0, 0, 0) : ((int)(r / n), (int)(g / n), (int)(b / n));
    }
}