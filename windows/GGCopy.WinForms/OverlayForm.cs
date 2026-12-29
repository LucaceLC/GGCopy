using System.Drawing;
using System.Drawing.Drawing2D;
using GGCopy.Core;

namespace GGCopy;

/// <summary>How the user finished a capture.</summary>
public enum FinishMode { Copy, Save, Pin, Ocr }

/// <summary>Result handed back to the app when the overlay closes.</summary>
public sealed record CaptureResult(Bitmap Image, SelectionRect ScreenRect, FinishMode Mode, IReadOnlyList<Annotation> Annotations);

/// <summary>
/// Full-screen overlay for region selection + annotation. Mirrors OverlayController/OverlayCanvas on macOS:
/// drag to select, auto window detection, magnifier, arrow-key nudge, Esc cancels, Enter copies, Ctrl+S saves,
/// "pin" nails the region in place. The overlay is a borderless top-most form per virtual desktop.
/// </summary>
internal sealed partial class OverlayForm : Form
{
    private readonly ScreenCaptureResult _capture;
    private readonly AppSettings _settings;
    private readonly Action<CaptureResult> _onFinish;
    private readonly Action _onCancel;

    // Model
    private SelectionRect _selection;
    private bool _selecting;
    private double _dragStartX, _dragStartY;
    private SelectionHandle? _activeHandle;
    private double _moveOriginX, _moveOriginY;
    private WindowCandidate? _hoverCandidate;
    private List<WindowCandidate> _candidates = new();
    private readonly AnnotationHistory _history = new();
    private ToolKind? _activeTool;
    private Annotation? _drawing;
    private List<AnnotationPoint> _penPoints = new();
    private double _mouseX, _mouseY;
    private bool _textEditing;
    private bool _closed;
    private Annotation? _textAnnotation;
    private readonly List<Annotation> _annotationsPreview = new();

    // Views
    private readonly OverlayCanvas _canvas;
    private MagnifierForm? _magnifier;
    private readonly SizeLabel _sizeLabel;
    private CaptureToolbar? _toolbar;
    private ToolPropertyBar? _propBar;

    private double DesktopWidth => _capture.PixelWidth;
    private double DesktopHeight => _capture.PixelHeight;

    private static readonly Color DimColor = Color.FromArgb(89, 0, 0, 0);

    public OverlayForm(ScreenCaptureResult capture, AppSettings settings,
        Action<CaptureResult> onFinish, Action onCancel)
    {
        _capture = capture;
        _settings = settings;
        _onFinish = onFinish;
        _onCancel = onCancel;

        // Virtual desktop in physical pixels. Form uses "pixel" coordinates via the virtual-screen origin.
        var vx = capture.OriginX; var vy = capture.OriginY;
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(vx, vy, capture.PixelWidth, capture.PixelHeight);
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.Black;
        DoubleBuffered = true;
        KeyPreview = true;

        _canvas = new OverlayCanvas(this)
        {
            Bounds = new Rectangle(0, 0, capture.PixelWidth, capture.PixelHeight)
        };
        Controls.Add(_canvas);

        _sizeLabel = new SizeLabel();
        _sizeLabel.Visible = false;
        _canvas.Controls.Add(_sizeLabel);

        ResumeLayout(false);

        if (settings.DetectWindows) _candidates = WindowDetector.GetCandidates();

        Load += (_, _) =>
        {
            // Keep the overlay on top of the taskbar and make sure it owns keyboard focus,
            // otherwise Enter/Esc/arrow keys go to whatever was focused before.
            TopMost = true;
            Foreground.Force(this);
            _canvas.Focus();
        };
        FormClosed += (_, _) =>
        {
            try { _magnifier?.Close(); } catch { }
            _capture.Dispose();   // free the full-screen bitmap as soon as the overlay goes away
        };
    }

    protected override bool ShowWithoutActivation => false;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW;      // no taskbar button / alt-tab clutter
            cp.ExStyle |= Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    // ----- Public API used by the app context ------------------------------------

    public bool HasSelection => !_selection.IsEmpty;
    public SelectionRect SelectedRect => _selection;

