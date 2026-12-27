import Foundation

/// Axis-aligned selection rectangle in screen coordinates (top-left origin, points).
/// Kept as plain Doubles so the core has no AppKit dependency.
public struct SelectionRect: Equatable, Sendable {
    public var x: Double
    public var y: Double
    public var width: Double
    public var height: Double

    public init(x: Double, y: Double, width: Double, height: Double) {
        self.x = x; self.y = y; self.width = width; self.height = height
    }

    public static let zero = SelectionRect(x: 0, y: 0, width: 0, height: 0)

    public var isEmpty: Bool { width < 1 || height < 1 }

    /// Normalize so width/height are always >= 0 regardless of drag direction.
    public var normalized: SelectionRect {
        SelectionRect(
            x: width < 0 ? x + width : x,
            y: height < 0 ? y + height : y,
            width: abs(width),
            height: abs(height)
        )
    }

    /// Build a selection from an anchor point and a current point (drag).
    public static func from(anchor: (Double, Double), current: (Double, Double)) -> SelectionRect {
        SelectionRect(
            x: min(anchor.0, current.0),
            y: min(anchor.1, current.1),
            width: abs(current.0 - anchor.0),
            height: abs(current.1 - anchor.1)
        )
    }

    public var minX: Double { x }
    public var minY: Double { y }
    public var maxX: Double { x + width }
    public var maxY: Double { y + height }

    public func contains(_ px: Double, _ py: Double) -> Bool {
        px >= minX && px <= maxX && py >= minY && py <= maxY
    }

    public func clamp(to bounds: SelectionRect) -> SelectionRect {
        let nx = max(bounds.minX, min(x, bounds.maxX))
        let ny = max(bounds.minY, min(y, bounds.maxY))
        let nw = min(width, bounds.maxX - nx)
        let nh = min(height, bounds.maxY - ny)
        return SelectionRect(x: nx, y: ny, width: max(0, nw), height: max(0, nh))
    }

    /// Minimum size for a usable selection (points).
    public static let minimumSize: Double = 2
}

/// The 8 resize handles around a selection + the body (move).
public enum SelectionHandle: CaseIterable, Sendable {
    case topLeft, top, topRight
    case left, right
    case bottomLeft, bottom, bottomRight
    case body

    /// Returns the handle at a point, or nil. `tolerance` is hit-test slack in points.
    public static func at(point: (Double, Double), in rect: SelectionRect, tolerance: Double = 6) -> SelectionHandle? {
        let (px, py) = point
        guard rect.contains(px, py) || nearEdge(px, py, rect, tolerance) else { return nil }
        let l = abs(px - rect.minX) <= tolerance
        let r = abs(px - rect.maxX) <= tolerance
        let t = abs(py - rect.minY) <= tolerance
        let b = abs(py - rect.maxY) <= tolerance
        if l && t { return .topLeft }
        if r && t { return .topRight }
        if l && b { return .bottomLeft }
        if r && b { return .bottomRight }
        if l { return .left }
        if r { return .right }
        if t { return .top }
        if b { return .bottom }
        return .body
    }

    private static func nearEdge(_ px: Double, _ py: Double, _ r: SelectionRect, _ tol: Double) -> Bool {
        (px >= r.minX - tol && px <= r.maxX + tol && py >= r.minY - tol && py <= r.maxY + tol)
    }
}

/// Resizes a selection by dragging `handle` to `point`. Keeps rect normalized.
public func resize(_ rect: SelectionRect, handle: SelectionHandle, to point: (Double, Double)) -> SelectionRect {
    var minX = rect.minX, minY = rect.minY, maxX = rect.maxX, maxY = rect.maxY
    let (px, py) = point
    switch handle {
    case .topLeft:     minX = px; minY = py
    case .top:                  minY = py
    case .topRight:    maxX = px; minY = py
    case .left:        minX = px
    case .right:                maxX = px
    case .bottomLeft:  minX = px; maxY = py
    case .bottom:               maxY = py
    case .bottomRight: maxX = px; maxY = py
    case .body: break
    }
    return SelectionRect(x: min(minX, maxX), y: min(minY, maxY), width: abs(maxX - minX), height: abs(maxY - minY))
}

/// Moves a selection by a delta, clamped to screen bounds.
public func move(_ rect: SelectionRect, dx: Double, dy: Double, within bounds: SelectionRect) -> SelectionRect {
    var nx = rect.x + dx, ny = rect.y + dy
    if nx < bounds.minX { nx = bounds.minX }
    if ny < bounds.minY { ny = bounds.minY }
    if nx + rect.width > bounds.maxX { nx = bounds.maxX - rect.width }
    if ny + rect.height > bounds.maxY { ny = bounds.maxY - rect.height }
    return SelectionRect(x: nx, y: ny, width: rect.width, height: rect.height)
}

/// Grows/shrinks by editing edges with arrow keys (pixel-precise). Returns new rect + handle hit.
public func nudge(_ rect: SelectionRect, handle: SelectionHandle, dx: Double, dy: Double) -> SelectionRect {
    resize(rect, handle: handle, to: (handle == .left || handle == .topLeft || handle == .bottomLeft ? rect.minX + dx : rect.maxX + dx,
                                      handle == .top || handle == .topLeft || handle == .topRight ? rect.minY + dy : rect.maxY + dy))
}

/// Snaps a point to window edges if within `threshold`; returns candidate rects sorted by distance.
public struct WindowCandidate: Equatable, Sendable {
    public var frame: SelectionRect
    public var title: String
    public var owner: String
    public init(frame: SelectionRect, title: String, owner: String) {
        self.frame = frame; self.title = title; self.owner = owner
    }
}

public struct MagnifierInfo: Equatable, Sendable {
    public var x: Int
    public var y: Int
    public var r: UInt8
    public var g: UInt8
    public var b: UInt8
    public var hex: String { String(format: "#%02X%02X%02X", r, g, b) }
    public init(x: Int, y: Int, r: UInt8, g: UInt8, b: UInt8) {
        self.x = x; self.y = y; self.r = r; self.g = g; self.b = b
    }
}
