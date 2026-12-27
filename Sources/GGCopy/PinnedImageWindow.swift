import AppKit
import GGCopyCore

/// Floating screenshot. Every pin is an independent window, so multiple pins stack normally.
/// Space toggles in-place editing: the image remains visible and the toolbar appears directly
/// BELOW it in the same window. No child window is created or destroyed during editing.
final class PinnedImageWindow: NSWindow {
    private let settings: AppSettings
    private(set) var image: NSImage
    private var preEditFrame: CGRect = .zero
    private var mouseThrough = false

    var editHistory = AnnotationHistory()
    private(set) var isEditing = false
    private(set) var editingToolbar: PinEditToolbar?
    var drawingTool: ToolKind?
    var drawingColor: AnnotationColor = .red
    var drawingStroke: Double = StrokePreset.standard.rawValue
    var drawingFilled = false
    var onClose: ((PinnedImageWindow) -> Void)?
    var zoomLevel: CGFloat = 1

    init(image: NSImage, settings: AppSettings, overlayRect: CGRect? = nil) {
        self.settings = settings
        self.image = image
        let origin: CGPoint
        if let r = overlayRect, !NSScreen.screens.isEmpty {
            // Editor uses top-left desktop coordinates; AppKit window frames are bottom-left.
            let union = NSScreen.screens.reduce(CGRect.zero) { $0.union($1.frame) }
            origin = CGPoint(x: union.minX + r.minX, y: union.maxY - r.maxY)
        } else {
            let mouse = NSEvent.mouseLocation
            let screen = NSScreen.screens.first { $0.frame.contains(mouse) } ?? NSScreen.main
            let bounds = screen?.frame ?? CGRect(x: 0, y: 0, width: 1440, height: 900)
            origin = CGPoint(x: bounds.midX - image.size.width / 2,
                             y: bounds.midY - image.size.height / 2)
        }
        super.init(contentRect: CGRect(origin: origin, size: image.size),
                   styleMask: [.borderless], backing: .buffered, defer: false)
        isOpaque = false
        backgroundColor = .clear
        hasShadow = settings.pinShadow
        level = settings.pinAlwaysOnTop ? .floating : .normal
        isMovable = false
        isMovableByWindowBackground = false
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        animationBehavior = .none
        alphaValue = settings.pinOpacity
        contentView = PinContentView(image: image, owner: self)
        isReleasedWhenClosed = false
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    /// Borderless pin windows are allowed to extend beyond screen bounds,
    /// otherwise zooming past the screen size is silently clamped by AppKit.
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect {
        frameRect
    }

    func setZoom(_ requested: CGFloat, anchoredAt screenPoint: CGPoint? = nil) {
        guard !isEditing else { return }
        let next = max(0.1, min(10, requested))
        guard abs(next - zoomLevel) > 0.0001 else { return }
        let old = frame
        let newSize = NSSize(width: image.size.width * next, height: image.size.height * next)
        var newOrigin = CGPoint(x: old.midX - newSize.width / 2, y: old.midY - newSize.height / 2)
        if let point = screenPoint {
            let rx = (point.x - old.minX) / max(1, old.width)
            let ry = (point.y - old.minY) / max(1, old.height)
            newOrigin = CGPoint(x: point.x - newSize.width * rx, y: point.y - newSize.height * ry)
        }
        zoomLevel = next
        setFrame(NSRect(origin: newOrigin, size: newSize), display: true, animate: false)
    }

    func setOpacity(_ value: Double) { alphaValue = min(1, max(0.1, value)) }

    func toggleMouseThrough() {
        mouseThrough.toggle()
        ignoresMouseEvents = mouseThrough
        level = mouseThrough ? NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopIconWindow)))
                             : (settings.pinAlwaysOnTop ? .floating : .normal)
    }

    func toggleAlwaysOnTop() { level = level == .floating ? .normal : .floating }

    /// Swap the displayed image without resizing or moving the window.
    /// Used by Snipaste-style history browsing so the pin stays in place at the same size.
    func swapImageKeepFrame(_ newImage: NSImage) {
        image = newImage
        (contentView as? PinContentView)?.updateImage(newImage)
        // Keep zoomLevel untouched — window frame defines what is visible.
    }

    func replaceImage(_ newImage: NSImage) {
        let old = frame
        let width = max(1, old.width)
        let newSize = NSSize(width: width, height: width * newImage.size.height / max(1, newImage.size.width))
        image = newImage
        (contentView as? PinContentView)?.updateImage(newImage)
        setFrame(NSRect(origin: CGPoint(x: old.minX, y: old.maxY - newSize.height), size: newSize),
                 display: true, animate: false)
        zoomLevel = width / max(1, newImage.size.width)
    }

    // MARK: - In-place editing

    func toggleEditMode() { isEditing ? finishEdit() : beginEdit() }

    func beginEdit() {
        guard !isEditing, let view = contentView as? PinContentView else { return }
        isEditing = true
        editHistory.reset()
        drawingTool = nil
        preEditFrame = frame

        let bar = PinEditToolbar(pin: self, settings: settings)
        let gap: CGFloat = 6
        let stripHeight = bar.frame.height + gap
        let newWidth = max(frame.width, bar.frame.width)
        let newHeight = frame.height + stripHeight
        let newOrigin = CGPoint(x: frame.minX, y: frame.minY - stripHeight)
        // The image keeps its screen position; only the window grows downward.
        let toolbarRect = NSRect(x: 0, y: frame.height + gap, width: newWidth, height: bar.frame.height)
        view.enterEditMode(toolbar: bar, toolbarRect: toolbarRect)
        editingToolbar = bar
        setFrame(NSRect(origin: newOrigin, size: NSSize(width: newWidth, height: newHeight)),
                 display: true, animate: false)
        makeKeyAndOrderFront(nil)
        makeFirstResponder(view)
        GGLog.write("pin edit ON: embedded toolbar below image")
    }

    func finishEdit() {
        guard isEditing, let view = contentView as? PinContentView else { return }
        isEditing = false
        if let composited = renderComposite() { image = composited }
        view.updateImage(image)
        view.exitEditMode()
        editingToolbar = nil
        restoreFrame()
        editHistory.reset()
        makeFirstResponder(view)
        GGLog.write("pin edit DONE: annotations baked")
    }

    func cancelEdit() {
        guard isEditing, let view = contentView as? PinContentView else { return }
        isEditing = false
        // image still holds the pre-edit base, so cancelling simply discards history.
        view.exitEditMode()
        view.updateImage(image)
        editingToolbar = nil
        restoreFrame()
        editHistory.reset()
        makeFirstResponder(view)
        GGLog.write("pin edit CANCELLED")
    }

    private func restoreFrame() {
        if !preEditFrame.isEmpty {
            setFrame(preEditFrame, display: true, animate: false)
            preEditFrame = .zero
        }
    }

    func addEditAnnotation(_ annotation: Annotation) {
        guard isEditing else { return }
        editHistory.snapshot()
        editHistory.append(annotation)
        contentView?.needsDisplay = true
    }

    func replaceEditAnnotation(_ annotation: Annotation) {
        guard isEditing else { return }
        editHistory.replace(annotation)
        contentView?.needsDisplay = true
    }

    func undoEdit() {
        guard isEditing else { return }
        (contentView as? PinContentView)?.cancelDrawing()
        editHistory.undo()
        contentView?.needsDisplay = true
    }

    func redoEdit() {
        guard isEditing else { return }
        (contentView as? PinContentView)?.cancelDrawing()
        editHistory.redo()
        contentView?.needsDisplay = true
    }

    /// Base + current annotations at the base image's pixel resolution.
    func renderComposite() -> NSImage? {
        guard let baseCG = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return nil }
        let width = max(1, baseCG.width), height = max(1, baseCG.height)
        guard let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8,
                                  bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        ctx.draw(baseCG, in: CGRect(x: 0, y: 0, width: width, height: height))
        // Annotation coordinates are normalized in a top-left image coordinate system.
        ctx.translateBy(x: 0, y: CGFloat(height))
        ctx.scaleBy(x: 1, y: -1)
        let scale = CGFloat(width) / max(1, image.size.width)
        ctx.scaleBy(x: scale, y: scale)
        AnnotationRenderer.draw(editHistory.current, in: CGRect(origin: .zero, size: image.size),
                                ctx: ctx, mosaicSource: baseCG, imageScale: scale, isPreview: false)
        guard let output = ctx.makeImage() else { return nil }
        return NSImage(cgImage: output, size: image.size)
    }

    func closePin() {
        onClose?(self)
        orderOut(nil)
        close()
    }
}

