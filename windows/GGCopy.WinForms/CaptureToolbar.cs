using System.Drawing;
using System.Drawing.Drawing2D;
using GGCopy.Core;

namespace GGCopy;

/// <summary>
/// Vector icons for the toolbar (drawn with GDI+ so no image resources are needed).
/// Mirrors the SF Symbols used on macOS: square, circle, arrow, line, pen, mosaic, text, number, highlighter.
/// </summary>
internal static class ToolIcons
{
    public static void Draw(Graphics g, ToolKind kind, Rectangle box, Color color)
    {
        var cx = box.X + box.Width / 2f; var cy = box.Y + box.Height / 2f;
        var s = Math.Min(box.Width, box.Height) / 2f - 2f;
        using var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);
        switch (kind)
        {
            case ToolKind.Rect:
                g.DrawRectangle(pen, cx - s, cy - s * 0.8f, s * 2, s * 1.6f);
                break;
            case ToolKind.Ellipse:
                g.DrawEllipse(pen, cx - s, cy - s * 0.8f, s * 2, s * 1.6f);
                break;
            case ToolKind.Arrow:
            {
                var from = new PointF(cx - s, cy + s * 0.7f);
                var to = new PointF(cx + s, cy - s * 0.7f);
                g.DrawLine(pen, from, to);
                var angle = MathF.Atan2(to.Y - from.Y, to.X - from.X);
                var head = 5f;
                var pts = new[]
                {
                    to,
                    new PointF(to.X + head * MathF.Cos(angle + MathF.PI * 0.82f), to.Y + head * MathF.Sin(angle + MathF.PI * 0.82f)),
                    new PointF(to.X + head * MathF.Cos(angle - MathF.PI * 0.82f), to.Y + head * MathF.Sin(angle - MathF.PI * 0.82f))
                };
                g.FillPolygon(brush, pts);
                break;
            }
            case ToolKind.Line:
                g.DrawLine(pen, cx - s, cy + s * 0.7f, cx + s, cy - s * 0.7f);
                break;
            case ToolKind.Pen:
            {
                // Pencil: body + tip
                var pts = new[]
                {
                    new PointF(cx - s, cy + s * 0.8f),
                    new PointF(cx + s * 0.6f, cy - s * 0.8f),
                    new PointF(cx + s, cy - s * 0.4f),
                    new PointF(cx - s * 0.4f, cy + s)
                };
                g.DrawPolygon(pen, pts);
                g.DrawLine(pen, cx - s, cy + s * 0.8f, cx + s * 0.6f, cy - s * 0.8f);
                break;
            }
            case ToolKind.Mosaic:
            {
                var cell = s / 2f;
                for (var i = 0; i < 4; i++)
                    for (var j = 0; j < 4; j++)
                    {
                        if ((i + j) % 2 == 0) continue;
                        g.FillRectangle(brush, cx - s + i * cell, cy - s + j * cell, cell, cell);
                    }
                g.DrawRectangle(pen, cx - s, cy - s, s * 2, s * 2);
                break;
            }
            case ToolKind.Text:
            {
                using var font = new Font("Segoe UI", s * 1.9f, FontStyle.Bold, GraphicsUnit.Pixel);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("T", font, brush, new RectangleF(box.X, box.Y - 1, box.Width, box.Height), sf);
                break;
            }
            case ToolKind.Number:
            {
                g.FillEllipse(brush, cx - s, cy - s, s * 2, s * 2);
                using var font = new Font("Segoe UI", s * 1.5f, FontStyle.Bold, GraphicsUnit.Pixel);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using var wb = new SolidBrush(Color.White);
                g.DrawString("1", font, wb, new RectangleF(box.X, box.Y - 1, box.Width, box.Height), sf);
                break;
            }
            case ToolKind.Highlight:
            {
                // Marker pen drawing a highlight stroke
                var pts = new[]
                {
                    new PointF(cx - s, cy + s * 0.6f), new PointF(cx + s * 0.2f, cy - s * 0.6f),
                    new PointF(cx + s * 0.7f, cy - s * 0.2f), new PointF(cx - s * 0.5f, cy + s)
                };
                using var hl = new SolidBrush(Color.FromArgb(150, color));
                g.FillPolygon(hl, pts);
                g.DrawPolygon(pen, pts);
                break;
            }
        }
    }

    public static void DrawUndo(Graphics g, Rectangle box, Color color)
    {
        using var pen = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var cx = box.X + box.Width / 2f; var cy = box.Y + box.Height / 2f; var r = Math.Min(box.Width, box.Height) / 3f;
        g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, 200, 250);
        var angle = 200 + 250;
        var tip = new PointF(cx + r * MathF.Cos(angle * MathF.PI / 180f), cy + r * MathF.Sin(angle * MathF.PI / 180f));
        using var headBrush = new SolidBrush(color);
        g.FillPolygon(headBrush, new[] { tip, new PointF(tip.X - 4, tip.Y - 1), new PointF(tip.X - 1, tip.Y - 5) });
    }

    public static void DrawRedo(Graphics g, Rectangle box, Color color)
    {
        var state = g.Save();
        g.TranslateTransform(box.X + box.Width / 2f, box.Y + box.Height / 2f);
        g.ScaleTransform(-1, 1);
        g.TranslateTransform(-(box.X + box.Width / 2f), -(box.Y + box.Height / 2f));
        DrawUndo(g, box, color);
        g.Restore(state);
    }

    /// <summary>Black pushpin (macOS `pin` SF Symbol): round cap, flared body, thin needle.</summary>
    public static void DrawPin(Graphics g, Rectangle box, Color color)
    {
        using var pen = new Pen(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var b = new SolidBrush(color);
        var cx = box.X + box.Width / 2f;
        var cy = box.Y + box.Height / 2f;
        var s = Math.Min(box.Width, box.Height) / 2f - 3f;
        var headR = s * 0.62f;
        var headY = cy - s * 0.55f;

        // Cap (slightly wider than the body, like a real pushpin)
        g.FillEllipse(b, cx - headR, headY - headR * 0.62f, headR * 2, headR * 1.24f);
        // Body: a tapered trapezoid from under the cap down to the needle
        var topHalf = s * 0.40f;
        var botHalf = s * 0.10f;
        var bodyTop = headY + headR * 0.30f;
        var bodyBot = cy + s * 0.42f;
        using (var body = new GraphicsPath())
        {
            body.AddPolygon(new[]
            {
                new PointF(cx - topHalf, bodyTop),
                new PointF(cx + topHalf, bodyTop),
                new PointF(cx + botHalf, bodyBot),
                new PointF(cx - botHalf, bodyBot),
            });
            body.CloseFigure();
            g.FillPath(b, body);
        }
        // Needle
        g.DrawLine(pen, cx, bodyBot - 0.5f, cx, cy + s * 0.98f);
    }

    public static void DrawOcr(Graphics g, Rectangle box, Color color)
    {
        using var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round };
        var cx = box.X + box.Width / 2f; var cy = box.Y + box.Height / 2f; var s = Math.Min(box.Width, box.Height) / 2f - 3f;
        g.DrawLine(pen, cx - s * 0.8f, cy - s * 0.4f, cx + s * 0.4f, cy - s * 0.4f);
        g.DrawLine(pen, cx - s * 0.8f, cy, cx + s * 0.4f, cy);
        g.DrawLine(pen, cx - s * 0.8f, cy + s * 0.4f, cx - s * 0.1f, cy + s * 0.4f);
        g.DrawEllipse(pen, cx + s * 0.1f, cy + s * 0.05f, s * 0.9f, s * 0.9f);
        g.DrawLine(pen, cx + s * 0.85f, cy + s * 0.8f, cx + s * 1.1f, cy + s * 1.05f);
    }

    public static void DrawFill(Graphics g, Rectangle box, bool filled, Color color, ToolKind kind)
    {
        using var pen = new Pen(color, 1.6f);
        using var b = new SolidBrush(Color.FromArgb(filled ? 170 : 0, color));
        var cx = box.X + box.Width / 2f; var cy = box.Y + box.Height / 2f; var s = Math.Min(box.Width, box.Height) / 2f - 5f;
        var rect = new RectangleF(cx - s, cy - s, s * 2, s * 2);
        if (kind == ToolKind.Ellipse)
        {
            if (filled) g.FillEllipse(b, rect);
            g.DrawEllipse(pen, rect);
        }
        else
        {
            if (filled) g.FillRectangle(b, rect);
            g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
        }
    }
}

