import AppKit
import GGCopyCore

/// Interactive full-screen overlay for region selection + annotation.
/// Coordinates: all in "overlay points" where (0,0) is top-left of the virtual desktop union.
final class OverlayController: NSViewController {
    typealias Finish = (NSImage, CGRect, [Annotation], FinishMode) -> Void
    enum FinishMode { case copy, save, pin, ocr }
    typealias Cancel = () -> Void

    private let capture: ScreenCapturer.Capture
    private var settings: AppSettings
    private let onFinish: Finish
    private let onCancel: Cancel

    // Model
    private var selection: SelectionRect = .zero
    private var selecting = false
    private var dragStart: (Double, Double) = (0, 0)
    private var activeHandle: SelectionHandle? = nil
    private var moveOrigin: (Double, Double) = (0, 0)
    private var hoverCandidate: WindowCandidate? = nil
    private var candidates: [WindowCandidate] = []
    private var history = AnnotationHistory()
    private var activeTool: ToolKind? = nil
    private var drawing: Annotation? = nil
    private var penPoints: [Annotation.Point] = []
    private var mouse: (Double, Double) = (0, 0)
    private var textEditing: Annotation? = nil
    private var textView: NSTextView? = nil

    // Views
    private let container = OverlayContainerView()
    private let canvas = OverlayCanvas()
    private let magnifier = MagnifierView()
    private let sizeLabel = NSTextField(labelWithString: "")
    private var toolbar: ToolbarView? = nil
    private var propBar: ToolPropertyBar? = nil
    private let cursorTracker = CursorTracker()

    private var desktopRect: CGRect { CGRect(origin: .zero, size: capture.desktopSize) }
    var currentImagePixel: CGImage { capture.cgImage }

    init(capture: ScreenCapturer.Capture, settings: AppSettings,
         seedImage: NSImage? = nil, seedRect: CGRect? = nil,
         onFinish: @escaping Finish, onCancel: @escaping Cancel) {
        self.capture = capture
        self.settings = settings
        self.seedImage = seedImage
        self.seedRect = seedRect
        self.onFinish = onFinish
        self.onCancel = onCancel
        super.init(nibName: nil, bundle: nil)
    }
    private let seedImage: NSImage?
    private let seedRect: CGRect?
    required init?(coder: NSCoder) { fatalError() }

    override func loadView() {
        GGLog.write("OverlayController.loadView begin")
        container.frame = desktopRect
        view = container
        canvas.frame = desktopRect
        canvas.controller = self
        container.addSubview(canvas)
        // UI chrome lives above the canvas as siblings, so canvas redraws never cover them.
        container.addSubview(sizeLabel)
        sizeLabel.isHidden = true
        sizeLabel.isEditable = false
        sizeLabel.isBezeled = false
        sizeLabel.drawsBackground = true
        sizeLabel.backgroundColor = .black.withAlphaComponent(0.65)
        sizeLabel.textColor = .white
        sizeLabel.font = .monospacedSystemFont(ofSize: 11, weight: .medium)
        sizeLabel.alignment = .center
        sizeLabel.wantsLayer = true
        sizeLabel.layer?.cornerRadius = 4
        sizeLabel.layer?.masksToBounds = true
        container.addSubview(magnifier)
        magnifier.isHidden = !settings.showMagnifier
        if settings.detectWindows { candidates = WindowDetector.candidates() }
        GGLog.write("OverlayController.loadView done candidates=\(candidates.count)")
    }

    override func viewDidLoad() {
        super.viewDidLoad()
        becomeKey()
    }

    func becomeKey() {
        view.window?.makeKeyAndOrderFront(nil)
        view.window?.makeFirstResponder(canvas)
        NSApp.activate(ignoringOtherApps: true)
    }

    // MARK: - Public API (called by OverlayCoordinator)

    var hasSelection: Bool { !selection.isEmpty }
    var selectedRect: CGRect { CGRect(x: selection.x, y: selection.y, width: selection.width, height: selection.height) }

    func cancel() { GGLog.write("overlay cancel"); onCancel() }

    /// Confirm handlers run inside mouse/key event callbacks of the overlay window.
    /// Closing that window synchronously here can crash AppKit, so finish after the event returns.
    func confirmAsync(_ block: @escaping () -> Void) {
        DispatchQueue.main.async(execute: block)
    }

