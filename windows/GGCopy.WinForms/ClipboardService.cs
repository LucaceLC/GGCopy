using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using GGCopy.Core;
using DrawingImageFormat = System.Drawing.Imaging.ImageFormat;

namespace GGCopy;

/// <summary>Image/text clipboard + PNG/JPEG encoding (Windows counterpart of Clipboard.swift).</summary>
internal static class ClipboardService
{
    /// <summary>Write an image to the clipboard as PNG + DIB for broad app compatibility.</summary>
    public static void CopyImage(Image image)
    {
        var data = new DataObject();
        using var ms = new MemoryStream();
        image.Save(ms, DrawingImageFormat.Png);
        data.SetData("PNG", false, ms.ToArray());
        // Bitmap format for apps that do not understand PNG.
        data.SetData(DataFormats.Bitmap, true, new Bitmap(image));
        Clipboard.SetDataObject(data, true);
    }

    public static void CopyText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        Clipboard.SetText(text, TextDataFormat.UnicodeText);
    }

    /// <summary>Read an image from the clipboard if present (PNG, DIB, or file drop).</summary>
    public static Bitmap? ReadImage()
    {
        try
        {
            if (!Clipboard.ContainsImage() && !Clipboard.ContainsData("PNG") && !Clipboard.ContainsFileDropList()) return null;
            if (Clipboard.ContainsData(DataFormats.Bitmap) || Clipboard.ContainsImage())
            {
                if (Clipboard.GetImage() is Bitmap { Width: > 0, Height: > 0 } b) return new Bitmap(b);
            }
            if (Clipboard.ContainsData("PNG"))
            {
                if (Clipboard.GetData("PNG") is byte[] png)
                {
                    using var ms = new MemoryStream(png);
                    return new Bitmap(ms);
                }
            }
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                foreach (string? f in files)
                {
                    if (f == null) continue;
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif")
                    {
                        try { using var img = Image.FromFile(f); return new Bitmap(img); }
                        catch { }
                    }
                }
            }
        }
        catch (ExternalException)
        {
            // Clipboard busy by another process; caller treats as "no image".
        }
        return null;
    }

    public static byte[] Encode(Image image, GGCopy.Core.ImageFormat format, double quality = 0.9)
    {
        using var ms = new MemoryStream();
        if (format == GGCopy.Core.ImageFormat.Png)
        {
            image.Save(ms, DrawingImageFormat.Png);
        }
        else
        {
            var codec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == DrawingImageFormat.Jpeg.Guid);
            var eps = new EncoderParameters(1);
            eps.Param[0] = new EncoderParameter(Encoder.Quality, (long)(quality * 100));
            if (codec != null) image.Save(ms, codec, eps);
            else image.Save(ms, DrawingImageFormat.Jpeg);
        }
        return ms.ToArray();
    }

    /// <summary>Pick a fresh file path in <paramref name="folder"/> using settings naming, avoiding overwrites.</summary>
    public static string NextFilePath(string folder, AppSettings settings)
    {
        var candidate = Path.Combine(folder, settings.FileName());
        var n = 1;
        var basePath = Path.Combine(folder, Path.GetFileNameWithoutExtension(candidate));
        var ext = Path.GetExtension(candidate);
        while (File.Exists(candidate))
        {
            candidate = $"{basePath}-{n}{ext}";
            n++;
        }
        return candidate;
    }

    // ----- Save-as dialog ------------------------------------------------------

    public static string? AskSavePath(AppSettings settings, string? suggestedName = null, bool pngOnly = false)
    {
        using var dlg = new SaveFileDialog
        {
            Title = "保存截图",
            Filter = pngOnly ? "PNG 图片|*.png" : "PNG 图片|*.png|JPEG 图片|*.jpg",
            FileName = suggestedName ?? settings.FileName(),
            InitialDirectory = settings.ResolvedSaveFolder(),
            OverwritePrompt = true,
            AddExtension = true,
            DefaultExt = pngOnly ? "png" : (settings.ImageFormat == GGCopy.Core.ImageFormat.Png ? "png" : "jpg")
        };
        return dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null;
    }
}