    /// <summary>
    /// Double-click inside the selection = copy it. Gives a keyboard-free path to confirm,
    /// which also helps when a third-party keyboard hook swallows synthetic input.
    /// </summary>
    public void ConfirmFromDoubleClick(double x, double y)
    {
        if (_closed || IsDisposed) return;
        if (_selection.IsEmpty) return;
        if (!_selection.Contains(x, y)) return;
        GGLog.Write("overlay confirm (double-click)");
        Confirm(copy: true);
    }

    public void SelectAll()
    {
        _selection = new SelectionRect(0, 0, DesktopWidth, DesktopHeight);
        RefreshChrome();
    }

    public void CancelFromOutside() => Cancel();

    private void Cancel()
    {
        if (_closed) return;
        _closed = true;
        GGLog.Write("overlay cancel");
        try { _magnifier?.Close(); } catch { }
        Close();
        _onCancel();
    }

    public void Confirm(bool copy = true, bool save = false, bool pin = false, bool ocr = false)
    {
        GGLog.Write($"overlay confirm copy={copy} save={save} pin={pin} sel={(int)_selection.Width}x{(int)_selection.Height}");
        if (_textEditing) CommitText();
        if (_selection.IsEmpty) return;
        var rect = _selection;
        var crop = _capture.ToCropRect(rect.X, rect.Y, rect.Width, rect.Height);
        if (crop.Width <= 0 || crop.Height <= 0) { Cancel(); return; }
        var output = RenderAnnotated(crop);
        var mode = pin ? FinishMode.Pin : save ? FinishMode.Save : ocr ? FinishMode.Ocr : FinishMode.Copy;
        var annotations = _history.Current.ToList();
        _closed = true;
        try { _magnifier?.Close(); } catch { }
        Close();
        _onFinish(new CaptureResult(output, rect, mode, annotations));
    }

    // ----- Rendering ------------------------------------------------------------

    private Bitmap RenderAnnotated(Rectangle crop)
    {
        var bmp = new Bitmap(crop.Width, crop.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(_capture.Bitmap, new Rectangle(0, 0, crop.Width, crop.Height), crop, GraphicsUnit.Pixel);
        }
        using var g2 = Graphics.FromImage(bmp);
        g2.SmoothingMode = SmoothingMode.AntiAlias;
        g2.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        AnnotationRenderer.Draw(g2, _history.Current,
            new RectangleF(0, 0, crop.Width, crop.Height), _capture.Bitmap, 1f);
        return bmp;
    }

    // ----- Painting (called by the canvas) --------------------------------------

