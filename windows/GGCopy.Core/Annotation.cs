using System.Text.Json.Serialization;

namespace GGCopy.Core;

/// <summary>Vector annotation shapes drawn on top of a screenshot. Coordinates are normalized 0..1 in image space.</summary>
public enum ToolKind
{
    Rect, Ellipse, Arrow, Line, Pen, Mosaic, Text, Number, Highlight
}

public static class ToolKindExtensions
{
    public static string Label(this ToolKind kind) => kind switch
    {
        ToolKind.Rect => "矩形",
        ToolKind.Ellipse => "椭圆",
        ToolKind.Arrow => "箭头",
        ToolKind.Line => "直线",
        ToolKind.Pen => "画笔",
        ToolKind.Mosaic => "马赛克",
        ToolKind.Text => "文字",
        ToolKind.Number => "序号",
        ToolKind.Highlight => "高亮",
        _ => kind.ToString()
    };

    public static bool IsShape(this ToolKind kind) => kind != ToolKind.Text;

    /// <summary>Toolbar order, index = hotkey number (1..9).</summary>
    public static readonly ToolKind[] ToolbarOrder =
    {
        ToolKind.Rect, ToolKind.Ellipse, ToolKind.Arrow, ToolKind.Line, ToolKind.Pen,
        ToolKind.Mosaic, ToolKind.Text, ToolKind.Number, ToolKind.Highlight
    };
}

public struct AnnotationColor : IEquatable<AnnotationColor>
{
    public double R { get; set; }
    public double G { get; set; }
    public double B { get; set; }
    public double A { get; set; }

    public AnnotationColor(double r, double g, double b, double a = 1)
    {
        R = r; G = g; B = b; A = a;
    }

    public static AnnotationColor FromHex(uint hex, double a = 1) => new(
        ((hex >> 16) & 0xFF) / 255.0,
        ((hex >> 8) & 0xFF) / 255.0,
        (hex & 0xFF) / 255.0,
        a);

    public bool Equals(AnnotationColor other) =>
        Math.Abs(R - other.R) < 1e-9 && Math.Abs(G - other.G) < 1e-9 &&
        Math.Abs(B - other.B) < 1e-9 && Math.Abs(A - other.A) < 1e-9;

    public override bool Equals(object? obj) => obj is AnnotationColor c && Equals(c);
    public override int GetHashCode() => HashCode.Combine(R, G, B, A);

    /// <summary>16 common colors (2 rows x 8) for the toolbar swatch grid. Mirrors the macOS palette.</summary>
    public static readonly AnnotationColor[] Palette =
    {
        FromHex(0x000000), FromHex(0x48484A), FromHex(0x8E8E93), FromHex(0xC7C7CC),
        FromHex(0xFFFFFF),
        FromHex(0xFF3B30), FromHex(0xFF9500), FromHex(0xFFCC00), FromHex(0x34C759),
        FromHex(0x00C7BE), FromHex(0x32ADE6), FromHex(0x007AFF), FromHex(0x5856D6),
        FromHex(0xAF52DE), FromHex(0xFF2D55), FromHex(0xA2845E),
    };

    /// <summary>Convenience: build from 0..255 channel bytes (what a color picker / hex string gives you).</summary>
    public static AnnotationColor FromBytes(byte r, byte g, byte b, double a = 1) => new(r / 255.0, g / 255.0, b / 255.0, a);

    public static AnnotationColor Red { get; } = new(1, 0.2, 0.2);
    public static AnnotationColor Green { get; } = new(0.2, 0.8, 0.3);
    public static AnnotationColor Blue { get; } = new(0.2, 0.5, 1);
    public static AnnotationColor Yellow { get; } = new(1, 0.85, 0.1);
    public static AnnotationColor Black { get; } = new(0, 0, 0);
    public static AnnotationColor White { get; } = new(1, 1, 1);
}

public struct AnnotationPoint
{
    public double X { get; set; }
    public double Y { get; set; }
    public AnnotationPoint(double x, double y) { X = x; Y = y; }
}