/// <summary>
/// Floating toolbar under the selection: 9 tools | undo/redo | cancel/pin/ocr | save/copy.
/// Light frosted appearance like the macOS ToolbarView. No text labels on tool buttons.
/// </summary>
internal sealed class CaptureToolbar : Control
{
    private readonly OverlayForm _controller;
    private readonly AppSettings _settings;
    private ToolKind? _active;
    private readonly Dictionary<ToolKind, Rectangle> _toolRects = new();
    private readonly List<(string Key, Rectangle Rect, string Tip)> _buttons = new();
    private readonly Color _ink = Color.FromArgb(40, 40, 40);
    private readonly Color _accent = Color.FromArgb(0, 122, 255);
    /// <summary>Pin icon colour: solid black, matching the macOS `pin` glyph.</summary>
    private static readonly Color PinColor = Color.FromArgb(24, 24, 24);

    public Size RequiredSize { get; }

    public CaptureToolbar(OverlayForm controller, AppSettings settings)
    {
        _controller = controller;
        _settings = settings;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.FromArgb(245, 247, 250);
        Height = 40;
        Cursor = Cursors.Hand;

        var x = 8;
        foreach (var k in ToolKindExtensions.ToolbarOrder)
        {
            _toolRects[k] = new Rectangle(x, 4, 28, 32);
            _buttons.Add(($"tool:{k}", _toolRects[k], $"{k.Label()}（{Array.IndexOf(ToolKindExtensions.ToolbarOrder, k) + 1}）"));
            x += 30;
        }
        x += 8 + 1 + 8; // separator
        AddText("↶", "撤销 Ctrl+Z", ref x, 28, _ink);
        AddText("↷", "重做 Ctrl+Shift+Z", ref x, 30, _ink);
        x += 1 + 8;
        AddText("✕", "取消 Esc", ref x, 28, Color.FromArgb(255, 59, 48));
        AddIcon("pin", "贴图（直接钉到桌面）", ref x, PinColor);
        AddIcon("ocr", "OCR 提取文字（复制）", ref x, _accent);
        AddText("保存", "另存为文件", ref x, 34, _accent);
        AddText("复制", "复制到剪贴板 Enter", ref x, 34, Color.FromArgb(52, 199, 89));
        x += 8;
        RequiredSize = new Size(x, 40);
        Size = RequiredSize;
    }