    func confirm(copy: Bool = true, save: Bool = false, pin: Bool = false, ocr: Bool = false) {
        GGLog.write("overlay confirm copy=\(copy) save=\(save) pin=\(pin) sel=\(Int(selection.width))x\(Int(selection.height))")
        if textEditing != nil { commitText() }
        // If a browse pin is showing, committing it as a real pin on Enter.
        if pin, selection.isEmpty, let appDelegate = NSApp.delegate as? AppDelegate {
            appDelegate.endPinBrowse(commit: true)
            confirmAsync { appDelegate.dismissOverlay() }
            return
        }
        guard !selection.isEmpty else { return }
        let rect = selectedRect
        guard let cropped = ScreenCapturer.crop(capture, rect: rect) else { confirmAsync { [weak self] in self?.onCancel() }; return }
        let output = renderAnnotated(cropped: cropped, rect: rect)
        let mode: FinishMode = pin ? .pin : (save ? .save : (ocr ? .ocr : .copy))
        confirmAsync { [weak self] in
            guard let self else { return }
            self.onFinish(output, rect, self.history.current, mode)
        }
    }

    func selectAll() {
        selection = SelectionRect(x: 0, y: 0, width: desktopRect.width, height: desktopRect.height)
        canvas.needsDisplay = true
        updateToolbar()
    }

    // MARK: - Rendering with annotations

    private func renderAnnotated(cropped: NSImage, rect: CGRect) -> NSImage {
        let s = CGFloat(capture.scale)
        let pw = max(1, Int((cropped.size.width * s).rounded()))
        let ph = max(1, Int((cropped.size.height * s).rounded()))
        guard let ctx = CGContext(data: nil, width: pw, height: ph, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: CGColorSpaceCreateDeviceRGB(),
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return cropped }
        // Draw base cropped image (CGContext default bottom-up draws CGImage right-side up)
        if let baseCG = cropped.cgImage(forProposedRect: nil, context: nil, hints: nil) {
            ctx.draw(baseCG, in: CGRect(x: 0, y: 0, width: CGFloat(pw), height: CGFloat(ph)))
        }
        // Edit-a-pin mode: composite the pinned image into the export
        if let seed = seedImage, let seedCG = seed.cgImage(forProposedRect: nil, context: nil, hints: nil), let r = seedRect {
            let sx = max(0, r.minX - rect.minX)
            let sy = max(0, r.minY - rect.minY)
            let sw = min(CGFloat(pw), r.width)
            let sh = min(CGFloat(ph), r.height)
            if sw > 1, sh > 1 {
                ctx.draw(seedCG, in: CGRect(x: sx, y: sy, width: sw, height: sh))
            }
        }
        // Flip CTM to top-left origin so AnnotationRenderer coordinates match the preview 1:1
        ctx.translateBy(x: 0, y: CGFloat(ph))
        ctx.scaleBy(x: 1, y: -1)
        ctx.scaleBy(x: s, y: s)
        let croppedCG = cropped.cgImage(forProposedRect: nil, context: nil, hints: nil)
        AnnotationRenderer.draw(history.current, in: CGRect(origin: .zero, size: cropped.size), ctx: ctx,
                                mosaicSource: croppedCG, imageScale: s, isPreview: false)
        guard let outCG = ctx.makeImage() else { return cropped }
        return NSImage(cgImage: outCG, size: cropped.size)
    }

    // MARK: - Mouse handling (called by OverlayCanvas)

    func mouseDown(at p: (Double, Double), modifiers: NSEvent.ModifierFlags) {
        mouse = p
        GGLog.write("overlay mouseDown (\(Int(p.0)),\(Int(p.1))) selEmpty=\(selection.isEmpty) tool=\(activeTool?.rawValue ?? "none")")
        if let tv = textView, tv.frame.contains(CGPoint(x: p.0, y: p.1)) { return }
        if textEditing != nil { commitText(); return }
        if !selection.isEmpty, let h = SelectionHandle.at(point: p, in: selection) {
            // Resize handles on the border always work; inside the body, an active drawing tool draws instead of moving!
            if h != .body || activeTool == nil {
                activeHandle = h
                if h == .body { moveOrigin = p }
                return
            }
            if let k = activeTool {
                startAnnotation(k, at: p)
                return
            }
        }
        // Clicked outside selection: reset tool and start a new selection
        activeTool = nil
        toolbar?.setActive(nil)
        hidePropBar()
        selecting = true
        dragStart = p
        selection = .zero
        canvas.needsDisplay = true
        updateToolbar()
    }