public sealed class Annotation
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ToolKind Kind { get; set; }

    /// <summary>Normalized 0..1 in image space so resizing the window keeps shapes aligned.</summary>
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }

    public AnnotationColor Color { get; set; } = AnnotationColor.Red;
    public double StrokeWidth { get; set; } = 3;
    public string Text { get; set; } = "";
    public double FontSize { get; set; } = 20;

    /// <summary>Rect/ellipse: draw translucent fill instead of outline only.</summary>
    public bool Filled { get; set; }

    /// <summary>For pen: polyline points normalized.</summary>
    public List<AnnotationPoint> Points { get; set; } = new();

    public Annotation() { }

    public Annotation(ToolKind kind, double x1, double y1, double x2, double y2,
        AnnotationColor? color = null, double strokeWidth = 3, string text = "",
        double fontSize = 20, bool filled = false, List<AnnotationPoint>? points = null)
    {
        Kind = kind;
        X1 = x1; Y1 = y1; X2 = x2; Y2 = y2;
        Color = color ?? AnnotationColor.Red;
        StrokeWidth = strokeWidth;
        Text = text;
        FontSize = fontSize;
        Filled = filled;
        Points = points ?? new List<AnnotationPoint>();
    }

    [JsonIgnore]
    public (double MinX, double MinY, double MaxX, double MaxY) Bounds
    {
        get
        {
            var xs = Points.Select(p => p.X).Concat(new[] { X1, X2 });
            var ys = Points.Select(p => p.Y).Concat(new[] { Y1, Y2 });
            return (xs.DefaultIfEmpty(0).Min(), ys.DefaultIfEmpty(0).Min(),
                    xs.DefaultIfEmpty(0).Max(), ys.DefaultIfEmpty(0).Max());
        }
    }

    public Annotation Clone() => new()
    {
        Id = Id, Kind = Kind, X1 = X1, Y1 = Y1, X2 = X2, Y2 = Y2,
        Color = Color, StrokeWidth = StrokeWidth, Text = Text, FontSize = FontSize,
        Filled = Filled, Points = Points.Select(p => new AnnotationPoint(p.X, p.Y)).ToList()
    };
}

/// <summary>Undo/redo stack of annotation lists (snapshots). Mirrors AnnotationHistory.swift.</summary>
public sealed class AnnotationHistory
{
    private readonly List<List<Annotation>> _undo = new();
    private readonly List<List<Annotation>> _redo = new();
    private List<Annotation> _current = new();

    public IReadOnlyList<Annotation> Current => _current;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Call before mutating <see cref="Current"/>.</summary>
    public void Snapshot()
    {
        _undo.Add(_current);
        _redo.Clear();
        if (_undo.Count > 60) _undo.RemoveAt(0);
    }

    public void Record(List<Annotation> annotations)
    {
        Snapshot();
        _current = annotations;
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var previous = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(_current);
        _current = previous;
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var next = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(_current);
        _current = next;
        return true;
    }

    /// <summary>Replace an existing annotation in place (same id) without pushing an undo snapshot.</summary>
    public bool Replace(Annotation annotation)
    {
        for (var i = 0; i < _current.Count; i++)
        {
            if (_current[i].Id == annotation.Id) { _current[i] = annotation; return true; }
        }
        return false;
    }

    /// <summary>Append without snapshot (caller already snapshotted).</summary>
    public void Append(Annotation annotation) => _current.Add(annotation);

    public void Reset(List<Annotation>? annotations = null)
    {
        _undo.Clear();
        _redo.Clear();
        _current = annotations ?? new List<Annotation>();
    }

    /// <summary>Snapshot of the current list for rendering.</summary>
    public List<Annotation> CloneCurrent() => _current.Select(a => a.Clone()).ToList();
}

public static class AnnotationMath
{
    /// <summary>Next sequence number for the "number" tool.</summary>
    public static int NextNumber(IEnumerable<Annotation> annotations) =>
        (annotations.Where(a => a.Kind == ToolKind.Number)
            .Select(a => int.TryParse(a.Text, out var n) ? n : (int?)null)
            .Where(n => n.HasValue).Select(n => n!.Value).DefaultIfEmpty(0).Max()) + 1;

    /// <summary>Stroke width presets in pixels. Standard is the default.</summary>
    public static readonly (string Label, double Width)[] StrokePresets =
    {
        ("细", 2), ("标准", 4), ("粗", 8), ("特粗", 14)
    };

    public const double DefaultStrokeWidth = 4;
}

/// <summary>A single undoable stroke in a pin editor — not used by the overlay, which stores normalized annotations.</summary>
public static class Geometry
{
    public static double Distance(double ax, double ay, double bx, double by) =>
        Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
}