/// Pin content view. Coordinates are top-left (flipped), matching AnnotationRenderer.
final class PinContentView: NSView {
    private var image: NSImage
    private weak var owner: PinnedImageWindow?
    private var editToolbar: PinEditToolbar?
    private var imageRect: CGRect = .zero
    private(set) var editing = false
    private var drawingAnnotation: Annotation?
    private var penPoints: [Annotation.Point] = []
    private var dragMode: DragMode = .none
    private var dragStartGlobal: CGPoint = .zero
    private var dragStartFrame: CGRect = .zero
    private let minimumResizeSize: CGFloat = 48
    private static var textCoordinatorKey: UInt8 = 0

    private enum DragMode { case none, move, left, right, top, bottom, corner }

    init(image: NSImage, owner: PinnedImageWindow) {
        self.image = image
        self.owner = owner
        super.init(frame: NSRect(origin: .zero, size: image.size))
        wantsLayer = true
        layer?.contentsGravity = .resize
    }
    required init?(coder: NSCoder) { fatalError() }

    override var acceptsFirstResponder: Bool { true }
    override var isFlipped: Bool { true }
    override var isOpaque: Bool { false }

    func updateImage(_ image: NSImage) {
        self.image = image
        needsDisplay = true
    }

    func enterEditMode(toolbar: PinEditToolbar, toolbarRect: CGRect) {
        editing = true
        imageRect = CGRect(origin: .zero, size: owner?.frame.size ?? image.size)
        editToolbar = toolbar
        addSubview(toolbar)
        toolbar.frame = toolbarRect
        dragMode = .none
        needsDisplay = true
        resetCursorRects()
    }

