using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using GGCopy.Core;

namespace GGCopy;

/// <summary>
/// Floating screenshot ("pin"). Every pin is an independent borderless top-most form, so multiple pins stack.
/// Space toggles in-place editing: the image stays visible and a two-row toolbar appears directly BELOW it
/// in the same form (no child window — mirrors the macOS design constraint documented in FEATURE_PIN_EDITOR.md).
/// </summary>
internal sealed class PinContent : Control
{
    private Bitmap _image;
    private readonly PinnedImageForm _owner;
    private bool _editing;
    private Rectangle _imageRect;
    private Annotation? _drawing;
    private List<AnnotationPoint> _penPoints = new();
    private DragMode _drag;
    private Point _dragStartGlobal;
    private Rectangle _dragStartBounds;

    private enum DragMode { None, Move, Left, Right, Top, Bottom, Corner }

    private const int Edge = 8;
    private const int MinSize = 48;

    public PinContent(Bitmap image, PinnedImageForm owner)
    {
        _image = image;
        _owner = owner;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.SizeAll;
        TabStop = true;
        Size = image.Size;
    }

    private bool _disposedImage;
    public Bitmap Image
    {
        get => _image;
        set { if (!_disposedImage && !ReferenceEquals(_image, value)) _image?.Dispose(); _disposedImage = false; _image = value; Invalidate(); }
    }

    /// <summary>Release the bitmap when the pin closes (called by PinnedImageForm).</summary>
    public void DisposeImage()
    {
        if (_disposedImage) return;
        _disposedImage = true;
        _image.Dispose();
    }

    public bool Editing => _editing;
    public Rectangle ImageRect => _imageRect;

    public void EnterEditMode(Rectangle imageRect)
    {
        _editing = true;
        _imageRect = imageRect;
        Cursor = Cursors.Cross;
        Invalidate();
    }

    public void ExitEditMode()
    {
        _editing = false;
        _drawing = null;
        _penPoints = new List<AnnotationPoint>();
        Cursor = Cursors.SizeAll;
        Invalidate();
    }

    public void CancelDrawing()
    {
        _drawing = null;
        _penPoints = new List<AnnotationPoint>();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var rect = _editing ? _imageRect : ClientRectangle;
        g.DrawImage(_image, rect);
        if (_editing)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            AnnotationRenderer.Draw(g, _owner.EditHistory.Current, rect, _image,
                _image.Width / Math.Max(1f, rect.Width));
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (!_editing)
        {
            GGLog.Write("pin double-click close");
            _owner.ClosePin();
        }
    }

