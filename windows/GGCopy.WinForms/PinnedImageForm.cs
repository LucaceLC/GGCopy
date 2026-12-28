using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using GGCopy.Core;

namespace GGCopy;

/// <summary>
/// Floating pin window. Hosts the image + (while editing) the embedded two-row toolbar below it.
/// Independent borderless top-most form per pin; natural z-order stacking like the macOS build.
/// </summary>
internal sealed class PinnedImageForm : Form
{
    private readonly AppSettings _settings;
    private readonly PinContent _content;
    private PinEditToolbar? _toolbar;
    private Rectangle _preEditBounds;
    private bool _mouseThrough;
    private bool _alwaysOnTop;
    private double _zoom = 1;

    public AnnotationHistory EditHistory { get; } = new();
    public bool IsEditing { get; private set; }
    public ToolKind? DrawingTool { get; set; }
    public AnnotationColor DrawingColor { get; set; } = AnnotationColor.Red;
    public double DrawingStroke { get; set; } = AnnotationMath.DefaultStrokeWidth;
    public bool DrawingFilled { get; set; }
    public Action<PinnedImageForm>? PinClosed;
    public Action<PinnedImageForm>? RequestOcr;
    public Action<PinnedImageForm>? RequestSaveAs;
    public Action<Image>? RequestCopy;
    public double ZoomLevel { get => _zoom; set => _zoom = value; }

    public Bitmap Image => _content.Image;

    public PinnedImageForm(Bitmap image, AppSettings settings, Rectangle? screenRect = null)
    {
        _settings = settings;
        _alwaysOnTop = settings.PinAlwaysOnTop;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = _alwaysOnTop;
        BackColor = Color.Black;
        Opacity = Math.Clamp(settings.PinOpacity, 0.1, 1.0);
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;

        _content = new PinContent(image, this);
        Controls.Add(_content);
        _content.Dock = DockStyle.None;

        var origin = screenRect.HasValue ? screenRect.Value.Location : DefaultOrigin(image.Size);
        var size = screenRect?.Size ?? image.Size;
        Bounds = new Rectangle(origin, size);
        _content.Bounds = new Rectangle(Point.Empty, size);

        // Subtle drop shadow when enabled (Windows has no per-window shadow API for borderless
        // forms without a DWM frame, so the content paints its own 1px edge highlight instead).
        SetStyle(ControlStyles.ResizeRedraw, true);

        FormClosed += (_, _) =>
        {
            try { PinClosed?.Invoke(this); } finally
            {
                // Free the image + edit history so a closed pin does not keep MBs alive.
                _content.DisposeImage();
                EditHistory.Reset();
            }
        };
        Deactivate += (_, _) => { if (IsEditing) { /* keep editing state; toolbar stays */ } };
    }

    private static Point DefaultOrigin(Size size)
    {
        var cur = System.Windows.Forms.Cursor.Position;
        var screen = Screen.FromPoint(cur).WorkingArea;
        return new Point(screen.X + (screen.Width - size.Width) / 2, screen.Y + (screen.Height - size.Height) / 2);
    }

