using System.Drawing;
using System.Drawing.Drawing2D;
using GGCopy.Core;

namespace GGCopy;

/// <summary>The full-screen view that forwards events to the overlay and paints the selection UI.</summary>
internal sealed class OverlayCanvas : Control
{
    private readonly OverlayForm _owner;

    public OverlayCanvas(OverlayForm owner)
    {
        _owner = owner;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Cross;
        TabStop = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        _owner.PaintOverlay(e.Graphics, ClientRectangle);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        // Right-click cancels. Handle it on MouseDown (not OnMouseClick): WinForms can raise Click
        // after the form is already torn down by a previous handler, which throws ObjectDisposedException.
        if (e.Button == MouseButtons.Right)
        {
            if (!_owner.IsDisposed) _owner.CancelFromOutside();
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        Focus();
        _owner.MouseDownAt(e.X, e.Y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _owner.MouseMovedTo(e.X, e.Y);
        if (e.Button == MouseButtons.Left) _owner.MouseDraggedTo(e.X, e.Y);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        _owner.MouseUpAt(e.X, e.Y);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_owner.HandleKeyDown(e)) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        // Keyboard-free confirmation: double-click inside the selection to copy it.
        if (e.Button == MouseButtons.Left) _owner.ConfirmFromDoubleClick(e.X, e.Y);
    }

}

/// <summary>Small monospace size/position readout above the selection.</summary>
internal sealed class SizeLabel : Control
{
    public SizeLabel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.FromArgb(166, 0, 0, 0);
        Font = new Font("Consolas", 9f, FontStyle.Regular, GraphicsUnit.Point);
        ForeColor = Color.White;
        Height = 18;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        // TextRenderer does not need a window handle (CreateGraphics would throw once disposed).
        var size = TextRenderer.MeasureText(Text ?? "", Font);
        return new Size(size.Width + 12, 18);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var path = RoundedRect(ClientRectangle, 4);
        using var b = new SolidBrush(BackColor);
        e.Graphics.FillPath(b, path);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var tb = new SolidBrush(ForeColor);
        e.Graphics.DrawString(Text ?? "", Font, tb, ClientRectangle, sf);
    }

    internal static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0) return path;
        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>Zoomed pixels + RGB readout under the cursor (borderless top-most popup owned by the overlay).</summary>
internal sealed class MagnifierForm : Form
{
    private Bitmap? _source;
    private double _cx, _cy;
    private const float Zoom = 8f;
    private MagnifierInfo? _info;

    public MagnifierForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        DoubleBuffered = true;
        Padding = new Padding(4);
        Opacity = 0.96;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    public void Update(Bitmap source, double x, double y, MagnifierInfo? info, int size)
    {
        _source = source;
        _cx = x; _cy = y;
        _info = info;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var box = new Rectangle(4, 4, Width - 8, Height - 24 - 4);
        if (_source != null)
        {
            var sw = box.Width / Zoom; var sh = box.Height / Zoom;
            var srcRect = new RectangleF((float)_cx - sw / 2, (float)_cy - sh / 2, sw, sh);
            srcRect.X = Math.Clamp(srcRect.X, 0, Math.Max(0, _source.Width - srcRect.Width));
            srcRect.Y = Math.Clamp(srcRect.Y, 0, Math.Max(0, _source.Height - srcRect.Height));
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_source, box, srcRect, GraphicsUnit.Pixel);
        }
        using var frame = new Pen(Color.FromArgb(153, 255, 255, 255), 1f);
        g.DrawRectangle(frame, box);
        using var cross = new Pen(Color.FromArgb(200, 255, 255, 255), 1f);
        g.DrawLine(cross, box.Left + box.Width / 2f, box.Top, box.Left + box.Width / 2f, box.Bottom);
        g.DrawLine(cross, box.Left, box.Top + box.Height / 2f, box.Right, box.Top + box.Height / 2f);
        var text = _info.HasValue ? $"{_info.Value.X}, {_info.Value.Y}  {_info.Value.Hex}" : "";
        using var font = new Font("Consolas", 9f);
        using var tb = new SolidBrush(Color.White);
        g.DrawString(text, font, tb, 6, Height - 20);
    }
}