    func mouseDragged(to p: (Double, Double)) {
        mouse = p
        if let h = activeHandle {
            if h == .body {
                selection = move(selection, dx: p.0 - moveOrigin.0, dy: p.1 - moveOrigin.1, within: SelectionRect(x: 0, y: 0, width: desktopRect.width, height: desktopRect.height))
                moveOrigin = p
            } else {
                selection = resize(selection, handle: h, to: p)
            }
        } else if selecting {
            var r = SelectionRect.from(anchor: dragStart, current: p)
            if settings.snapToEdges { r = WindowDetector.snap(r, threshold: 6) }
            selection = r
        } else if !selection.isEmpty, let a = drawing {
            updateDrawing(a, to: p)
            canvas.needsDisplay = true
            return
        }
        canvas.needsDisplay = true
        updateMagnifier(at: p)
        layoutToolbar()
    }

    func mouseUp(at p: (Double, Double)) {
        mouse = p
        GGLog.write("overlay mouseUp (\(Int(p.0)),\(Int(p.1))) selecting=\(selecting)")
        if selecting {
            selecting = false
            if selection.width < SelectionRect.minimumSize || selection.height < SelectionRect.minimumSize {
                // Treat as a click: pick hovered window if any
                if let c = hoverCandidate { selection = c.frame } else { selection = .zero }
            }
            selection = selection.normalized
        }
        activeHandle = nil
        if let a = drawing {
            commitDrawing(a)
        }
        canvas.needsDisplay = true
        updateToolbar()
    }

    func mouseMoved(to p: (Double, Double)) {
        mouse = p
        hoverCandidate = settings.detectWindows ? WindowDetector.candidate(at: p) : nil
        if !selection.isEmpty {
            let h = SelectionHandle.at(point: p, in: selection)
            cursorTracker.set(h?.cursor ?? .crosshair)
        } else {
            cursorTracker.set(.crosshair)
        }
        if let a = drawing { updateDrawing(a, to: p); canvas.needsDisplay = true }
        updateMagnifier(at: p)
        canvas.needsDisplay = true
    }

    // MARK: - Drawing tools

    private func normalized(_ p: (Double, Double)) -> (Double, Double) {
        guard !selection.isEmpty else { return (0, 0) }
        return ((p.0 - selection.x) / selection.width, (p.1 - selection.y) / selection.height)
    }

    private func updateDrawing(_ original: Annotation, to p: (Double, Double)) {
        var a = original
        let n = normalized(p)
        if a.kind == .pen {
            penPoints.append(.init(x: n.0, y: n.1))
            a.points = penPoints
        } else {
            a.x2 = n.0; a.y2 = n.1
        }
        drawing = a
        history.replace(a)
    }

    private func commitDrawing(_ a: Annotation) {
        drawing = nil
        canvas.needsDisplay = true
        updateToolbar()
    }

    /// Select or toggle a drawing tool from the toolbar / number keys.
    /// Selecting shows the property sub-bar right next to the toolbar; selecting again hides it.
    func beginTool(_ kind: ToolKind, at p: (Double, Double)? = nil, anchor: NSView? = nil) {
        if activeTool == kind && p == nil {
            activeTool = nil
            toolbar?.setActive(nil)
            hidePropBar()
            return
        }
        activeTool = kind
        toolbar?.setActive(kind)
        if let p { startAnnotation(kind, at: p) } else { showPropBar(for: kind, anchor: anchor) }
    }

    func toggleTool(_ kind: ToolKind, anchor: NSView? = nil) {
        beginTool(kind, anchor: anchor)
    }

    // MARK: - Property sub-bar

    private func showPropBar(for kind: ToolKind, anchor: NSView?) {
        propBar?.removeFromSuperview()
        let bar = ToolPropertyBar(controller: self, settings: settings, tool: kind)
        container.addSubview(bar)
        propBar = bar
        layoutPropBar()
        GGLog.write("propBar shown for \(kind.rawValue)")
    }

    private func hidePropBar() {
        propBar?.removeFromSuperview()
        propBar = nil
    }