    func exitEditMode() {
        editing = false
        drawingAnnotation = nil
        penPoints = []
        editToolbar?.removeFromSuperview()
        editToolbar = nil
        needsDisplay = true
        resetCursorRects()
    }

    func cancelDrawing() {
        drawingAnnotation = nil
        penPoints = []
    }

    override func draw(_ dirtyRect: NSRect) {
        let rect = editing ? imageRect : bounds
        image.draw(in: rect, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
        if editing {
            NSColor.clear.setFill()
            CGRect(x: 0, y: imageRect.maxY, width: bounds.width,
                   height: max(0, bounds.height - imageRect.height)).fill()
            guard let pin = owner, let ctx = NSGraphicsContext.current?.cgContext else { return }
            let source = image.cgImage(forProposedRect: nil, context: nil, hints: nil)
            let scale = CGFloat(source?.width ?? 0) / max(1, rect.width)
            AnnotationRenderer.draw(pin.editHistory.current, in: rect, ctx: ctx,
                                    mosaicSource: source, imageScale: scale, isPreview: true)
        }
    }

    override func resetCursorRects() {
        if editing {
            addCursorRect(imageRect, cursor: .crosshair)
        } else {
            addCursorRect(bounds, cursor: .openHand)
        }
    }

    override func mouseMoved(with event: NSEvent) {
        guard !editing else { NSCursor.crosshair.set(); return }
        cursor(for: dragMode(at: convert(event.locationInWindow, from: nil))).set()
    }

    private func dragMode(at point: CGPoint) -> DragMode {
        let edge: CGFloat = 8
        let left = point.x <= edge
        let right = point.x >= bounds.maxX - edge
        let top = point.y <= edge
        let bottom = point.y >= bounds.maxY - edge
        if (left || right) && (top || bottom) { return .corner }
        if left { return .left }
        if right { return .right }
        if top { return .top }
        if bottom { return .bottom }
        return .move
    }

    private func cursor(for mode: DragMode) -> NSCursor {
        switch mode {
        case .left, .right: return .resizeLeftRight
        case .top, .bottom: return .resizeUpDown
        case .corner: return .crosshair
        default: return .openHand
        }
    }

    override func mouseDown(with event: NSEvent) {
        window?.makeKeyAndOrderFront(nil)
        window?.makeFirstResponder(self)
        if event.clickCount >= 2, !editing {
            GGLog.write("pin double-click close")
            owner?.closePin()
            return
        }
        let point = convert(event.locationInWindow, from: nil)
        if editing {
            guard imageRect.contains(point), let pin = owner, let tool = pin.drawingTool else { return }
            startAnnotation(tool, at: point, pin: pin)
            return
        }
        dragStartGlobal = NSEvent.mouseLocation
        dragStartFrame = window?.frame ?? .zero
        dragMode = dragMode(at: point)
    }

    override func mouseDragged(with event: NSEvent) {
        let point = convert(event.locationInWindow, from: nil)
        if editing {
            guard let pin = owner, let annotation = drawingAnnotation else { return }
            updateAnnotation(annotation, at: point, pin: pin)
            return
        }
        guard let window, dragMode != .none else { return }
        // Global screen coords are stable even while the window itself moves/resizes.
        let now = NSEvent.mouseLocation
        let dx = now.x - dragStartGlobal.x
        let dy = now.y - dragStartGlobal.y
        let f = dragStartFrame
        var new = f
        switch dragMode {
        case .move:
            new.origin = CGPoint(x: f.minX + dx, y: f.minY + dy)
        case .right:
            new.size.width = max(minimumResizeSize, f.width + dx)
        case .left:
            new.size.width = max(minimumResizeSize, f.width - dx)
            new.origin.x = f.maxX - new.width
        case .bottom:
            new.size.height = max(minimumResizeSize, f.height + dy)
        case .top:
            new.size.height = max(minimumResizeSize, f.height - dy)
            new.origin.y = f.maxY - new.height
        case .corner:
            new.size = NSSize(width: max(minimumResizeSize, f.width + dx),
                              height: max(minimumResizeSize, f.height + dy))
        case .none: break
        }
        window.setFrame(new, display: true, animate: false)
        owner?.zoomLevel = new.width / max(1, image.size.width)
    }

    override func mouseUp(with event: NSEvent) {
        if editing {
            guard let pin = owner, let annotation = drawingAnnotation else { return }
            finishAnnotation(annotation, at: convert(event.locationInWindow, from: nil), pin: pin)
            return
        }
        dragMode = .none
    }

    override func scrollWheel(with event: NSEvent) {
        guard !editing, let pin = owner else { return }
        pin.setZoom(pin.zoomLevel * (event.scrollingDeltaY > 0 ? 1.08 : 0.92),
                    anchoredAt: event.locationInWindow)
    }

    /// Trackpad pinch gesture zooms the pin around its own center point.
    /// Using the cursor as anchor makes the pin drift while pinching, so we
    /// ignore the anchor and keep the center fixed instead.
    override func magnify(with event: NSEvent) {
        guard !editing, let pin = owner else { return }
        pin.setZoom(pin.zoomLevel * (1 + event.magnification))
    }

    /// Double-tap on trackpad (smart zoom) resets the pin to 100%.
    override func smartMagnify(with event: NSEvent) {
        guard !editing, let pin = owner else { return }
        pin.setZoom(1, anchoredAt: event.locationInWindow)
    }

    override func keyDown(with event: NSEvent) {
        guard let pin = owner else { super.keyDown(with: event); return }
        if event.keyCode == 49 { pin.toggleEditMode(); return }
        if event.keyCode == 53 { pin.isEditing ? pin.cancelEdit() : pin.closePin(); return }
        let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        if event.keyCode == 6, flags == .command { pin.undoEdit(); return }
        if event.keyCode == 6, flags == [.command, .shift] { pin.redoEdit(); return }
        super.keyDown(with: event)
    }

    // MARK: - Annotation editing

    private func normalized(_ point: CGPoint) -> (Double, Double) {
        let rect = editing ? imageRect : bounds
        let x = (point.x - rect.minX) / max(1, rect.width)
        let y = (point.y - rect.minY) / max(1, rect.height)
        return (Double(max(0, min(1, x))), Double(max(0, min(1, y))))
    }

    private func startAnnotation(_ tool: ToolKind, at point: CGPoint, pin: PinnedImageWindow) {
        let n = normalized(point)
        if tool == .text { startText(at: point, normalized: n, pin: pin); return }
        var annotation = Annotation(kind: tool, x1: n.0, y1: n.1, x2: n.0, y2: n.1,
                                    color: pin.drawingColor, strokeWidth: pin.drawingStroke,
                                    filled: pin.drawingFilled)
        if tool == .pen { penPoints = [.init(x: n.0, y: n.1)]; annotation.points = penPoints }
        if tool == .number { annotation.text = String(nextNumber(in: pin.editHistory.current)) }
        drawingAnnotation = annotation
        // This append is what makes the toolbar tools visible and undoable.
        pin.addEditAnnotation(annotation)
    }

    private func updateAnnotation(_ original: Annotation, at point: CGPoint, pin: PinnedImageWindow) {
        var annotation = original
        let n = normalized(point)
        if annotation.kind == .pen {
            penPoints.append(.init(x: n.0, y: n.1))
            annotation.points = penPoints
        } else {
            annotation.x2 = n.0; annotation.y2 = n.1
        }
        drawingAnnotation = annotation
        pin.replaceEditAnnotation(annotation)
    }

    private func finishAnnotation(_ original: Annotation, at point: CGPoint, pin: PinnedImageWindow) {
        var annotation = original
        let n = normalized(point)
        if annotation.kind == .pen { annotation.points = penPoints }
        else { annotation.x2 = n.0; annotation.y2 = n.1 }
        drawingAnnotation = nil
        penPoints = []
        let bounds = annotation.bounds
        if annotation.kind != .number && annotation.kind != .pen &&
            bounds.maxX - bounds.minX < 0.005 && bounds.maxY - bounds.minY < 0.005 {
            pin.undoEdit()   // discard a zero-size click, not a real shape
        } else {
            pin.replaceEditAnnotation(annotation)
        }
    }

    private func startText(at point: CGPoint, normalized n: (Double, Double), pin: PinnedImageWindow) {
        let textView = NSTextView(frame: CGRect(x: point.x, y: point.y,
                                                width: max(120, imageRect.maxX - point.x), height: 28))
        textView.font = .systemFont(ofSize: 18, weight: .semibold)
        textView.textColor = NSColor(calibratedRed: pin.drawingColor.r, green: pin.drawingColor.g,
                                     blue: pin.drawingColor.b, alpha: 1)
        textView.drawsBackground = false
        textView.isRichText = false
        addSubview(textView)
        window?.makeFirstResponder(textView)
        // Delegate + association avoids a NotificationCenter observer outliving this view.
        let coordinator = PinTextCommitCoordinator(contentView: self, point: point,
                                                   normalized: n, pin: pin)
        textView.delegate = coordinator
        coordinator.attach(textView)
        objc_setAssociatedObject(textView, &Self.textCoordinatorKey, coordinator, .OBJC_ASSOCIATION_RETAIN)
    }

    func commitPinText(_ textView: NSTextView, at point: CGPoint,
                       normalized n: (Double, Double), pin: PinnedImageWindow) {
        let text = textView.string.trimmingCharacters(in: .whitespacesAndNewlines)
        textView.removeFromSuperview()
        if !text.isEmpty {
            pin.addEditAnnotation(Annotation(kind: .text, x1: n.0, y1: n.1, x2: n.0, y2: n.1,
                                             color: pin.drawingColor, strokeWidth: 1,
                                             text: text, fontSize: 18))
        }
        window?.makeFirstResponder(self)
    }

    override func rightMouseDown(with event: NSEvent) {
        guard let pin = owner else { return }
        let menu = NSMenu()
        if pin.isEditing {
            menu.addItem(withTitle: "完成编辑", action: #selector(doneEdit), keyEquivalent: "")
            menu.addItem(withTitle: "取消编辑", action: #selector(cancelEdit), keyEquivalent: "")
        } else {
            menu.addItem(withTitle: "编辑（空格）", action: #selector(editPin), keyEquivalent: "")
            menu.addItem(withTitle: "关闭（双击）", action: #selector(closePin), keyEquivalent: "")
            menu.addItem(.separator())
            menu.addItem(withTitle: "复制", action: #selector(copyImage), keyEquivalent: "")
            menu.addItem(withTitle: "OCR 提取文字", action: #selector(ocrText), keyEquivalent: "")
            menu.addItem(withTitle: "另存为…", action: #selector(saveImage), keyEquivalent: "")
            menu.addItem(withTitle: "透明度降低", action: #selector(opacityDown), keyEquivalent: "")
            menu.addItem(withTitle: "透明度提高", action: #selector(opacityUp), keyEquivalent: "")
            menu.addItem(withTitle: "鼠标穿透", action: #selector(toggleThrough), keyEquivalent: "")
            menu.addItem(withTitle: "切换置顶", action: #selector(toggleTop), keyEquivalent: "")
        }
        NSMenu.popUpContextMenu(menu, with: event, for: self)
    }

    @objc private func editPin() { owner?.beginEdit() }
    @objc private func doneEdit() { owner?.finishEdit() }
    @objc private func cancelEdit() { owner?.cancelEdit() }
    @objc private func closePin() { owner?.closePin() }
    @objc private func ocrText() {
        let f = owner?.frame ?? NSRect(x: 100, y: 100, width: 200, height: 200)
        let anchor = NSPoint(x: f.maxX + 20, y: f.maxY)
        (NSApp.delegate as? AppDelegate)?.recognizeAndCopy(image, overlayRect: nil, nearScreenPoint: anchor)
    }

    @objc private func copyImage() { Clipboard.copy(image) }
    @objc private func saveImage() {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.png]
        panel.nameFieldStringValue = "GGCopy-pin.png"
        if panel.runModal() == .OK, let url = panel.url,
           let data = Clipboard.encode(image, format: .png) { try? data.write(to: url) }
    }
    @objc private func opacityDown() { owner?.setOpacity((owner?.alphaValue ?? 1) - 0.15) }
    @objc private func opacityUp() { owner?.setOpacity((owner?.alphaValue ?? 1) + 0.15) }
    @objc private func toggleThrough() { owner?.toggleMouseThrough() }
    @objc private func toggleTop() { owner?.toggleAlwaysOnTop() }
}