    private DragMode ModeAt(Point p)
    {
        var left = p.X <= Edge; var right = p.X >= ClientSize.Width - Edge;
        var top = p.Y <= Edge; var bottom = p.Y >= ClientSize.Height - Edge;
        if ((left || right) && (top || bottom)) return DragMode.Corner;
        if (left) return DragMode.Left;
        if (right) return DragMode.Right;
        if (top) return DragMode.Top;
        if (bottom) return DragMode.Bottom;
        return DragMode.Move;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        _owner.BringToFrontAndActivate();
        if (_editing)
        {
            if (!_imageRect.Contains(e.Location)) return;
            if (_owner.DrawingTool == null) return;
            StartAnnotation(_owner.DrawingTool.Value, e.Location);
            return;
        }
        _dragStartGlobal = System.Windows.Forms.Cursor.Position;
        _dragStartBounds = _owner.Bounds;
        _drag = ModeAt(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_editing) { Cursor = Cursors.Cross; return; }
        Cursor = ModeAt(e.Location) switch
        {
            DragMode.Left or DragMode.Right => Cursors.SizeWE,
            DragMode.Top or DragMode.Bottom => Cursors.SizeNS,
            DragMode.Corner => Cursors.SizeNWSE,
            _ => Cursors.SizeAll
        };

        if (_editing && _drawing != null && e.Button == MouseButtons.Left)
        {
            UpdateAnnotation(_drawing, e.Location);
            return;
        }
        if (!_editing && _drag != DragMode.None && e.Button == MouseButtons.Left)
        {
            // Use global cursor coordinates (stable while the window itself moves/resizes).
            var now = System.Windows.Forms.Cursor.Position;
            var dx = now.X - _dragStartGlobal.X;
            var dy = now.Y - _dragStartGlobal.Y;
            var f = _dragStartBounds;
            var nw = f.Width; var nh = f.Height; var nx = f.X; var ny = f.Y;
            switch (_drag)
            {
                case DragMode.Move: nx = f.X + dx; ny = f.Y + dy; break;
                case DragMode.Right: nw = Math.Max(MinSize, f.Width + dx); break;
                case DragMode.Left: nw = Math.Max(MinSize, f.Width - dx); nx = f.Right - nw; break;
                case DragMode.Bottom: nh = Math.Max(MinSize, f.Height + dy); break;
                case DragMode.Top: nh = Math.Max(MinSize, f.Height - dy); ny = f.Bottom - nh; break;
                case DragMode.Corner: nw = Math.Max(MinSize, f.Width + dx); nh = Math.Max(MinSize, f.Height + dy); break;
            }
            _owner.ResizeTo(nx, ny, nw, nh);
            _owner.ZoomLevel = nw / (double)Math.Max(1, _image.Width);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_editing && _drawing != null)
        {
            FinishAnnotation(_drawing, e.Location);
            return;
        }
        _drag = DragMode.None;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_editing) return;
        _owner.SetZoom(_owner.ZoomLevel * (e.Delta > 0 ? 1.08 : 0.92), e.Location);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space) { _owner.ToggleEditMode(); e.Handled = true; e.SuppressKeyPress = true; return; }
        if (e.KeyCode == Keys.Escape) { if (_owner.IsEditing) _owner.CancelEdit(); else _owner.ClosePin(); e.Handled = true; return; }
        if (e.KeyCode == Keys.Z && e.Control && !e.Shift) { _owner.UndoEdit(); e.Handled = true; return; }
        if ((e.KeyCode == Keys.Z && e.Control && e.Shift) || (e.KeyCode == Keys.Y && e.Control)) { _owner.RedoEdit(); e.Handled = true; return; }
    }

    // ----- Annotation editing ----------------------------------------------------

    private (double, double) NormalizePoint(Point p)
    {
        var r = _editing ? _imageRect : ClientRectangle;
        var x = (p.X - r.X) / Math.Max(1.0, r.Width);
        var y = (p.Y - r.Y) / Math.Max(1.0, r.Height);
        return (Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
    }

    private void StartAnnotation(ToolKind tool, Point p)
    {
        var (nx, ny) = NormalizePoint(p);
        if (tool == ToolKind.Text) { StartText(p, nx, ny); return; }
        var a = new Annotation(tool, nx, ny, nx, ny, _owner.DrawingColor, _owner.DrawingStroke, filled: _owner.DrawingFilled);
        if (tool == ToolKind.Pen) { _penPoints = new List<AnnotationPoint> { new(nx, ny) }; a.Points = _penPoints; }
        if (tool == ToolKind.Number) a.Text = AnnotationMath.NextNumber(_owner.EditHistory.Current).ToString();
        _drawing = a;
        _owner.AddEditAnnotation(a);
    }

    private void UpdateAnnotation(Annotation original, Point p)
    {
        var a = original;
        var (nx, ny) = NormalizePoint(p);
        if (a.Kind == ToolKind.Pen) { _penPoints.Add(new AnnotationPoint(nx, ny)); a.Points = _penPoints; }
        else { a.X2 = nx; a.Y2 = ny; }
        _drawing = a;
        _owner.ReplaceEditAnnotation(a);
    }

    private void FinishAnnotation(Annotation original, Point p)
    {
        var a = original;
        var (nx, ny) = NormalizePoint(p);
        if (a.Kind == ToolKind.Pen) a.Points = _penPoints;
        else { a.X2 = nx; a.Y2 = ny; }
        _drawing = null;
        _penPoints = new List<AnnotationPoint>();
        var b = a.Bounds;
        if (a.Kind != ToolKind.Number && a.Kind != ToolKind.Pen && b.MaxX - b.MinX < 0.005 && b.MaxY - b.MinY < 0.005)
            _owner.UndoEdit();
        else
            _owner.ReplaceEditAnnotation(a);
    }

    private TextBox? _textBox;
    private Annotation? _textAnnotation;

    private void StartText(Point p, double nx, double ny)
    {
        _textAnnotation = new Annotation(ToolKind.Text, nx, ny, nx, ny, _owner.DrawingColor, 1, "", 18);
        var tb = new TextBox
        {
            Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
            ForeColor = AnnotationRenderer.ToColor(_owner.DrawingColor),
            BackColor = Color.FromArgb(40, 255, 255, 255),
            BorderStyle = BorderStyle.FixedSingle,
            Bounds = new Rectangle(p.X, p.Y, Math.Max(120, _imageRect.Right - p.X), 28),
        };
        _textBox = tb;
        Controls.Add(tb);
        tb.BringToFront();
        tb.Focus();
        tb.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { CommitText(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { tb.Text = ""; CommitText(); e.SuppressKeyPress = true; }
        };
        tb.LostFocus += (_, _) => CommitText();
    }

    private void CommitText()
    {
        if (_textBox == null) return;
        var text = _textBox.Text.Trim();
        _textBox.Dispose();
        _textBox = null;
        if (!string.IsNullOrEmpty(text) && _textAnnotation != null)
        {
            _textAnnotation.Text = text;
            _owner.AddEditAnnotation(_textAnnotation);
        }
        _textAnnotation = null;
        Focus();
    }
}