    protected override bool ShowWithoutActivation => false;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW;
            if (_alwaysOnTop) cp.ExStyle |= Native.WS_EX_TOPMOST;
            if (_mouseThrough) cp.ExStyle |= Native.WS_EX_TRANSPARENT;
            return cp;
        }
    }

    /// <summary>Re-apply the extended style flags after toggling top-most / mouse-through.</summary>
    private void ApplyExStyle()
    {
        var ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
        if (_alwaysOnTop) ex |= Native.WS_EX_TOPMOST; else ex &= ~Native.WS_EX_TOPMOST;
        if (_mouseThrough) ex |= Native.WS_EX_TRANSPARENT; else ex &= ~Native.WS_EX_TRANSPARENT;
        Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
        TopMost = _alwaysOnTop;
    }

    public void BringToFrontAndActivate()
    {
        Show();
        TopMost = _alwaysOnTop;
        BringToFront();
        Activate();
    }

    public void ResizeTo(int x, int y, int w, int h)
    {
        if (IsEditing) return;
        SuspendLayout();
        SetBounds(x, y, w, h);
        _content.Bounds = new Rectangle(0, 0, w, h);
        ResumeLayout();
    }

    public void SetZoom(double requested, Point? anchorClient = null)
    {
        if (IsEditing) return;
        var next = Math.Clamp(requested, 0.1, 10);
        if (Math.Abs(next - _zoom) < 0.0001) return;
        var img = _content.Image;
        var newSize = new Size(Math.Max(1, (int)(img.Width * next)), Math.Max(1, (int)(img.Height * next)));
        var f = Bounds;
        var nx = f.X + f.Width / 2 - newSize.Width / 2;
        var ny = f.Y + f.Height / 2 - newSize.Height / 2;
        if (anchorClient != null)
        {
            var rx = anchorClient.Value.X / (double)Math.Max(1, f.Width);
            var ry = anchorClient.Value.Y / (double)Math.Max(1, f.Height);
            nx = f.X + anchorClient.Value.X - (int)(newSize.Width * rx);
            ny = f.Y + anchorClient.Value.Y - (int)(newSize.Height * ry);
        }
        _zoom = next;
        SuspendLayout();
        Bounds = new Rectangle(nx, ny, newSize.Width, newSize.Height);
        _content.Bounds = new Rectangle(Point.Empty, newSize);
        ResumeLayout();
    }

    public void SetOpacity(double value) => Opacity = Math.Clamp(value, 0.1, 1.0);

    public void ToggleMouseThrough()
    {
        _mouseThrough = !_mouseThrough;
        ApplyExStyle();
    }

    public void ToggleAlwaysOnTop()
    {
        _alwaysOnTop = !_alwaysOnTop;
        ApplyExStyle();
    }

    /// <summary>Swap the displayed image without resizing or moving the window (history browsing).</summary>
    public void SwapImageKeepFrame(Bitmap newImage)
    {
        _content.Image = newImage;
    }

    /// <summary>Replace the image and re-fit the window width (keeps width, recomputes height).</summary>
    public void ReplaceImage(Bitmap newImage)
    {
        var old = Bounds;
        var width = Math.Max(1, old.Width);
        var height = Math.Max(1, (int)(width * newImage.Height / (double)Math.Max(1, newImage.Width)));
        _content.Image = newImage;
        Bounds = new Rectangle(old.X, old.Bottom - height, width, height);
        _content.Bounds = new Rectangle(0, 0, width, height);
        _zoom = width / (double)Math.Max(1, newImage.Width);
    }

    // ----- In-place editing -------------------------------------------------------

    public void ToggleEditMode() { if (IsEditing) FinishEdit(); else BeginEdit(); }

    public void BeginEdit()
    {
        if (IsEditing) return;
        IsEditing = true;
        EditHistory.Reset();
        DrawingTool = null;
        DrawingColor = _settings.DefaultColor;
        DrawingStroke = _settings.DefaultStrokeWidth;
        DrawingFilled = _settings.DefaultFilled;
        _preEditBounds = Bounds;

        var bar = new PinEditToolbar(this, _settings);
        var gap = 6;
        var stripHeight = bar.Height + gap;
        var newWidth = Math.Max(Bounds.Width, bar.Width);
        var newHeight = Bounds.Height + stripHeight;
        // The image keeps its screen position; only the window grows downward.
        var newOrigin = new Point(Bounds.X, Bounds.Y);
        var toolbarRect = new Rectangle(0, Bounds.Height + gap, newWidth, bar.Height);

        SuspendLayout();
        Bounds = new Rectangle(newOrigin, new Size(newWidth, newHeight));
        _content.Bounds = new Rectangle(0, 0, Bounds.Width, Bounds.Height);
        _content.EnterEditMode(new Rectangle(0, 0, _preEditBounds.Width, _preEditBounds.Height));
        _toolbar = bar;
        Controls.Add(bar);
        bar.Bounds = toolbarRect;
        bar.BringToFront();
        ResumeLayout();
        BringToFrontAndActivate();
        _content.Focus();
        GGLog.Write("pin edit ON: embedded toolbar below image");
    }

    public void FinishEdit()
    {
        if (!IsEditing) return;
        IsEditing = false;
        var composited = RenderComposite();
        if (composited != null) _content.Image = composited;
        _content.ExitEditMode();
        _toolbar?.Dispose();
        _toolbar = null;
        RestoreFrame();
        EditHistory.Reset();
        _content.Focus();
        GGLog.Write("pin edit DONE: annotations baked");
    }

    public void CancelEdit()
    {
        if (!IsEditing) return;
        IsEditing = false;
        _content.ExitEditMode();
        _toolbar?.Dispose();
        _toolbar = null;
        RestoreFrame();
        EditHistory.Reset();
        _content.Focus();
        GGLog.Write("pin edit CANCELLED");
    }

    private void RestoreFrame()
    {
        if (_preEditBounds != Rectangle.Empty)
        {
            Bounds = _preEditBounds;
            _content.Bounds = new Rectangle(Point.Empty, _preEditBounds.Size);
            _preEditBounds = Rectangle.Empty;
        }
    }

    public void AddEditAnnotation(Annotation annotation)
    {
        if (!IsEditing) return;
        EditHistory.Snapshot();
        EditHistory.Append(annotation);
        _content.Invalidate();
    }

    public void ReplaceEditAnnotation(Annotation annotation)
    {
        if (!IsEditing) return;
        EditHistory.Replace(annotation);
        _content.Invalidate();
    }

    public void UndoEdit()
    {
        if (!IsEditing) return;
        _content.CancelDrawing();
        EditHistory.Undo();
        _content.Invalidate();
    }

    public void RedoEdit()
    {
        if (!IsEditing) return;
        _content.CancelDrawing();
        EditHistory.Redo();
        _content.Invalidate();
    }

    /// <summary>Base + current annotations rendered at the base image's pixel resolution.</summary>
    public Bitmap? RenderComposite()
    {
        var baseBmp = _content.Image;
        var width = Math.Max(1, baseBmp.Width);
        var height = Math.Max(1, baseBmp.Height);
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(baseBmp, 0, 0, width, height);
        }
        using var g2 = Graphics.FromImage(bmp);
        g2.SmoothingMode = SmoothingMode.AntiAlias;
        g2.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var scale = width / (double)Math.Max(1, _preEditBounds.Width);
        AnnotationRenderer.Draw(g2, EditHistory.Current, new RectangleF(0, 0, width, height), baseBmp, (float)scale);
        return bmp;
    }

    public void FocusContent() => _content.Focus();

    public void ClosePin()
    {
        PinClosed?.Invoke(this);
        Close();
    }

    // ----- Context menu -----------------------------------------------------------

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        if (IsEditing)
        {
            menu.Items.Add("完成编辑", null, (_, _) => FinishEdit());
            menu.Items.Add("取消编辑", null, (_, _) => CancelEdit());
            return menu;
        }
        menu.Items.Add("编辑（空格）", null, (_, _) => BeginEdit());
        menu.Items.Add("关闭（双击）", null, (_, _) => ClosePin());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("复制", null, (_, _) => RequestCopy?.Invoke(_content.Image));
        menu.Items.Add("OCR 提取文字", null, (_, _) => RequestOcr?.Invoke(this));
        menu.Items.Add("另存为…", null, (_, _) => RequestSaveAs?.Invoke(this));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("透明度降低", null, (_, _) => SetOpacity(Opacity - 0.15));
        menu.Items.Add("透明度提高", null, (_, _) => SetOpacity(Opacity + 0.15));
        menu.Items.Add("鼠标穿透", null, (_, _) => ToggleMouseThrough());
        menu.Items.Add("切换置顶", null, (_, _) => ToggleAlwaysOnTop());
        return menu;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right) BuildMenu().Show(this, e.Location);
    }

}