    private func layoutPropBar() {
        guard let bar = propBar, let tb = toolbar else { return }
        let gap: CGFloat = 5
        let w = bar.frame.width
        var y = tb.frame.maxY + gap
        if y + bar.frame.height > desktopRect.height - 4 {
            y = tb.frame.minY - bar.frame.height - gap
        }
        var x = tb.frame.minX
        x = max(4, min(x, desktopRect.width - w - 4))
        bar.frame.origin = CGPoint(x: x, y: max(4, y))
    }

    func setColor(_ c: AnnotationColor) { settings.defaultColor = c; settings.save(); toolbar?.refreshColors() }
    func setStroke(_ preset: StrokePreset) { settings.defaultStrokeWidth = preset.rawValue; settings.save() }
    func toggleFilled() { settings.defaultFilled.toggle(); settings.save() }
    var isFilled: Bool { settings.defaultFilled }

    private func startAnnotation(_ kind: ToolKind, at p: (Double, Double)) {
        if kind == .text {
            startText(at: normalized(p))
            return
        }
        let start = normalized(p)
        var a = Annotation(kind: kind, x1: start.0, y1: start.1, x2: start.0, y2: start.1,
                           color: settings.defaultColor, strokeWidth: settings.defaultStrokeWidth)
        if kind == .pen { penPoints = [.init(x: start.0, y: start.1)] }
        if kind == .number {
            a.text = String(nextNumber(in: history.current))
            history.snapshot()
            history.append(a)
            drawing = nil
            canvas.needsDisplay = true
            return
        }
        history.snapshot()
        history.append(a)
        drawing = a
        canvas.needsDisplay = true
    }

    func undo() { history.undo(); canvas.needsDisplay = true }
    func redo() { history.redo(); canvas.needsDisplay = true }



    // MARK: - Text input

    private func startText(at n: (Double, Double)) {
        let p = CGPoint(x: selection.x + n.0 * selection.width, y: selection.y + n.1 * selection.height)
        let tv = NSTextView(frame: CGRect(x: p.x, y: p.y - 8, width: max(120, selection.width - (p.x - selection.x)), height: 28))
        tv.font = .systemFont(ofSize: 18, weight: .semibold)
        tv.textColor = NSColor(calibratedRed: settings.defaultColor.r, green: settings.defaultColor.g, blue: settings.defaultColor.b, alpha: 1)
        tv.backgroundColor = .clear
        tv.drawsBackground = false
        tv.isRichText = false
        tv.delegate = self
        tv.string = ""
        container.addSubview(tv)
        tv.window?.makeFirstResponder(tv)
        textView = tv
        textEditing = Annotation(kind: .text, x1: n.0, y1: n.1, x2: n.0, y2: n.1,
                                 color: settings.defaultColor, strokeWidth: 1, text: "", fontSize: 18)
    }

    func commitText() {
        guard let tv = textView, let a = textEditing else { return }
        let text = tv.string.trimmingCharacters(in: .whitespacesAndNewlines)
        textView = nil; textEditing = nil
        tv.removeFromSuperview()
        if !text.isEmpty {
            var ann = a; ann.text = text
            history.snapshot(); history.append(ann)
        }
        canvas.needsDisplay = true
    }

    // MARK: - Magnifier

    private func updateMagnifier(at p: (Double, Double)) {
        guard settings.showMagnifier, selection.isEmpty || selecting else { magnifier.isHidden = true; return }
        let px = Int(p.0 * capture.scale), py = Int(p.1 * capture.scale)
        let info = PixelReader.read(capture.cgImage, x: px, y: py)
        magnifier.update(capture: capture.cgImage, scale: capture.scale, at: p, info: info, size: settings.magnifierSize)
        magnifier.isHidden = false
        // Position near cursor, avoid going off-screen
        let s = settings.magnifierSize
        var ox = p.0 + 18, oy = p.1 + 18
        if ox + s > desktopRect.width { ox = p.0 - s - 18 }
        if oy + s + 20 > desktopRect.height { oy = p.1 - s - 38 }
        magnifier.frame = CGRect(x: ox, y: oy, width: s, height: s + 20)
    }

    // MARK: - Keyboard