    private void AddText(string text, string tip, ref int x, int w, Color color)
    {
        _buttons.Add(($"text:{text}", new Rectangle(x, 4, w, 32), tip));
        x += w + 4;
    }

    private void AddIcon(string icon, string tip, ref int x, Color color)
    {
        _buttons.Add(($"icon:{icon}", new Rectangle(x, 4, 28, 32), tip));
        x += 30;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = SizeLabel.RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), 10);
        using var bg = new SolidBrush(Color.FromArgb(245, 247, 250));
        g.FillPath(bg, path);
        using var border = new Pen(Color.FromArgb(36, 0, 0, 0), 1f);
        g.DrawPath(border, path);

        // separators
        using var sep = new Pen(Color.FromArgb(31, 0, 0, 0), 1f);
        var sepX = 8 + 9 * 30 + 4;
        g.DrawLine(sep, sepX, 8, sepX, Height - 8);
        sepX = _buttons.First(b => b.Key == "text:保存").Rect.X - 6;
        g.DrawLine(sep, sepX, 8, sepX, Height - 8);

        foreach (var (key, rect, tip) in _buttons)
        {
            var isHover = rect.Contains(PointToClient(MousePosition));
            if (isHover)
            {
                using var hb = new SolidBrush(Color.FromArgb(22, 0, 0, 0));
                using var hp = SizeLabel.RoundedRect(rect, 6);
                g.FillPath(hb, hp);
            }
            if (key.StartsWith("tool:"))
            {
                var kind = Enum.Parse<ToolKind>(key[5..]);
                var selected = _active == kind;
                if (selected)
                {
                    using var sb = new SolidBrush(Color.FromArgb(46, _accent));
                    using var sp = SizeLabel.RoundedRect(rect, 6);
                    g.FillPath(sb, sp);
                }
                ToolIcons.Draw(g, kind, rect, selected ? _accent : _ink);
            }
            else if (key == "icon:pin") ToolIcons.DrawPin(g, rect, PinColor);
            else if (key == "icon:ocr") ToolIcons.DrawOcr(g, rect, _accent);
            else
            {
                var text = key[5..];
                var color = text switch
                {
                    "✕" => Color.FromArgb(255, 59, 48),
                    "保存" => _accent,
                    "复制" => Color.FromArgb(40, 205, 65),
                    "↶" or "↷" => _ink,
                    _ => _ink
                };
                using var font = new Font("Microsoft YaHei UI", text is "保存" or "复制" ? 9f : 11f, FontStyle.Regular, GraphicsUnit.Point);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using var tb = new SolidBrush(color);
                if (text == "↶") ToolIcons.DrawUndo(g, rect, color);
                else if (text == "↷") ToolIcons.DrawRedo(g, rect, color);
                else g.DrawString(text, font, tb, rect, sf);
            }
        }
    }

    private ToolTip? _tips;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // Reuse one ToolTip: constructing one per mouse move leaked a native tooltip window each time.
        _tips ??= new ToolTip { ShowAlways = true };
        var tip = _buttons.FirstOrDefault(b => b.Rect.Contains(e.Location)).Tip;
        _tips.SetToolTip(this, tip ?? "");
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips?.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        foreach (var (key, rect, _) in _buttons)
        {
            if (!rect.Contains(e.Location)) continue;
            if (key.StartsWith("tool:"))
            {
                _controller.BeginTool(Enum.Parse<ToolKind>(key[5..]));
            }
            else if (key == "icon:pin") _controller.Confirm(copy: false, pin: true);
            else if (key == "icon:ocr") _controller.Confirm(copy: false, ocr: true);
            else if (key == "text:保存") _controller.Confirm(copy: false, save: true);
            else if (key == "text:复制") _controller.Confirm(copy: true);
            else if (key == "text:↶") _controller.Undo();
            else if (key == "text:↷") _controller.Redo();
            else if (key == "text:✕") _controller.CancelFromOutside();
            return;
        }
    }

    public void SetActive(ToolKind? kind)
    {
        _active = kind;
        Invalidate();
    }

    public void RefreshColors() { Invalidate(); }
}