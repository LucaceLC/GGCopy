import AppKit
import GGCopyCore

/// The full-screen view that forwards events to the controller and draws.
final class OverlayCanvas: NSView {
    weak var controller: OverlayController?

    override var isFlipped: Bool { true }   // top-left origin → matches our point coordinates
    override var acceptsFirstResponder: Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        controller?.draw(in: bounds)
    }

    override func mouseDown(with event: NSEvent) {
        window?.makeFirstResponder(self)
        controller?.mouseDown(at: point(event), modifiers: event.modifierFlags)
    }
    override func mouseDragged(with event: NSEvent) { controller?.mouseDragged(to: point(event)) }
    override func mouseUp(with event: NSEvent) { controller?.mouseUp(at: point(event)) }
    override func mouseMoved(with event: NSEvent) { controller?.mouseMoved(to: point(event)) }
    override func cursorUpdate(with event: NSEvent) { NSCursor.crosshair.set() }

    /// Local (flipped) coordinates == overlay points.
    private func point(_ e: NSEvent) -> (Double, Double) {
        let p = convert(e.locationInWindow, from: nil)
        return (Double(p.x), Double(p.y))
    }

    override func keyDown(with event: NSEvent) {
        if controller?.keyDown(event) == true { return }
        super.keyDown(with: event)
    }

    // Tool click = mouseUp without drag → handled in controller.mouseUp; here we route when a tool is active.
    override func rightMouseDown(with event: NSEvent) {
        controller?.cancel()
    }
}

/// Magnifier that shows zoomed pixels + RGB readout under the cursor.
final class MagnifierView: NSView {
    private var source: CGImage?
    private var scale: CGFloat = 2
    private var center: (Double, Double) = (0, 0)
    private var info: MagnifierInfo?
    private let zoom: CGFloat = 8
    private let label = NSTextField(labelWithString: "")

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        layer?.backgroundColor = NSColor.black.withAlphaComponent(0.8).cgColor
        layer?.borderWidth = 1
        layer?.borderColor = NSColor.white.withAlphaComponent(0.6).cgColor
        layer?.cornerRadius = 6
        label.font = .monospacedSystemFont(ofSize: 11, weight: .medium)
        label.textColor = .white
        label.isBezeled = false
        label.drawsBackground = false
        label.isEditable = false
        addSubview(label)
    }
    required init?(coder: NSCoder) { fatalError() }

    func update(capture: CGImage, scale: CGFloat, at p: (Double, Double), info: MagnifierInfo?, size: Double) {
        self.source = capture; self.scale = scale; self.center = p; self.info = info
        label.stringValue = info.map { "\($0.x), \($0.y)  \($0.hex)" } ?? ""
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let src = source else { return }
        let ctx = NSGraphicsContext.current!.cgContext
        let inset: CGFloat = 4
        let box = CGRect(x: inset, y: inset, width: bounds.width - inset * 2, height: bounds.height - 24 - inset)
        let cx = center.0 * Double(scale), cy = center.1 * Double(scale)
        // Source region: box / zoom (in image pixels)
        let sw = box.width / zoom, sh = box.height / zoom
        let srcRect = CGRect(x: cx - Double(sw) / 2, y: cy - Double(sh) / 2, width: Double(sw), height: Double(sh))
        ctx.saveGState()
        ctx.clip(to: box)
        ctx.interpolationQuality = .none
        if let patch = src.cropping(to: srcRect) {
            ctx.translateBy(x: 0, y: box.maxY + box.minY)
            ctx.scaleBy(x: 1, y: -1)
            ctx.draw(patch, in: box)
        }
        ctx.restoreGState()
        // Crosshair
        NSColor.white.withAlphaComponent(0.8).setStroke(); ctx.setLineWidth(1)
        ctx.move(to: CGPoint(x: box.midX, y: box.minY)); ctx.addLine(to: CGPoint(x: box.midX, y: box.maxY))
        ctx.move(to: CGPoint(x: box.minX, y: box.midY)); ctx.addLine(to: CGPoint(x: box.maxX, y: box.midY))
        ctx.strokePath()
        label.frame = CGRect(x: 6, y: bounds.height - 20, width: bounds.width - 12, height: 16)
    }

    override var isFlipped: Bool { true }
}

/// Cursor helper: sets system cursor per handle.
final class CursorTracker {
    private var current: NSCursor = .crosshair
    func set(_ c: NSCursor) { if c != current { current = c; c.set() } }
}
extension SelectionHandle {
    var cursor: NSCursor {
        switch self {
        case .topLeft, .bottomRight: return .crosshair   // macOS lacks resize-diagonal public cursor; use crosshair + our handles
        case .topRight, .bottomLeft: return .crosshair
        case .left, .right: return .resizeLeftRight
        case .top, .bottom: return .resizeUpDown
        case .body: return .openHand
        }
    }
}

/// Floating toolbar under the selection: tools, colors, stroke, undo/redo, copy/save/cancel.
final class ToolbarView: NSView {
    private weak var controller: OverlayController?
    private var settings: AppSettings
    private var toolButtons: [ToolKind: NSButton] = [:]
    private var swatches: [(AnnotationColor, NSButton)] = []