    internal void PaintOverlay(Graphics g, Rectangle client)
    {
        // 1. Frozen screenshot
        g.DrawImage(_capture.Bitmap, new Rectangle(0, 0, _capture.PixelWidth, _capture.PixelHeight),
            new Rectangle(0, 0, _capture.PixelWidth, _capture.PixelHeight), GraphicsUnit.Pixel);

        // 2. Dim outside selection (or the whole screen when nothing is selected)
        using (var dim = new SolidBrush(DimColor))
        {
            if (_selection.IsEmpty)
            {
                g.FillRectangle(dim, 0, 0, _capture.PixelWidth, _capture.PixelHeight);
            }
            else
            {
                var r = SelectionToScreen(_selection);
                // Fill the four bands around the selection instead of allocating a Region:
                // Region owns a GDI handle and leaking one per Paint frame exhausts the quota.
                var full = new Rectangle(0, 0, _capture.PixelWidth, _capture.PixelHeight);
                g.FillRectangle(dim, full.X, full.Y, full.Width, Math.Max(0, r.Top - full.Top));                        // top
                g.FillRectangle(dim, full.X, r.Bottom, full.Width, Math.Max(0, full.Bottom - r.Bottom));                // bottom
                g.FillRectangle(dim, full.X, r.Top, Math.Max(0, r.Left - full.X), r.Height);                           // left
                g.FillRectangle(dim, r.Right, r.Top, Math.Max(0, full.Right - r.Right), r.Height);                     // right
            }
        }

        // 3. Hovered window highlight
        if ((_selection.IsEmpty || _selecting) && _hoverCandidate != null)
        {
            var f = _hoverCandidate.Frame;
            using var fill = new SolidBrush(Color.FromArgb(20, 255, 255, 255));
            g.FillRectangle(fill, (float)f.X, (float)f.Y, (float)f.Width, (float)f.Height);
            using var pen = new Pen(Color.FromArgb(230, 255, 255, 255), 1f);
            g.DrawRectangle(pen, (float)f.X, (float)f.Y, (float)f.Width, (float)f.Height);
        }

        if (!_selection.IsEmpty)
        {
            var r = SelectionToScreen(_selection);

            // Redraw the selected region un-dimmed
            g.DrawImage(_capture.Bitmap, r, r, GraphicsUnit.Pixel);

            // Border + handles
            using (var border = new Pen(Color.White, 1f)) g.DrawRectangle(border, r);
            using (var inner = new Pen(Color.FromArgb(64, 255, 255, 255), 1f))
                g.DrawRectangle(inner, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);

            foreach (var h in Enum.GetValues<SelectionHandle>().Where(h => h != SelectionHandle.Body))
            {
                var p = HandlePoint(h);
                g.FillEllipse(Brushes.White, p.X - 4, p.Y - 4, 8, 8);
                using var pen = new Pen(Color.FromArgb(51, 0, 0, 0), 1f);
                g.DrawEllipse(pen, p.X - 4, p.Y - 4, 8, 8);
            }

            // Annotations (mosaic samples the underlying screenshot)
            var cropRect = new Rectangle(r.X, r.Y, r.Width, r.Height);
            using var sub = PixelReader.Crop(_capture.Bitmap, cropRect);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            AnnotationRenderer.Draw(g, _history.Current, r, sub, 1f);
        }
    }

    private Rectangle SelectionToScreen(SelectionRect s) => new(
        (int)Math.Round(s.X), (int)Math.Round(s.Y), (int)Math.Round(s.Width), (int)Math.Round(s.Height));

    private Point HandlePoint(SelectionHandle h)
    {
        var r = _selection;
        return h switch
        {
            SelectionHandle.TopLeft => new Point((int)r.MinX, (int)r.MinY),
            SelectionHandle.Top => new Point((int)r.MidX, (int)r.MinY),
            SelectionHandle.TopRight => new Point((int)r.MaxX, (int)r.MinY),
            SelectionHandle.Left => new Point((int)r.MinX, (int)r.MidY),
            SelectionHandle.Right => new Point((int)r.MaxX, (int)r.MidY),
            SelectionHandle.BottomLeft => new Point((int)r.MinX, (int)r.MaxY),
            SelectionHandle.Bottom => new Point((int)r.MidX, (int)r.MaxY),
            SelectionHandle.BottomRight => new Point((int)r.MaxX, (int)r.MaxY),
            _ => new Point((int)r.MidX, (int)r.MidY)
        };
    }

    // ----- Chrome layout ---------------------------------------------------------

    internal void RefreshChrome()
    {
        _canvas.Invalidate();
        LayoutChrome();
    }

    // Guards against re-entrant layout: assigning Bounds raises SizeChanged/LocationChanged,
    // which used to walk straight back into layout and recurse until the stack blew.
    private bool _inLayout;
    private bool _inPropLayout;

    private void LayoutChrome()
    {
        if (_inLayout || _closed || IsDisposed) return;
        _inLayout = true;
        try { LayoutChromeCore(); }
        finally { _inLayout = false; }
    }

