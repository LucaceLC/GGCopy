using System.Drawing;
using System.Drawing.Drawing2D;
using GGCopy.Core;

namespace GGCopy;

/// <summary>
/// Secondary property strip anchored next to the main toolbar when a drawing tool is active.
/// Mirrors ToolPropertyBar.swift: [4 stroke dots] | [fill icon for rect/ellipse] | [16 color swatches 2x8], no text labels.
/// </summary>
internal sealed class ToolPropertyBar : Control
{
    private readonly OverlayForm _controller;
    private readonly AppSettings _settings;
    private readonly ToolKind _tool;

    /// <summary>The tool this property bar was built for (used to decide whether it can be reused).</summary>
    public ToolKind Tool => _tool;
    private readonly List<(double Width, Rectangle Rect)> _strokeButtons = new();
    private readonly List<(AnnotationColor Color, Rectangle Rect)> _swatches = new();
    private Rectangle? _fillRect;
    private readonly Color _ink = Color.FromArgb(40, 40, 40);
    private readonly Color _accent = Color.FromArgb(0, 122, 255);

    public ToolPropertyBar(OverlayForm controller, AppSettings settings, ToolKind tool)
    {
        _controller = controller;
        _settings = settings;
        _tool = tool;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(243, 247, 250);
        Height = 52;
        Cursor = Cursors.Hand;
        // Suspend layout while sizing: assigning Width raises SizeChanged, which otherwise
        // triggers a parent layout pass during construction.
        SuspendLayout();
        try
        {
            LayoutItems();
            Width = ComputeWidth();
        }
        finally { ResumeLayout(false); }
    }

    private int ComputeWidth()
    {
        var x = 10 + 4 * 30;
        if (_tool is ToolKind.Rect or ToolKind.Ellipse) x += 36;
        x += 6 + 1 + 9;
        x += 8 * 17 + 7 * 5 + 10;
        return x;
    }

    private void LayoutItems()
    {
        _strokeButtons.Clear();
        _swatches.Clear();
        _fillRect = null;
        var x = 10;
        var dotSizes = new[] { 4, 7, 11, 15 };
        for (var i = 0; i < AnnotationMath.StrokePresets.Length; i++)
        {
            _strokeButtons.Add((AnnotationMath.StrokePresets[i].Width, new Rectangle(x, 10, 28, 32)));
            x += 30;
        }
        if (_tool is ToolKind.Rect or ToolKind.Ellipse)
        {
            _fillRect = new Rectangle(x + 2, 10, 30, 32);
            x += 36;
        }
        x += 6 + 1 + 9;
        const int sw = 17, gap = 5;
        for (var i = 0; i < AnnotationColor.Palette.Length; i++)
        {
            var row = i / 8; var col = i % 8;
            _swatches.Add((AnnotationColor.Palette[i], new Rectangle(x + col * (sw + gap), 7 + row * (sw + gap), sw, sw)));
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = SizeLabel.RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), 10);
        using var bg = new SolidBrush(Color.FromArgb(243, 247, 250));
        g.FillPath(bg, path);
        using var border = new Pen(Color.FromArgb(36, 0, 0, 0), 1f);
        g.DrawPath(border, path);

        var dotSizes = new[] { 4, 7, 11, 15 };
        for (var i = 0; i < _strokeButtons.Count; i++)
        {
            var (width, rect) = _strokeButtons[i];
            var on = Math.Abs(_settings.DefaultStrokeWidth - width) < 0.01;
            if (on)
            {
                using var sb = new SolidBrush(Color.FromArgb(46, _accent));
                using var sp = SizeLabel.RoundedRect(rect, 7);
                g.FillPath(sb, sp);
            }
            var d = dotSizes[i];
            using var dot = new SolidBrush(on ? _accent : Color.FromArgb(46, 46, 46));
            g.FillEllipse(dot, rect.X + (rect.Width - d) / 2f, rect.Y + (rect.Height - d) / 2f, d, d);
        }

        if (_fillRect != null)
        {
            var on = _settings.DefaultFilled;
            if (on)
            {
                using var sb = new SolidBrush(Color.FromArgb(41, _accent));
                using var sp = SizeLabel.RoundedRect(_fillRect.Value, 7);
                g.FillPath(sb, sp);
            }
            ToolIcons.DrawFill(g, _fillRect.Value, on, on ? _accent : Color.FromArgb(56, 56, 56), _tool);
        }

        // separator
        var sepX = _fillRect != null ? _fillRect.Value.Right + 6 : _strokeButtons[^1].Rect.Right + 6;
        using var sep = new Pen(Color.FromArgb(31, 0, 0, 0), 1f);
        g.DrawLine(sep, sepX, 10, sepX, Height - 10);

        foreach (var (color, rect) in _swatches)
        {
            var selected = color.Equals(_settings.DefaultColor);
            using var b = new SolidBrush(AnnotationRenderer.ToColor(color));
            using var sp = SizeLabel.RoundedRect(rect, 4);
            g.FillPath(b, sp);
            var light = color.R > 0.85 && color.G > 0.85 && color.B > 0.85;
            using var pen = new Pen(selected ? _accent : Color.FromArgb(light ? 77 : 31, 0, 0, 0), selected ? 2f : 1f);
            g.DrawPath(pen, sp);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        foreach (var (width, rect) in _strokeButtons)
        {
            if (rect.Contains(e.Location))
            {
                _controller.SetStroke(width);
                Invalidate();
                return;
            }
        }
        if (_fillRect != null && _fillRect.Value.Contains(e.Location))
        {
            _controller.ToggleFilled();
            Invalidate();
            return;
        }
        foreach (var (color, rect) in _swatches)
        {
            if (rect.Contains(e.Location))
            {
                _controller.SetColor(color);
                Invalidate();
                return;
            }
        }
    }

    private ToolTip? _tips;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _tips ??= new ToolTip { ShowAlways = true };
        string? tip = null;
        foreach (var (w, r) in _strokeButtons) if (r.Contains(e.Location)) tip = AnnotationMath.StrokePresets.First(p => Math.Abs(p.Width - w) < 0.01).Label;
        if (tip == null && _fillRect != null && _fillRect.Value.Contains(e.Location)) tip = "切换填充 / 仅边框";
        if (tip == null)
            foreach (var (_, r) in _swatches) if (r.Contains(e.Location)) { tip = "颜色"; break; }
        _tips.SetToolTip(this, tip ?? "");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips?.Dispose();
        base.Dispose(disposing);
    }
}