    /// Compact single row: 9 tools | undo/redo | cancel/pin/save/copy
    static let height: CGFloat = 40

    init(controller: OverlayController, settings: AppSettings) {
        self.controller = controller
        self.settings = settings
        var width: CGFloat = 8
        super.init(frame: NSRect(x: 0, y: 0, width: width, height: Self.height))
        wantsLayer = true
        layer?.backgroundColor = NSColor(calibratedRed: 0.97, green: 0.98, blue: 0.99, alpha: 0.96).cgColor
        layer?.cornerRadius = 10
        layer?.borderWidth = 1
        layer?.borderColor = NSColor(calibratedWhite: 0.0, alpha: 0.14).cgColor
        shadow = NSShadow()
        layer?.shadowColor = NSColor.black.withAlphaComponent(0.28).cgColor
        layer?.shadowOpacity = 1
        layer?.shadowRadius = 10
        layer?.shadowOffset = CGSize(width: 0, height: -2)
        build()
    }
    required init?(coder: NSCoder) { fatalError() }

    override var isFlipped: Bool { true }

    private func build() {
        var x: CGFloat = 8
        for k in [ToolKind.rect, .ellipse, .arrow, .line, .pen, .mosaic, .text, .number, .highlight] {
            let b = iconButton(symbol: symbol(for: k), tooltip: "\(k.label)（\(ToolKind.allCases.firstIndex(of: k)! + 1)）",
                               x: x, action: #selector(toolTapped(_:)))
            b.tag = ToolKind.allCases.firstIndex(of: k)!
            b.layer?.cornerRadius = 6
            toolButtons[k] = b
            x += 30
        }
        x += 8
        x += sep(at: x)
        let undo = textButton("↶", tip: "撤销 ⌘Z", x: x, action: #selector(undoTapped)); x += 28
        let redo = textButton("↷", tip: "重做 ⇧⌘Z", x: x, action: #selector(redoTapped)); x += 30
        x += sep(at: x)
        let cancel = textButton("✕", tip: "取消 Esc", x: x, action: #selector(cancelTapped), color: .systemRed); x += 28
        let pin = iconButton(symbol: "pin", tooltip: "贴图（直接钉到桌面）", x: x, action: #selector(pinTapped))
        pin.contentTintColor = NSColor(calibratedRed: 0.45, green: 0.22, blue: 0.0, alpha: 1)
        x += 30
        let ocr = iconButton(symbol: "doc.text.magnifyingglass", tooltip: "OCR 提取文字（复制）", x: x, action: #selector(ocrTapped))
        ocr.contentTintColor = .controlAccentColor
        x += 30
        let save = textButton("保存", tip: "另存为文件", x: x, action: #selector(saveTapped), color: .controlAccentColor, w: 34); x += 38
        let copy = textButton("复制", tip: "复制到剪贴板 Enter", x: x, action: #selector(copyTapped), color: .systemGreen, w: 34); x += 42
        frame.size = NSSize(width: x, height: Self.height)
    }

    @discardableResult
    private func sep(at x: CGFloat) -> CGFloat {
        let line = NSView(frame: NSRect(x: x, y: 8, width: 1, height: Self.height - 16))
        line.wantsLayer = true
        line.layer?.backgroundColor = NSColor(calibratedWhite: 0.0, alpha: 0.12).cgColor
        addSubview(line)
        return 8
    }

    private func iconButton(symbol name: String, tooltip: String, x: CGFloat, action: Selector) -> NSButton {
        let b = makeButton(frame: NSRect(x: x, y: 4, width: 28, height: 32), target: self, action: action)
        b.isBordered = false
        b.image = NSImage(systemSymbolName: name, accessibilityDescription: tooltip)
        b.image?.size = NSSize(width: 15, height: 15)
        b.contentTintColor = NSColor(calibratedWhite: 0.16, alpha: 1)
        b.toolTip = tooltip
        b.wantsLayer = true
        addSubview(b)
        return b
    }

    private func textButton(_ title: String, tip: String, x: CGFloat, action: Selector, color: NSColor = NSColor(calibratedWhite: 0.16, alpha: 1), w: CGFloat = 28) -> NSButton {
        let b = makeButton(frame: NSRect(x: x, y: 4, width: w, height: 32), target: self, action: action)
        b.isBordered = false
        b.title = title
        b.font = .systemFont(ofSize: 12, weight: .medium)
        b.contentTintColor = color
        b.toolTip = tip
        b.wantsLayer = true
        b.layer?.cornerRadius = 6
        addSubview(b)
        return b
    }

    private func symbol(for k: ToolKind) -> String {
        switch k {
        case .rect: return "square"
        case .ellipse: return "circle"
        case .arrow: return "arrow.up.right"
        case .line: return "line.diagonal"
        case .pen: return "pencil.tip"
        case .mosaic: return "checkerboard.rectangle"
        case .text: return "textformat"
        case .number: return "1.circle"
        case .highlight: return "highlighter"
        }
    }

    func setActive(_ k: ToolKind?) {
        for (kind, b) in toolButtons {
            b.layer?.backgroundColor = (kind == k) ? NSColor.controlAccentColor.withAlphaComponent(0.18).cgColor : .clear
            b.contentTintColor = (kind == k) ? .controlAccentColor : NSColor(calibratedWhite: 0.16, alpha: 1)
        }
    }

    func refreshColors() {
        for (_, b) in swatches { b.layer?.borderWidth = 1 }
    }

    @objc private func toolTapped(_ sender: NSButton) {
        controller?.toggleTool(ToolKind.allCases[sender.tag], anchor: sender)
    }
    @objc private func colorTapped(_ sender: NSButton) {
        guard let (c, _) = swatches.first(where: { $0.1 === sender }) else { return }
        controller?.setColor(c)
        for (k, b) in swatches { b.layer?.borderWidth = (k == c) ? 2 : 1 }
    }
    @objc private func strokeTapped(_ sender: NSButton) {
        guard let preset = StrokePreset(rawValue: Double(sender.tag)) else { return }
        controller?.setStroke(preset)
    }
    @objc private func fillTapped(_ sender: NSButton) { controller?.toggleFilled() }
    @objc private func undoTapped() { controller?.undo() }
    @objc private func redoTapped() { controller?.redo() }
    @objc private func cancelTapped() { controller?.cancel() }
    @objc private func pinTapped() { controller?.confirm(copy: false, save: false, pin: true) }
    @objc private func ocrTapped() { controller?.confirm(copy: false, save: false, ocr: true) }
    @objc private func saveTapped() { controller?.confirm(copy: false, save: true) }
    @objc private func copyTapped() { controller?.confirm(copy: true) }
}

/// Detects on-screen windows under the cursor for click-to-select.
enum WindowDetector {
    static func candidates() -> [WindowCandidate] {
        let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
        var out: [WindowCandidate] = []
        for w in list {
            guard let layer = w[kCGWindowLayer as String] as? Int, layer == 0,
                  let b = w[kCGWindowBounds as String] as? [String: CGFloat],
                  let x = b["X"], let y = b["Y"], let wdt = b["Width"], let hgt = b["Height"],
                  wdt > 40, hgt > 40 else { continue }
            // Skip our own windows
            if let owner = w[kCGWindowOwnerName as String] as? String, owner == "GGCopy" { continue }
            let title = w[kCGWindowName as String] as? String ?? ""
            out.append(WindowCandidate(frame: SelectionRect(x: Double(x), y: Double(y), width: Double(wdt), height: Double(hgt)),
                                       title: title, owner: w[kCGWindowOwnerName as String] as? String ?? ""))
        }
        return out.sorted { $0.frame.width * $0.frame.height < $1.frame.width * $1.frame.height }   // smallest first = topmost
    }

    static func candidate(at p: (Double, Double)) -> WindowCandidate? {
        candidates().first { $0.frame.contains(p.0, p.1) }
    }

    /// Snap selection edges to screen/window edges when within threshold.
    static func snap(_ r: SelectionRect, threshold: Double) -> SelectionRect {
        var out = r
        let screen = SelectionRect(x: 0, y: 0, width: NSScreen.screens.reduce(CGRect.zero) { $0.union($1.frame) }.width,
                                   height: NSScreen.screens.reduce(CGRect.zero) { $0.union($1.frame) }.height)
        let edgesX: [Double] = [0, screen.width]
        let edgesY: [Double] = [0, screen.height]
        if let nx = edgesX.min(by: { abs($0 - out.x) < abs($1 - out.x) }), abs(nx - out.x) < threshold { out.width += out.x - nx; out.x = nx }
        if let nx = edgesX.min(by: { abs($0 - out.maxX) < abs($1 - out.maxX) }), abs(nx - out.maxX) < threshold { out.width += nx - out.maxX }
        if let ny = edgesY.min(by: { abs($0 - out.y) < abs($1 - out.y) }), abs(ny - out.y) < threshold { out.height += out.y - ny; out.y = ny }
        if let ny = edgesY.min(by: { abs($0 - out.maxY) < abs($1 - out.maxY) }), abs(ny - out.maxY) < threshold { out.height += ny - out.maxY }
        return out
    }
}

/// Reads pixel colors from a CGImage.
enum PixelReader {
    static func read(_ image: CGImage, x: Int, y: Int) -> MagnifierInfo? {
        guard x >= 0, y >= 0, x < image.width, y < image.height else { return nil }
        guard let ctx = CGContext(data: nil, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4,
                                  space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        ctx.draw(image, in: CGRect(x: -CGFloat(x), y: -CGFloat(y), width: CGFloat(image.width), height: CGFloat(image.height)))
        guard let data = ctx.data else { return nil }
        let p = data.bindMemory(to: UInt8.self, capacity: 4)
        return MagnifierInfo(x: x, y: y, r: p[0], g: p[1], b: p[2])
    }
}

func makeButton(frame: NSRect, target: AnyObject?, action: Selector?) -> NSButton {
    let b = NSButton(frame: frame)
    b.target = target
    b.action = action
    return b
}