    private void LayoutChromeCore()
    {
        if (_selection.IsEmpty)
        {
            _toolbar?.Hide(); _toolbar = null;
            _propBar?.Hide(); _propBar = null;
            _sizeLabel.Visible = false;
            return;
        }

        _sizeLabel.Visible = true;
        _sizeLabel.Text = $"{(int)_selection.Width} × {(int)_selection.Height}   x:{(int)_selection.X} y:{(int)_selection.Y}";
        var labelSize = _sizeLabel.GetPreferredSize(new Size(int.MaxValue, 18));
        var labelY = (int)_selection.Y - 22;
        if (labelY < 0) labelY = (int)_selection.Y + 4;
        _sizeLabel.Bounds = new Rectangle((int)_selection.X, labelY, labelSize.Width + 12, 18);

        if (_toolbar == null)
        {
            _toolbar = new CaptureToolbar(this, _settings);
            _canvas.Controls.Add(_toolbar);
        }
        var tbSize = _toolbar.RequiredSize;
        var y = (int)(_selection.Y + _selection.Height) + 8;
        if (y + tbSize.Height > DesktopHeight - 4) y = (int)_selection.Y - tbSize.Height - 8;
        var x = (int)(_selection.X + _selection.Width) - tbSize.Width;
        x = Math.Max(4, Math.Min(x, (int)DesktopWidth - tbSize.Width - 4));
        var target = new Rectangle(x, Math.Max(4, y), tbSize.Width, tbSize.Height);
        if (_toolbar.Bounds != target) _toolbar.Bounds = target;
        _toolbar.Show();
        _toolbar.BringToFront();
        LayoutPropBar();
    }

    private void LayoutPropBar()
    {
        if (_propBar == null || _toolbar == null || _inPropLayout || _closed || IsDisposed) return;
        _inPropLayout = true;
        try
        {
            var gap = 5;
            var w = _propBar.Width;
            var y = _toolbar.Bottom + gap;
            if (y + _propBar.Height > DesktopHeight - 4) y = _toolbar.Top - _propBar.Height - gap;
            var x = Math.Max(4, Math.Min(_toolbar.Left, (int)DesktopWidth - w - 4));
            var target = new Rectangle(x, Math.Max(4, y), _propBar.Width, _propBar.Height);
            // Reassigning Bounds on every mouse move cascades layout through every child control.
            if (_propBar.Bounds != target) _propBar.Bounds = target;
        }
        finally { _inPropLayout = false; }
    }

    // ----- Property bar ----------------------------------------------------------

    private void ShowPropBar(ToolKind kind)
    {
        // Reuse the bar when the tool layout is unchanged; otherwise dispose the old one first.
        // The previous code only hid it, so every tool switch leaked a live ToolPropertyBar under
        // the canvas — dozens of controls later the recursive layout blew the stack (0xC00000FD).
        if (_propBar != null)
        {
            if (_propBar.Tool == kind)
            {
                _propBar.Show();
                _propBar.BringToFront();
                LayoutPropBar();
                return;
            }
            HidePropBar();
        }
        var bar = new ToolPropertyBar(this, _settings, kind);
        _canvas.Controls.Add(bar);
        _propBar = bar;
        bar.Show();
        bar.BringToFront();
        LayoutPropBar();
        GGLog.Write($"propBar shown for {kind}");
    }

    private void HidePropBar()
    {
        _propBar?.Hide();
        _propBar?.Dispose();
        _propBar = null;
    }

    public void SetColor(AnnotationColor c)
    {
        _settings.DefaultColor = c;
        _settings.Save();
        _toolbar?.RefreshColors();
    }

    public void SetStroke(double width)
    {
        _settings.DefaultStrokeWidth = width;
        _settings.Save();
    }

    public void ToggleFilled()
    {
        _settings.DefaultFilled = !_settings.DefaultFilled;
        _settings.Save();
    }

    public bool IsFilled => _settings.DefaultFilled;

    // ----- Tool selection --------------------------------------------------------

    public void BeginTool(ToolKind kind, bool showProps = true)
    {
        if (_activeTool == kind && showProps)
        {
            _activeTool = null;
            _toolbar?.SetActive(null);
            HidePropBar();
            return;
        }
        _activeTool = kind;
        _toolbar?.SetActive(kind);
        if (showProps) ShowPropBar(kind);
    }

    // ----- Mouse handling (called by the canvas) ----------------------------------

