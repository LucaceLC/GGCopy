using System.Drawing;
using System.Drawing.Drawing2D;
using GGCopy.Core;

namespace GGCopy;
/// <summary>
/// Two-row annotation toolbar shown below the pinned image (mirrors PinEditToolbar.swift).
/// Row 1: 9 drawing tools + undo/redo + cancel/done + OCR.
/// Row 2: 4 stroke dots + fill icon + 16 colors (2 rows x 8 columns). No text labels on tools.
/// </summary>
internal sealed class PinEditToolbar : Control
{
    private readonly PinnedImageForm _pin;
    private readonly AppSettings _settings;
    private readonly List<(ToolKind Kind, Rectangle Rect)> _tools = new();
    private readonly List<(string Key, Rectangle Rect)> _actions = new();
    private readonly List<(double Width, Rectangle Rect)> _strokes = new();
    private readonly List<(AnnotationColor Color, Rectangle Rect)> _swatches = new();
    private Rectangle? _fillRect;
    private readonly Color _ink = Color.FromArgb(40, 40, 40);
    private readonly Color _accent = Color.FromArgb(0, 122, 255);

    public PinEditToolbar(PinnedImageForm pin, AppSettings settings)
    {
        _pin = pin;
        _settings = settings;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(247, 250, 252);
        Cursor = Cursors.Hand;
        Height = 84;
        Width = ComputeLayout();
    }