    func keyDown(_ e: NSEvent) -> Bool {
        if textView != nil {
            if e.keyCode == 53 { textView?.string = ""; commitText(); return true }   // esc cancels text
            if e.keyCode == 36 || e.keyCode == 76 { commitText(); return true }       // enter commits
            return false   // let text view handle typing
        }
        let mods = HotkeyMonitor.modifiers(fromFlags: e.modifierFlags)
        switch e.keyCode {
        case 53:
            if propBar != nil { hidePropBar(); activeTool = nil; toolbar?.setActive(nil); return true }
            cancel(); return true
        case 36, 76: if !selection.isEmpty { confirm(copy: true) }; return true   // Enter
        case 8:  if mods == [.command] && !selection.isEmpty { confirm(copy: true) }; return true   // ⌘C
        case 1:  if mods == [.command] && !selection.isEmpty { confirm(copy: false, save: true) }; return true   // ⌘S
        case 6:  if mods == [.command] { undo(); return true }            // ⌘Z
        case 16: if mods == [.command, .shift] { redo(); return true }    // ⇧⌘Z
        case 0:  if mods == [.command] { selectAll(); return true }       // ⌘A
        case 123, 124:
            // Snipaste-style: when no selection yet, ← /  browse the pin history
            // anchored at the mouse position; with a selection they nudge as usual.
            if selection.isEmpty, let appDelegate = NSApp.delegate as? AppDelegate {
                appDelegate.browsePinHistory(atMouse: true, backward: e.keyCode == 123)
                return true
            }
            nudgeSelection(dx: e.keyCode == 123 ? -1 : 1, dy: 0, shift: mods.contains(.shift)); return true
        case 49: if selection.isEmpty, let c = hoverCandidate { selection = c.frame; canvas.needsDisplay = true; updateToolbar(); return true }   // Space picks window
        default: break
        }
        // Tool hotkeys 1-9 (no modifiers)
        if mods.isEmpty, let n = Int(e.charactersIgnoringModifiers ?? ""), (1...9).contains(n) {
            let kinds: [ToolKind] = [.rect, .ellipse, .arrow, .line, .pen, .mosaic, .text, .number, .highlight]
            if n <= kinds.count { beginTool(kinds[n - 1]); return true }
        }
        return false
    }

    private func nudgeSelection(dx: Double, dy: Double, shift: Bool) {
        let step = shift ? 10.0 : 1.0
        if selection.isEmpty { return }
        selection = GGCopyCore.move(selection, dx: dx * step, dy: dy * step,
                                    within: SelectionRect(x: 0, y: 0, width: desktopRect.width, height: desktopRect.height))
        canvas.needsDisplay = true; updateToolbar()
    }

    // MARK: - Toolbar

    private func updateToolbar() {
        layoutToolbar()
        toolbar?.setActive(activeTool)
    }

    private func layoutToolbar() {
        guard !selection.isEmpty else {
            toolbar?.removeFromSuperview(); toolbar = nil
            hidePropBar()
            sizeLabel.isHidden = true
            return
        }
        if toolbar == nil {
            let tb = ToolbarView(controller: self, settings: settings)
            container.addSubview(tb)
            toolbar = tb
        }
        let tb = toolbar!
        sizeLabel.isHidden = false
        sizeLabel.stringValue = "\(Int(selection.width)) × \(Int(selection.height))   x:\(Int(selection.x)) y:\(Int(selection.y))"
        sizeLabel.sizeToFit()
        // Size label above the selection; if no room, put it inside at top-left.
        var labelY = CGFloat(selection.y) - 22
        if labelY < 0 { labelY = CGFloat(selection.y) + 4 }
        sizeLabel.frame = CGRect(x: CGFloat(selection.x), y: labelY, width: sizeLabel.frame.width + 12, height: 18)

        // Toolbar: fixed size computed by ToolbarView itself. Place below selection, else above.
        let tbSize = tb.frame.size
        var y = CGFloat(selection.y + selection.height) + 8
        if y + tbSize.height > desktopRect.height - 4 { y = CGFloat(selection.y) - tbSize.height - 8 }
        var x = CGFloat(selection.x + selection.width) - tbSize.width
        x = max(4, min(x, desktopRect.width - tbSize.width - 4))
        tb.frame.origin = CGPoint(x: x, y: max(4, y))
        tb.needsDisplay = true
        layoutPropBar()
    }

    // MARK: - Draw (called by canvas)