    internal void MouseDownAt(double x, double y)
    {
        if (_closed || IsDisposed) return;
        _mouseX = x; _mouseY = y;
        GGLog.Write($"overlay mouseDown ({(int)x},{(int)y}) selEmpty={_selection.IsEmpty} tool={_activeTool}");
        if (_textEditing) { CommitText(); return; }

        if (!_selection.IsEmpty)
        {
            var h = SelectionMath.HitTest(x, y, _selection);
            if (h != null && (h != SelectionHandle.Body || _activeTool == null))
            {
                _activeHandle = h;
                if (h == SelectionHandle.Body) { _moveOriginX = x; _moveOriginY = y; }
                return;
            }
            if (_activeTool != null && h == SelectionHandle.Body)
            {
                StartAnnotation(_activeTool.Value, x, y);
                return;
            }
        }

        // Clicked outside the selection: reset tool, start a new selection
        _activeTool = null;
        _toolbar?.SetActive(null);
        HidePropBar();
        _selecting = true;
        _dragStartX = x; _dragStartY = y;
        _selection = SelectionRect.Zero;
        RefreshChrome();
    }

    internal void MouseDraggedTo(double x, double y)
    {
        if (_closed || IsDisposed) return;
        _mouseX = x; _mouseY = y;
        if (_activeHandle != null)
        {
            if (_activeHandle == SelectionHandle.Body)
            {
                _selection = SelectionMath.Move(_selection, x - _moveOriginX, y - _moveOriginY,
                    new SelectionRect(0, 0, DesktopWidth, DesktopHeight));
                _moveOriginX = x; _moveOriginY = y;
            }
            else
            {
                _selection = SelectionMath.Resize(_selection, _activeHandle.Value, x, y);
            }
        }
        else if (_selecting)
        {
            var r = SelectionRect.FromAnchor(_dragStartX, _dragStartY, x, y);
            if (_settings.SnapToEdges)
                r = SelectionMath.Snap(r, new SelectionRect(0, 0, DesktopWidth, DesktopHeight), 6);
            _selection = r;
        }
        else if (!_selection.IsEmpty && _drawing != null)
        {
            UpdateDrawing(_drawing, x, y);
            _canvas.Invalidate();
            return;
        }
        _canvas.Invalidate();
        UpdateMagnifier(x, y);
        LayoutChrome();
    }

    internal void MouseUpAt(double x, double y)
    {
        if (_closed || IsDisposed) return;
        _mouseX = x; _mouseY = y;
        GGLog.Write($"overlay mouseUp ({(int)x},{(int)y}) selecting={_selecting}");
        if (_selecting)
        {
            _selecting = false;
            if (_selection.Width < SelectionRect.MinimumSize || _selection.Height < SelectionRect.MinimumSize)
            {
                _selection = _hoverCandidate?.Frame ?? SelectionRect.Zero;
            }
            _selection = _selection.Normalized;
        }
        _activeHandle = null;
        if (_drawing != null) CommitDrawing();
        RefreshChrome();
    }

    internal void MouseMovedTo(double x, double y)
    {
        if (_closed || IsDisposed) return;
        if (Math.Abs(x - _mouseX) < 0.5 && Math.Abs(y - _mouseY) < 0.5) return;   // same point, nothing to do
        _mouseX = x; _mouseY = y;
        _hoverCandidate = _settings.DetectWindows ? WindowDetector.At(x, y) : null;   // uses a short-lived cache
        if (!_selection.IsEmpty)
        {
            var h = SelectionMath.HitTest(x, y, _selection);
            _canvas.Cursor = h switch
            {
                SelectionHandle.Left or SelectionHandle.Right => Cursors.SizeWE,
                SelectionHandle.Top or SelectionHandle.Bottom => Cursors.SizeNS,
                SelectionHandle.TopLeft or SelectionHandle.BottomRight => Cursors.SizeNWSE,
                SelectionHandle.TopRight or SelectionHandle.BottomLeft => Cursors.SizeNESW,
                SelectionHandle.Body => Cursors.SizeAll,
                _ => Cursors.Cross
            };
        }
        else
        {
            _canvas.Cursor = Cursors.Cross;
        }
        if (_drawing != null) { UpdateDrawing(_drawing, x, y); _canvas.Invalidate(); }
        UpdateMagnifier(x, y);
        _canvas.Invalidate();
    }

