namespace GGCopy.Core;

/// <summary>
/// Axis-aligned selection rectangle in screen coordinates (top-left origin, device pixels).
/// Pure logic, no UI dependency — mirrors Sources/GGCopyCore/Selection.swift.
/// </summary>
public struct SelectionRect : IEquatable<SelectionRect>
{
    public double X;
    public double Y;
    public double Width;
    public double Height;

    public SelectionRect(double x, double y, double width, double height)
    {
        X = x; Y = y; Width = width; Height = height;
    }

    public static SelectionRect Zero => default;

    public bool IsEmpty => Width < 1 || Height < 1;

    /// <summary>Normalize so width/height are always >= 0 regardless of drag direction.</summary>
    public SelectionRect Normalized => new(
        Width < 0 ? X + Width : X,
        Height < 0 ? Y + Height : Y,
        Math.Abs(Width),
        Math.Abs(Height));

    public static SelectionRect FromAnchor(double anchorX, double anchorY, double currentX, double currentY) => new(
        Math.Min(anchorX, currentX),
        Math.Min(anchorY, currentY),
        Math.Abs(currentX - anchorX),
        Math.Abs(currentY - anchorY));

    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2;
    public double MidY => Y + Height / 2;

    public bool Contains(double px, double py) => px >= MinX && px <= MaxX && py >= MinY && py <= MaxY;

    public SelectionRect ClampTo(SelectionRect bounds)
    {
        var nx = Math.Max(bounds.MinX, Math.Min(X, bounds.MaxX));
        var ny = Math.Max(bounds.MinY, Math.Min(Y, bounds.MaxY));
        var nw = Math.Min(Width, bounds.MaxX - nx);
        var nh = Math.Min(Height, bounds.MaxY - ny);
        return new SelectionRect(nx, ny, Math.Max(0, nw), Math.Max(0, nh));
    }

    /// <summary>Minimum size for a usable selection (device pixels).</summary>
    public const double MinimumSize = 2;

    public bool Equals(SelectionRect other) =>
        X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;
    public override bool Equals(object? obj) => obj is SelectionRect r && Equals(r);
    public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height);
}

/// <summary>The 8 resize handles around a selection + the body (move).</summary>
public enum SelectionHandle
{
    TopLeft, Top, TopRight,
    Left, Right,
    BottomLeft, Bottom, BottomRight,
    Body
}

public static class SelectionMath
{
    /// <summary>Returns the handle at a point, or null. <paramref name="tolerance"/> is hit-test slack in pixels.</summary>
    public static SelectionHandle? HitTest(double px, double py, SelectionRect rect, double tolerance = 6)
    {
        if (!rect.Contains(px, py) && !NearEdge(px, py, rect, tolerance)) return null;
        var l = Math.Abs(px - rect.MinX) <= tolerance;
        var r = Math.Abs(px - rect.MaxX) <= tolerance;
        var t = Math.Abs(py - rect.MinY) <= tolerance;
        var b = Math.Abs(py - rect.MaxY) <= tolerance;
        if (l && t) return SelectionHandle.TopLeft;
        if (r && t) return SelectionHandle.TopRight;
        if (l && b) return SelectionHandle.BottomLeft;
        if (r && b) return SelectionHandle.BottomRight;
        if (l) return SelectionHandle.Left;
        if (r) return SelectionHandle.Right;
        if (t) return SelectionHandle.Top;
        if (b) return SelectionHandle.Bottom;
        return SelectionHandle.Body;
    }

    private static bool NearEdge(double px, double py, SelectionRect r, double tol) =>
        px >= r.MinX - tol && px <= r.MaxX + tol && py >= r.MinY - tol && py <= r.MaxY + tol;

    /// <summary>Resizes a selection by dragging <paramref name="handle"/> to a point. Keeps the rect normalized.</summary>
    public static SelectionRect Resize(SelectionRect rect, SelectionHandle handle, double px, double py)
    {
        var minX = rect.MinX; var minY = rect.MinY; var maxX = rect.MaxX; var maxY = rect.MaxY;
        switch (handle)
        {
            case SelectionHandle.TopLeft: minX = px; minY = py; break;
            case SelectionHandle.Top: minY = py; break;
            case SelectionHandle.TopRight: maxX = px; minY = py; break;
            case SelectionHandle.Left: minX = px; break;
            case SelectionHandle.Right: maxX = px; break;
            case SelectionHandle.BottomLeft: minX = px; maxY = py; break;
            case SelectionHandle.Bottom: maxY = py; break;
            case SelectionHandle.BottomRight: maxX = px; maxY = py; break;
            case SelectionHandle.Body: break;
        }
        return new SelectionRect(Math.Min(minX, maxX), Math.Min(minY, maxY), Math.Abs(maxX - minX), Math.Abs(maxY - minY));
    }

    /// <summary>Moves a selection by a delta, clamped to bounds.</summary>
    public static SelectionRect Move(SelectionRect rect, double dx, double dy, SelectionRect bounds)
    {
        var nx = rect.X + dx; var ny = rect.Y + dy;
        if (nx < bounds.MinX) nx = bounds.MinX;
        if (ny < bounds.MinY) ny = bounds.MinY;
        if (nx + rect.Width > bounds.MaxX) nx = bounds.MaxX - rect.Width;
        if (ny + rect.Height > bounds.MaxY) ny = bounds.MaxY - rect.Height;
        return new SelectionRect(nx, ny, rect.Width, rect.Height);
    }

    /// <summary>Grows/shrinks by editing edges with arrow keys (pixel-precise).</summary>
    public static SelectionRect Nudge(SelectionRect rect, SelectionHandle handle, double dx, double dy)
    {
        var px = (handle is SelectionHandle.Left or SelectionHandle.TopLeft or SelectionHandle.BottomLeft)
            ? rect.MinX + dx : rect.MaxX + dx;
        var py = (handle is SelectionHandle.Top or SelectionHandle.TopLeft or SelectionHandle.TopRight)
            ? rect.MinY + dy : rect.MaxY + dy;
        return Resize(rect, handle, px, py);
    }

    /// <summary>Snap selection edges to the given screen bounds when within <paramref name="threshold"/>.</summary>
    public static SelectionRect Snap(SelectionRect r, SelectionRect screen, double threshold)
    {
        var x = r.X; var y = r.Y; var w = r.Width; var h = r.Height;
        double[] edgesX = { screen.MinX, screen.MaxX };
        double[] edgesY = { screen.MinY, screen.MaxY };
        foreach (var ex in edgesX)
        {
            if (Math.Abs(ex - x) < threshold) { w += x - ex; x = ex; }
            if (Math.Abs(ex - (x + w)) < threshold) { w += ex - (x + w); }
        }
        foreach (var ey in edgesY)
        {
            if (Math.Abs(ey - y) < threshold) { h += y - ey; y = ey; }
            if (Math.Abs(ey - (y + h)) < threshold) { h += ey - (y + h); }
        }
        return new SelectionRect(x, y, w, h);
    }
}

/// <summary>A top-level window candidate used for click-to-select and edge snapping.</summary>
public sealed record WindowCandidate(SelectionRect Frame, string Title, string Owner);

/// <summary>Pixel readout under the cursor for the magnifier.</summary>
public readonly record struct MagnifierInfo(int X, int Y, byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";
}