    func draw(in rect: CGRect) {
        let ctx = NSGraphicsContext.current!.cgContext
        // Full frozen screenshot
        let img = capture.nsImage
        // In a flipped view (isFlipped == true), `respectFlipped: true` is REQUIRED so NSImage draws right-side up.
        img.draw(in: desktopRect, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
        // Edit-a-pin mode: draw the pinned image over the frozen screen at its original position.
        if let seed = seedImage, let r = seedRect {
            seed.draw(in: r, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
        }

        // Dim outside selection (or whole screen when no selection)
        ctx.setFillColor(NSColor.black.withAlphaComponent(0.35).cgColor)
        if selection.isEmpty {
            ctx.fill(desktopRect)
        } else {
            let r = selectedRect
            ctx.addRect(desktopRect); ctx.addRect(r); ctx.fillPath(using: .evenOdd)
        }

        // Window hover highlight
        if selection.isEmpty || selecting, let c = hoverCandidate {
            NSColor.white.withAlphaComponent(0.08).setFill()
            NSBezierPath(rect: c.frame.nsRect).fill()
            NSColor.white.withAlphaComponent(0.9).setStroke()
            let path = NSBezierPath(rect: c.frame.nsRect); path.lineWidth = 1; path.stroke()
        }

        if !selection.isEmpty {
            let r = selectedRect
            // Redraw the selected region un-dimmed first (`from` uses bottom-left image coords).
            let srcFrom = CGRect(x: r.minX, y: desktopRect.height - r.maxY, width: r.width, height: r.height)
            img.draw(in: r, from: srcFrom, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)

            // Selection border + handles on top of the clear region
            NSColor.white.setStroke()
            let border = NSBezierPath(rect: r); border.lineWidth = 1; border.stroke()
            NSColor.white.withAlphaComponent(0.25).setStroke()
            let inner = NSBezierPath(rect: r.insetBy(dx: 1, dy: 1)); inner.lineWidth = 1; inner.stroke()
            for h in SelectionHandle.allCases where h != .body {
                let p = handlePoint(h)
                let dot = CGRect(x: p.x - 4, y: p.y - 4, width: 8, height: 8)
                NSColor.white.setFill(); ctx.fillEllipse(in: dot)
                NSColor(calibratedWhite: 0.2, alpha: 1).setStroke(); ctx.setLineWidth(1); ctx.strokeEllipse(in: dot)
            }

            // Annotations (pass sub-image of selection so mosaic samples the right pixels)
            let sc = CGFloat(capture.scale)
            let subCrop = capture.cgImage.cropping(to: CGRect(x: r.minX * sc, y: r.minY * sc, width: r.width * sc, height: r.height * sc))
            AnnotationRenderer.draw(history.current, in: r, ctx: ctx, mosaicSource: subCrop,
                                    imageScale: sc, isPreview: true)
        }
    }

    private func handlePoint(_ h: SelectionHandle) -> CGPoint {
        let r = selectedRect
        switch h {
        case .topLeft: return CGPoint(x: r.minX, y: r.minY)
        case .top: return CGPoint(x: r.midX, y: r.minY)
        case .topRight: return CGPoint(x: r.maxX, y: r.minY)
        case .left: return CGPoint(x: r.minX, y: r.midY)
        case .right: return CGPoint(x: r.maxX, y: r.midY)
        case .bottomLeft: return CGPoint(x: r.minX, y: r.maxY)
        case .bottom: return CGPoint(x: r.midX, y: r.maxY)
        case .bottomRight: return CGPoint(x: r.maxX, y: r.maxY)
        case .body: return CGPoint(x: r.midX, y: r.midY)
        }
    }
}

extension SelectionRect {
    var nsRect: CGRect { CGRect(x: x, y: y, width: width, height: height) }
}

/// Flipped container so child frames use top-left origin like our selection coordinates.
/// IMPORTANT: do NOT override keyDown here. The canvas is the first responder; when it calls
/// super.keyDown the event walks the responder chain (canvas -> this container -> window).
/// Forwarding it back to the canvas here caused infinite recursion -> SIGSEGV crash.
final class OverlayContainerView: NSView {
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { false }
}

extension OverlayController: NSTextViewDelegate {
    func textDidEndEditing(_ notification: Notification) { commitText() }
}