    // ----- Drawing tools -------------------------------------------------------

    private (double, double) Normalize(double x, double y)
    {
        if (_selection.IsEmpty) return (0, 0);
        return ((x - _selection.X) / _selection.Width, (y - _selection.Y) / _selection.Height);
    }

    private void StartAnnotation(ToolKind kind, double x, double y)
    {
        if (kind == ToolKind.Text) { StartText(x, y); return; }
        var (nx, ny) = Normalize(x, y);
        var a = new Annotation(kind, nx, ny, nx, ny, _settings.DefaultColor, _settings.DefaultStrokeWidth, filled: _settings.DefaultFilled);
        if (kind == ToolKind.Pen) { _penPoints = new List<AnnotationPoint> { new(nx, ny) }; a.Points = _penPoints; }
        if (kind == ToolKind.Number)
        {
            a.Text = AnnotationMath.NextNumber(_history.Current).ToString();
            _history.Snapshot();
            _history.Append(a);
            _drawing = null;
            _canvas.Invalidate();
            return;
        }
        _history.Snapshot();
        _history.Append(a);
        _drawing = a;
        _canvas.Invalidate();
    }

    private void UpdateDrawing(Annotation original, double x, double y)
    {
        var a = original;
        var (nx, ny) = Normalize(x, y);
        if (a.Kind == ToolKind.Pen)
        {
            _penPoints.Add(new AnnotationPoint(nx, ny));
            a.Points = _penPoints;
        }
        else
        {
            a.X2 = nx; a.Y2 = ny;
        }
        _drawing = a;
        _history.Replace(a);
    }

    private void CommitDrawing()
    {
        _drawing = null;
        _canvas.Invalidate();
        LayoutChrome();
    }

    public void Undo() { _history.Undo(); _canvas.Invalidate(); }
    public void Redo() { _history.Redo(); _canvas.Invalidate(); }

    // ----- Text tool -----------------------------------------------------------