    private int ComputeLayout()
    {
        _tools.Clear(); _actions.Clear(); _strokes.Clear(); _swatches.Clear();

        var x = 8;
        foreach (var k in ToolKindExtensions.ToolbarOrder)
        {
            _tools.Add((k, new Rectangle(x, 4, 28, 32)));
            x += 30;
        }
        x += 6 + 1 + 8;
        _actions.Add(("undo", new Rectangle(x, 4, 26, 32))); x += 26;
        _actions.Add(("redo", new Rectangle(x + 4, 4, 26, 32))); x += 30;
        x += 6 + 1 + 8;
        _actions.Add(("cancel", new Rectangle(x, 4, 34, 32))); x += 36;
        _actions.Add(("done", new Rectangle(x, 4, 34, 32))); x += 40;
        x += 1 + 8;
        _actions.Add(("ocr", new Rectangle(x, 4, 28, 32))); x += 30;
        var row1Width = x;

        var cx = 8;
        var dotSizes = new[] { 4, 7, 10, 14 };
        for (var i = 0; i < AnnotationMath.StrokePresets.Length; i++)
        {
            _strokes.Add((AnnotationMath.StrokePresets[i].Width, new Rectangle(cx, 44, 26, 30)));
            cx += 28;
        }
        _fillRect = new Rectangle(cx, 44, 28, 30);
        cx += 30 + 1 + 8;

        const int size = 16, gap = 4;
        for (var i = 0; i < AnnotationColor.Palette.Length; i++)
        {
            var row = i / 8; var col = i % 8;
            _swatches.Add((AnnotationColor.Palette[i], new Rectangle(cx + col * (size + gap), 40 + row * (size + gap), size, size)));
        }
        cx += 8 * size + 7 * gap + 8;
        return Math.Max(row1Width, cx);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = SizeLabel.RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), 10);
        using var bg = new SolidBrush(Color.FromArgb(247, 250, 252));
        g.FillPath(bg, path);
        using var border = new Pen(Color.FromArgb(36, 0, 0, 0), 1f);
        g.DrawPath(border, path);

        using var sep = new Pen(Color.FromArgb(31, 0, 0, 0), 1f);
        foreach (var sx in new[] { 8 + 9 * 30 + 3, _actions.First(a => a.Key == "cancel").Rect.X - 7, _actions.First(a => a.Key == "ocr").Rect.X - 5 })
            g.DrawLine(sep, sx, 8, sx, Height - 8);

        foreach (var (kind, rect) in _tools)
        {
            var selected = _pin.DrawingTool == kind;
            if (selected)
            {
                using var sb = new SolidBrush(Color.FromArgb(46, _accent));
                using var sp = SizeLabel.RoundedRect(rect, 6);
                g.FillPath(sb, sp);
            }
            ToolIcons.Draw(g, kind, rect, selected ? _accent : _ink);
        }

        foreach (var (key, rect) in _actions)
        {
            switch (key)
            {
                case "undo": ToolIcons.DrawUndo(g, rect, _ink); break;
                case "redo": ToolIcons.DrawRedo(g, rect, _ink); break;
                case "ocr": ToolIcons.DrawOcr(g, rect, _accent); break;
                case "cancel": DrawLabel(g, "取消", rect, Color.FromArgb(255, 59, 48)); break;
                case "done": DrawLabel(g, "完成", rect, Color.FromArgb(40, 205, 65)); break;
            }
        }

        var dotSizes = new[] { 4, 7, 10, 14 };
        for (var i = 0; i < _strokes.Count; i++)
        {
            var (w, rect) = _strokes[i];
            var on = Math.Abs(_pin.DrawingStroke - w) < 0.01;
            if (on)
            {
                using var sb = new SolidBrush(Color.FromArgb(46, _accent));
                using var sp = SizeLabel.RoundedRect(rect, 6);
                g.FillPath(sb, sp);
            }
            var d = dotSizes[i];
            using var dot = new SolidBrush(on ? _accent : Color.FromArgb(56, 56, 56));
            g.FillEllipse(dot, rect.X + (rect.Width - d) / 2f, rect.Y + (rect.Height - d) / 2f, d, d);
        }

        if (_fillRect != null)
        {
            var on = _pin.DrawingFilled;
            if (on)
            {
                using var sb = new SolidBrush(Color.FromArgb(41, _accent));
                using var sp = SizeLabel.RoundedRect(_fillRect.Value, 6);
                g.FillPath(sb, sp);
            }
            ToolIcons.DrawFill(g, _fillRect.Value, on, on ? _accent : Color.FromArgb(56, 56, 56), ToolKind.Rect);
        }

        foreach (var (color, rect) in _swatches)
        {
            var selected = color.Equals(_pin.DrawingColor);
            using var b = new SolidBrush(AnnotationRenderer.ToColor(color));
            using var sp = SizeLabel.RoundedRect(rect, 4);
            g.FillPath(b, sp);
            var light = color.R > 0.85 && color.G > 0.85 && color.B > 0.85;
            using var pen = new Pen(selected ? _accent : Color.FromArgb(light ? 77 : 41, 0, 0, 0), selected ? 2f : 1f);
            g.DrawPath(pen, sp);
        }
    }

    private static void DrawLabel(Graphics g, string text, Rectangle rect, Color color)
    {
        using var font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var b = new SolidBrush(color);
        g.DrawString(text, font, b, rect, sf);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        foreach (var (kind, rect) in _tools)
        {
            if (!rect.Contains(e.Location)) continue;
            _pin.DrawingTool = _pin.DrawingTool == kind ? null : kind;
            Invalidate();
            _pin.FocusContent();
            return;
        }
        foreach (var (key, rect) in _actions)
        {
            if (!rect.Contains(e.Location)) continue;
            switch (key)
            {
                case "undo": _pin.UndoEdit(); break;
                case "redo": _pin.RedoEdit(); break;
                case "ocr": _pin.RequestOcr?.Invoke(_pin); break;
                case "cancel": _pin.CancelEdit(); break;
                case "done": _pin.FinishEdit(); break;
            }
            return;
        }
        foreach (var (w, rect) in _strokes)
        {
            if (!rect.Contains(e.Location)) continue;
            _pin.DrawingStroke = w;
            Invalidate();
            return;
        }
        if (_fillRect != null && _fillRect.Value.Contains(e.Location))
        {
            _pin.DrawingFilled = !_pin.DrawingFilled;
            Invalidate();
            return;
        }
        foreach (var (color, rect) in _swatches)
        {
            if (!rect.Contains(e.Location)) continue;
            _pin.DrawingColor = color;
            Invalidate();
            return;
        }
    }

    private ToolTip? _tips;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _tips ??= new ToolTip { ShowAlways = true };
        string? tip = null;
        foreach (var (k, r) in _tools) if (r.Contains(e.Location)) { tip = k.Label(); break; }
        if (tip == null)
            foreach (var (k, r) in _actions)
                if (r.Contains(e.Location))
                {
                    tip = k switch
                    {
                        "undo" => "撤销 Ctrl+Z",
                        "redo" => "重做 Ctrl+Shift+Z",
                        "cancel" => "取消编辑 Esc",
                        "done" => "完成（烘焙标注）",
                        "ocr" => "OCR 提取文字",
                        _ => null
                    };
                    break;
                }
        if (tip == null)
            foreach (var (w, r) in _strokes) if (r.Contains(e.Location)) { tip = AnnotationMath.StrokePresets.First(p => Math.Abs(p.Width - w) < 0.01).Label; break; }
        if (tip == null && _fillRect?.Contains(e.Location) == true) tip = "切换填充";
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