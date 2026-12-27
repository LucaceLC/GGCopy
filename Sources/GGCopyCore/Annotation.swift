import Foundation

/// Vector annotation shapes drawn on top of the screenshot.
/// Coordinates are in image pixel space (not screen points) so export is resolution-independent.
public enum ToolKind: String, Codable, CaseIterable, Sendable {
    case rect, ellipse, arrow, line, pen, mosaic, text, number, highlight
    public var label: String {
        switch self {
        case .rect: return "矩形"
        case .ellipse: return "椭圆"
        case .arrow: return "箭头"
        case .line: return "直线"
        case .pen: return "画笔"
        case .mosaic: return "马赛克"
        case .text: return "文字"
        case .number: return "序号"
        case .highlight: return "高亮"
        }
    }
    public var isShape: Bool { self != .text }
}

public struct AnnotationColor: Codable, Equatable, Sendable {
    public var r: Double, g: Double, b: Double, a: Double
    public init(r: Double, g: Double, b: Double, a: Double = 1) { self.r = r; self.g = g; self.b = b; self.a = a }
    public init(hex: UInt32, a: Double = 1) {
        self.r = Double((hex >> 16) & 0xFF) / 255
        self.g = Double((hex >> 8) & 0xFF) / 255
        self.b = Double(hex & 0xFF) / 255
        self.a = a
    }
    public static let red = AnnotationColor(r: 1, g: 0.2, b: 0.2)
    public static let green = AnnotationColor(r: 0.2, g: 0.8, b: 0.3)
    public static let blue = AnnotationColor(r: 0.2, g: 0.5, b: 1)
    public static let yellow = AnnotationColor(r: 1, g: 0.85, b: 0.1)
    public static let black = AnnotationColor(r: 0, g: 0, b: 0)
    public static let white = AnnotationColor(r: 1, g: 1, b: 1)

    /// 16 common colors (2 rows x 8) for the toolbar swatch grid.
    public static let palette: [AnnotationColor] = [
        .init(hex: 0x000000), .init(hex: 0x48484A), .init(hex: 0x8E8E93), .init(hex: 0xC7C7CC),
        .init(hex: 0xFFFFFF),
        .init(hex: 0xFF3B30), .init(hex: 0xFF9500), .init(hex: 0xFFCC00), .init(hex: 0x34C759),
        .init(hex: 0x00C7BE), .init(hex: 0x32ADE6), .init(hex: 0x007AFF), .init(hex: 0x5856D6),
        .init(hex: 0xAF52DE), .init(hex: 0xFF2D55), .init(hex: 0xA2845E),
    ]
}

public struct Annotation: Equatable, Codable, Sendable {
    public var id: UUID
    public var kind: ToolKind
    /// Normalized 0...1 in image space so resizing the window keeps shapes aligned.
    public var x1, y1, x2, y2: Double
    public var color: AnnotationColor
    public var strokeWidth: Double
    public var text: String
    public var fontSize: Double
    /// Rect/ellipse: draw translucent fill instead of outline only.
    public var filled: Bool
    /// For pen: polyline points normalized.
    public var points: [Point]

    public struct Point: Codable, Equatable, Sendable {
        public var x: Double, y: Double
        public init(x: Double, y: Double) { self.x = x; self.y = y }
    }

    public init(kind: ToolKind, x1: Double, y1: Double, x2: Double, y2: Double,
                color: AnnotationColor = .red, strokeWidth: Double = 3,
                text: String = "", fontSize: Double = 20, filled: Bool = false, points: [Point] = []) {
        self.id = UUID()
        self.kind = kind
        self.x1 = x1; self.y1 = y1; self.x2 = x2; self.y2 = y2
        self.color = color
        self.strokeWidth = strokeWidth
        self.text = text
        self.fontSize = fontSize
        self.filled = filled
        self.points = points
    }

    public var bounds: (minX: Double, minY: Double, maxX: Double, maxY: Double) {
        let xs = points.map(\.x) + [x1, x2]
        let ys = points.map(\.y) + [y1, y2]
        return (xs.min() ?? 0, ys.min() ?? 0, xs.max() ?? 0, ys.max() ?? 0)
    }
}

/// Undo/redo stack of annotation lists (snapshots).
public struct AnnotationHistory: Sendable {
    public private(set) var undoStack: [[Annotation]] = []
    public private(set) var redoStack: [[Annotation]] = []
    public private(set) var current: [Annotation] = []

    public init(annotations: [Annotation] = []) { current = annotations }

    public var canUndo: Bool { !undoStack.isEmpty }
    public var canRedo: Bool { !redoStack.isEmpty }

    /// Call before mutating `current`.
    public mutating func snapshot() {
        undoStack.append(current)
        redoStack.removeAll()
        if undoStack.count > 60 { undoStack.removeFirst() }
    }

    public mutating func record(_ annotations: [Annotation]) {
        snapshot()
        current = annotations
    }

    @discardableResult
    public mutating func undo() -> Bool {
        guard let previous = undoStack.popLast() else { return false }
        redoStack.append(current)
        current = previous
        return true
    }

    @discardableResult
    public mutating func redo() -> Bool {
        guard let next = redoStack.popLast() else { return false }
        undoStack.append(current)
        current = next
        return true
    }

    /// Replace an existing annotation in place (same id) without pushing an undo snapshot.
    public mutating func replace(_ annotation: Annotation) {
        guard let i = current.firstIndex(where: { $0.id == annotation.id }) else { return }
        current[i] = annotation
    }

    /// Append without snapshot (caller already snapshotted).
    public mutating func append(_ annotation: Annotation) { current.append(annotation) }

    public mutating func reset(_ annotations: [Annotation] = []) {
        undoStack.removeAll(); redoStack.removeAll(); current = annotations
    }
}

/// Numbering: next sequence number for "number" tool.
public func nextNumber(in annotations: [Annotation]) -> Int {
    (annotations.filter { $0.kind == .number }.compactMap { Int($0.text) }.max() ?? 0) + 1
}

/// Stroke width presets (points). `standard` is the default.
public enum StrokePreset: Double, CaseIterable, Sendable {
    case thin = 2
    case standard = 4
    case thick = 8
    case extraThick = 14

    public var label: String {
        switch self {
        case .thin: return "细"
        case .standard: return "标准"
        case .thick: return "粗"
        case .extraThick: return "特粗"
        }
    }
}
