using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using GGCopy.Core;

namespace GGCopy;

/// <summary>Result of capturing the whole virtual desktop (all monitors stitched, pixel-accurate).</summary>
public sealed class ScreenCaptureResult : IDisposable
{
    public required Bitmap Bitmap { get; init; }
    public required int PixelWidth { get; init; }
    public required int PixelHeight { get; init; }
    /// <summary>Virtual desktop origin in physical pixels (negative for monitors left/above primary).</summary>
    public required int OriginX { get; init; }
    public required int OriginY { get; init; }

    /// <summary>Release the full-desktop bitmap (≈15 MB at 2560x1440). The overlay owns this and
    /// disposes it when it closes; without this every capture leaked a large GDI+ bitmap.</summary>
    public void Dispose() => Bitmap.Dispose();

    public Rectangle ToCropRect(double x, double y, double width, double height)
    {
        var px = (int)Math.Floor(x);
        var py = (int)Math.Floor(y);
        var pw = Math.Max(1, Math.Min(PixelWidth - px, (int)Math.Round(width)));
        var ph = Math.Max(1, Math.Min(PixelHeight - py, (int)Math.Round(height)));
        if (pw <= 0 || ph <= 0) return Rectangle.Empty;
        return new Rectangle(px, py, pw, ph);
    }
}

/// <summary>
/// Captures all displays into one bitmap in top-left-origin pixel coordinates via GDI BitBlt.
/// Per-monitor-DPI aware (PerMonitorV2 manifest) so coordinates are physical pixels, matching
/// ScreenCaptureKit's pixel-accurate output on macOS.
/// </summary>
internal static class ScreenCapturer
{
    public static ScreenCaptureResult CaptureAll()
    {
        var vx = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN);
        var vy = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
        var vw = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN);
        var vh = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
        if (vw <= 0 || vh <= 0) throw new InvalidOperationException("未检测到显示器");

        var bmp = new Bitmap(vw, vh, PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, vw, vh), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var hdcScreen = Native.GetDC(IntPtr.Zero);
            if (hdcScreen == IntPtr.Zero) throw new InvalidOperationException("无法获取屏幕 DC");
            try
            {
                var hdcMem = Native.CreateCompatibleDC(hdcScreen);
                if (hdcMem == IntPtr.Zero) throw new InvalidOperationException("CreateCompatibleDC 失败");
                var hBitmap = IntPtr.Zero;
                var old = IntPtr.Zero;
                try
                {
                    var bmi = new BITMAPINFO
                    {
                        bmiHeader = new BITMAPINFOHEADER
                        {
                            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                            biWidth = vw,
                            biHeight = -vh, // top-down
                            biPlanes = 1,
                            biBitCount = 32,
                            biCompression = BI_RGB
                        }
                    };
                    var ppvBits = IntPtr.Zero;
                    hBitmap = CreateDIBSection(hdcMem, ref bmi, DIB_RGB_COLORS, out ppvBits, IntPtr.Zero, 0);
                    if (hBitmap == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection 失败");
                    old = Native.SelectObject(hdcMem, hBitmap);
                    if (!Native.BitBlt(hdcMem, 0, 0, vw, vh, hdcScreen, vx, vy, Native.SRCCOPY))
                        throw new InvalidOperationException("BitBlt 截屏失败");
                    var stride = data.Stride;
                    var bytes = Math.Abs(stride) * vh;
                    unsafe
                    {
                        Buffer.MemoryCopy(ppvBits.ToPointer(), data.Scan0.ToPointer(), bytes, bytes);
                    }
                }
                finally
                {
                    if (old != IntPtr.Zero) Native.SelectObject(hdcMem, old);
                    if (hBitmap != IntPtr.Zero) Native.DeleteObject(hBitmap);
                    Native.DeleteDC(hdcMem);
                }
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, hdcScreen);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return new ScreenCaptureResult
        {
            Bitmap = bmp,
            PixelWidth = vw,
            PixelHeight = vh,
            OriginX = vx,
            OriginY = vy
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public int bmiColors;
    }

    private const int BI_RGB = 0;
    private const uint DIB_RGB_COLORS = 0;

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
}

/// <summary>Enumerates top-level visible windows for click-to-select and edge snapping.</summary>
internal static class WindowDetector
{
    // EnumWindows + GetWindowRect for every top-level window is far too expensive to run on each
    // mouse-move (the overlay asks for the hovered window constantly). Cache the result briefly.
    private static readonly object Gate = new();
    private static List<WindowCandidate>? _cache;
    private static DateTime _cacheAt = DateTime.MinValue;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMilliseconds(120);

    public static void InvalidateCache()
    {
        lock (Gate) { _cache = null; _cacheAt = DateTime.MinValue; }
    }

    public static List<WindowCandidate> GetCandidates()
    {
        lock (Gate)
        {
            if (_cache != null && DateTime.UtcNow - _cacheAt < CacheLifetime) return _cache;
        }
        var fresh = Enumerate();
        lock (Gate) { _cache = fresh; _cacheAt = DateTime.UtcNow; }
        return fresh;
    }

    private static List<WindowCandidate> Enumerate()
    {
        var list = new List<WindowCandidate>();
        var self = System.Diagnostics.Process.GetCurrentProcess().Id;
        Native.EnumWindows((hWnd, _) =>
        {
            if (!Native.IsWindowVisible(hWnd) || Native.IsIconic(hWnd)) return true;
            Native.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == self) return true;
            var cls = new System.Text.StringBuilder(256);
            Native.GetClassName(hWnd, cls, cls.Capacity);
            var c = cls.ToString();
            if (c is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            if (!Native.GetWindowRect(hWnd, out var r)) return true;
            var w = r.Width; var h = r.Height;
            if (w < 40 || h < 40) return true;
            if (IsCloaked(hWnd)) return true;
            var title = new System.Text.StringBuilder(512);
            Native.GetWindowText(hWnd, title, title.Capacity);
            list.Add(new WindowCandidate(
                new SelectionRect(r.Left, r.Top, w, h),
                title.ToString(),
                ProcessName(pid)));
            return true;
        }, IntPtr.Zero);
        // Smallest first = topmost z-order priority when hit-testing.
        list.Sort((a, b) => (a.Frame.Width * a.Frame.Height).CompareTo(b.Frame.Width * b.Frame.Height));
        return list;
    }

    public static WindowCandidate? At(double x, double y) => GetCandidates().FirstOrDefault(c => c.Frame.Contains(x, y));

    private static bool IsCloaked(IntPtr hWnd)
    {
        if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) != 0) return false;
        return cloaked != 0;
    }

    private const int DWMWA_CLOAKED = 14;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    private static string ProcessName(uint pid)
    {
        try { return System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; }
        catch { return ""; }
    }
}