    private void StartText(double x, double y)
    {
        var (nx, ny) = Normalize(x, y);
        _textEditing = true;
        _textAnnotation = new Annotation(ToolKind.Text, nx, ny, nx, ny, _settings.DefaultColor, 1, "", 18);

        var tb = new TextBox
        {
            Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
            ForeColor = AnnotationRenderer.ToColor(_settings.DefaultColor),
            BackColor = Color.FromArgb(40, 255, 255, 255),
            BorderStyle = BorderStyle.FixedSingle,
            Bounds = new Rectangle((int)x, (int)y - 8, Math.Max(160, (int)(_selection.Width - (x - _selection.X))), 28),
            Tag = "ggcopy-text"
        };
        _canvas.Controls.Add(tb);
        tb.BringToFront();
        tb.Focus();
        _activeTextBox = tb;
        tb.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { CommitText(); e.Handled = true; e.SuppressKeyPress = true; }
            if (e.KeyCode == Keys.Escape) { tb.Text = ""; CommitText(); e.Handled = true; e.SuppressKeyPress = true; }
        };
        tb.LostFocus += (_, _) => { if (_textEditing) CommitText(); };
    }

    private TextBox? _activeTextBox;

    private void CommitText()
    {
        if (!_textEditing) return;
        _textEditing = false;
        var text = _activeTextBox?.Text.Trim() ?? "";
        _activeTextBox?.Dispose();
        _activeTextBox = null;
        if (!string.IsNullOrEmpty(text) && _textAnnotation != null)
        {
            _textAnnotation.Text = text;
            _history.Snapshot();
            _history.Append(_textAnnotation);
        }
        _textAnnotation = null;
        _canvas.Invalidate();
        _canvas.Focus();
    }

    // ----- Magnifier -----------------------------------------------------------

    private void UpdateMagnifier(double x, double y)
    {
        if (!_settings.ShowMagnifier || !(_selection.IsEmpty || _selecting))
        {
            if (_magnifier is { Visible: true }) _magnifier.Hide();
            return;
        }
        if (_magnifier == null)
        {
            _magnifier = new MagnifierForm();
            _magnifier.Owner = this;
        }
        var info = PixelReader.Read(_capture.Bitmap, (int)x, (int)y);
        _magnifier.Update(_capture.Bitmap, x, y, info, (int)_settings.MagnifierSize);
        if (!_magnifier.Visible) _magnifier.Show(this);
        var s = (int)_settings.MagnifierSize;
        var ox = (int)x + 18; var oy = (int)y + 18;
        if (ox + s > DesktopWidth) ox = (int)x - s - 18;
        if (oy + s + 20 > DesktopHeight) oy = (int)y - s - 38;
        _magnifier.Bounds = new Rectangle(Left + ox, Top + oy, s, s + 20);
        _magnifier.BringToFront();
    }

    // ----- Keyboard ------------------------------------------------------------

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (HandleKeyDown(e)) e.Handled = true;
    }

    internal bool HandleKeyDown(KeyEventArgs e)
    {
        if (_textEditing) return false; // let the TextBox handle typing (Enter/Esc handled in StartText)

        var ctrl = e.Control; var shift = e.Shift; var noMods = !ctrl && !shift && !e.Alt;
        switch (e.KeyCode)
        {
            case Keys.Escape:
                if (_propBar != null) { HidePropBar(); _activeTool = null; _toolbar?.SetActive(null); return true; }
                Cancel();
                return true;
            case Keys.Enter:
                if (!_selection.IsEmpty) Confirm(copy: true);
                return true;
            case Keys.C when ctrl && !_selection.IsEmpty:
                Confirm(copy: true);
                return true;
            case Keys.S when ctrl:
                if (!_selection.IsEmpty) Confirm(copy: false, save: true);
                return true;
            case Keys.Z when ctrl && !shift:
                Undo();
                return true;
            case Keys.Z when ctrl && shift:
                Redo();
                return true;
            case Keys.Y when ctrl:
                Redo();
                return true;
            case Keys.A when ctrl:
                SelectAll();
                return true;
            case Keys.Left:
            case Keys.Right:
                if (_selection.IsEmpty)
                {
                    BrowsePinHistory(backward: e.KeyCode == Keys.Left);
                    return true;
                }
                NudgeSelection(e.KeyCode == Keys.Left ? -1 : 1, 0, shift);
                return true;
            case Keys.Up:
            case Keys.Down:
                if (!_selection.IsEmpty) NudgeSelection(0, e.KeyCode == Keys.Up ? -1 : 1, shift);
                return true;
            case Keys.Space when _selection.IsEmpty && _hoverCandidate != null:
                _selection = _hoverCandidate.Frame;
                RefreshChrome();
                return true;
        }
        // Tool hotkeys 1-9 (no modifiers)
        if (noMods && (int)e.KeyCode is >= (int)Keys.D1 and <= (int)Keys.D9)
        {
            var n = (int)e.KeyCode - (int)Keys.D0;
            var kinds = ToolKindExtensions.ToolbarOrder;
            if (n >= 1 && n <= kinds.Length) { BeginTool(kinds[n - 1]); return true; }
        }
        if (noMods && (int)e.KeyCode is >= (int)Keys.NumPad1 and <= (int)Keys.NumPad9)
        {
            var n = (int)e.KeyCode - (int)Keys.NumPad0;
            var kinds = ToolKindExtensions.ToolbarOrder;
            if (n >= 1 && n <= kinds.Length) { BeginTool(kinds[n - 1]); return true; }
        }
        return false;
    }

    /// <summary>Snipaste-style history browse hook, wired by the app context.</summary>
    public Action<bool>? BrowseHistoryRequested { get; set; }

    private void BrowsePinHistory(bool backward) => BrowseHistoryRequested?.Invoke(backward);

    private void NudgeSelection(double dx, double dy, bool shift)
    {
        if (_selection.IsEmpty) return;
        var step = shift ? 10.0 : 1.0;
        _selection = SelectionMath.Move(_selection, dx * step, dy * step,
            new SelectionRect(0, 0, DesktopWidth, DesktopHeight));
        RefreshChrome();
    }
}