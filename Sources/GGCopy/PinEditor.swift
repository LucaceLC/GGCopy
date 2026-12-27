import AppKit
import GGCopyCore

/// Two-row annotation toolbar shown below the pinned image.
/// Row 1: drawing tools + undo/redo + cancel/done.
/// Row 2: stroke dots + fill icon + 16 colors (2 rows x 8 columns). No text labels.
final class PinEditToolbar: NSView {
    private weak var pin: PinnedImageWindow?
    private let settings: AppSettings
    private var activeTool: ToolKind?
    private var swatches: [(AnnotationColor, NSButton)] = []
    private var strokeButtons: [NSButton] = []
    private var toolButtons: [ToolKind: NSButton] = [:]

    init(pin: PinnedImageWindow, settings: AppSettings) {
        self.pin = pin
        self.settings = settings
        super.init(frame: NSRect(x: 0, y: 0, width: 420, height: 84))
        wantsLayer = true
        layer?.backgroundColor = NSColor(calibratedRed: 0.97, green: 0.98, blue: 0.99, alpha: 0.97).cgColor
        layer?.cornerRadius = 10
        layer?.borderWidth = 1
        layer?.borderColor = NSColor.black.withAlphaComponent(0.14).cgColor
        build()
    }
    required init?(coder: NSCoder) { fatalError() }

    override var isFlipped: Bool { true }

    private func build() {
        let row1: CGFloat = 4
        var x: CGFloat = 8
        let tools: [ToolKind] = [.rect, .ellipse, .arrow, .line, .pen, .mosaic, .text, .number, .highlight]
        for tool in tools {
            let button = iconButton(symbol(for: tool), tooltip: tool.label, x: x, action: #selector(toolTapped(_:)))
            button.tag = tools.firstIndex(of: tool)!
            toolButtons[tool] = button
            x += 30
        }
        x += 6
        x += separator(x)
        _ = textButton("↶", x: x, tip: "撤销 ⌘Z", action: #selector(undoTapped))
        x += 26
        _ = textButton("↷", x: x, tip: "重做 ⇧⌘Z", action: #selector(redoTapped))
        x += 30
        x += 6
        x += separator(x)
        _ = textButton("取消", x: x, tip: "取消编辑 Esc", action: #selector(cancelTapped), color: .systemRed, width: 34)
        x += 36
        _ = textButton("完成", x: x, tip: "保存标注", action: #selector(doneTapped), color: .systemGreen, width: 34)
        x += 40
        x += separator(x)
        _ = iconButton("doc.text.magnifyingglass", tooltip: "OCR 提取文字", x: x, action: #selector(ocrTapped))
        x += 30

        // Row 2: four line thickness dots, fill icon, then 16 swatches (2x8).
        var cx: CGFloat = 8
        let dotSizes: [CGFloat] = [4, 7, 10, 14]
        for (i, preset) in StrokePreset.allCases.enumerated() {
            let button = makeButton(frame: NSRect(x: cx, y: 44, width: 26, height: 30),
                                    target: self, action: #selector(strokeTapped(_:)))
            button.isBordered = false
            button.title = ""
            button.toolTip = preset.label
            button.tag = Int(preset.rawValue)
            button.wantsLayer = true
            button.layer?.cornerRadius = 6
            let size = dotSizes[i]
            let dot = NSView(frame: NSRect(x: (26 - size) / 2, y: (30 - size) / 2, width: size, height: size))
            dot.wantsLayer = true
            dot.layer?.cornerRadius = size / 2
                        button.addSubview(dot)
            strokeButtons.append(button)
            highlight(button, on: settings.defaultStrokeWidth == preset.rawValue)
            addSubview(button)
            cx += 28
        }
        let fill = makeButton(frame: NSRect(x: cx, y: 44, width: 28, height: 30),
                              target: self, action: #selector(fillTapped(_:)))
        fill.isBordered = false
        fill.toolTip = "切换填充"
        fill.wantsLayer = true
        fill.layer?.cornerRadius = 6
        styleFillButton(fill, filled: settings.defaultFilled)
        addSubview(fill)
        cx += 30
        cx += separator(cx)

        let size: CGFloat = 16, gap: CGFloat = 4
        for (i, color) in AnnotationColor.palette.enumerated() {
            let row = CGFloat(i / 8), col = CGFloat(i % 8)
            let button = makeButton(frame: NSRect(x: cx + col * (size + gap),
                                                  y: 40 + row * (size + gap), width: size, height: size),
                                    target: self, action: #selector(colorTapped(_:)))
            button.isBordered = false
            button.title = ""
            button.wantsLayer = true
            button.layer?.backgroundColor = NSColor(calibratedRed: color.r, green: color.g, blue: color.b, alpha: 1).cgColor
            button.layer?.cornerRadius = 4
            styleSwatch(button, color: color, selected: color == settings.defaultColor)
            button.tag = i
            swatches.append((color, button))
            addSubview(button)
        }
        cx += 8 * size + 7 * gap + 8
        frame.size = NSSize(width: max(x, cx), height: 84)
    }

    @discardableResult
    private func separator(_ x: CGFloat) -> CGFloat {
        let line = NSView(frame: NSRect(x: x, y: 8, width: 1, height: 68))
        line.wantsLayer = true
        line.layer?.backgroundColor = NSColor.black.withAlphaComponent(0.12).cgColor
        addSubview(line)
        return 8
    }

    private func iconButton(_ name: String, tooltip: String, x: CGFloat, action: Selector) -> NSButton {
        let button = makeButton(frame: NSRect(x: x, y: 4, width: 28, height: 32), target: self, action: action)
        button.isBordered = false
        button.image = NSImage(systemSymbolName: name, accessibilityDescription: tooltip)
        button.image?.size = NSSize(width: 15, height: 15)
        button.contentTintColor = NSColor(calibratedWhite: 0.16, alpha: 1)
        button.toolTip = tooltip
        button.wantsLayer = true
        button.layer?.cornerRadius = 6
        addSubview(button)
        return button
    }

    private func textButton(_ title: String, x: CGFloat, tip: String, action: Selector,
                            color: NSColor = NSColor(calibratedWhite: 0.16, alpha: 1), width: CGFloat = 26) -> NSButton {
        let button = makeButton(frame: NSRect(x: x, y: 4, width: width, height: 32), target: self, action: action)
        button.isBordered = false
        button.title = title
        button.font = .systemFont(ofSize: 11, weight: .medium)
        button.contentTintColor = color
        button.toolTip = tip
        button.wantsLayer = true
        button.layer?.cornerRadius = 6
        addSubview(button)
        return button
    }

    private func symbol(for tool: ToolKind) -> String {
        switch tool {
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

    private func styleSwatch(_ button: NSButton, color: AnnotationColor, selected: Bool) {
        if selected {
            button.layer?.borderWidth = 2
            button.layer?.borderColor = NSColor.controlAccentColor.cgColor
        } else {
            let light = color.r > 0.85 && color.g > 0.85 && color.b > 0.85
            button.layer?.borderWidth = 1
            button.layer?.borderColor = NSColor.black.withAlphaComponent(light ? 0.30 : 0.16).cgColor
        }
    }

    private func styleFillButton(_ button: NSButton, filled: Bool) {
        button.image = NSImage(systemSymbolName: filled ? "square.fill" : "square", accessibilityDescription: "填充")
        button.contentTintColor = filled ? .controlAccentColor : NSColor(calibratedWhite: 0.22, alpha: 1)
        button.layer?.backgroundColor = filled ? NSColor.controlAccentColor.withAlphaComponent(0.16).cgColor : .clear
    }

    private func highlight(_ button: NSButton, on: Bool) {
        button.layer?.backgroundColor = on ? NSColor.controlAccentColor.withAlphaComponent(0.18).cgColor : .clear
        button.contentTintColor = on ? .controlAccentColor : NSColor(calibratedWhite: 0.16, alpha: 1)
        if let dot = button.subviews.first {
            dot.layer?.backgroundColor = on ? NSColor.controlAccentColor.cgColor : NSColor(calibratedWhite: 0.22, alpha: 1).cgColor
        }
    }

    private func selectTool(_ tool: ToolKind?) {
        for (kind, button) in toolButtons { highlight(button, on: kind == tool) }
    }

    @objc private func toolTapped(_ sender: NSButton) {
        let tool = ToolKind.allCases[sender.tag]
        activeTool = activeTool == tool ? nil : tool
        selectTool(activeTool)
        pin?.drawingTool = activeTool
    }

    @objc private func colorTapped(_ sender: NSButton) {
        let color = AnnotationColor.palette[sender.tag]
        pin?.drawingColor = color
        for (item, button) in swatches { styleSwatch(button, color: item, selected: item == color) }
    }

    @objc private func strokeTapped(_ sender: NSButton) {
        guard let preset = StrokePreset(rawValue: Double(sender.tag)) else { return }
        pin?.drawingStroke = preset.rawValue
        for button in strokeButtons { highlight(button, on: button === sender) }
    }

    @objc private func fillTapped(_ sender: NSButton) {
        guard let pin else { return }
        pin.drawingFilled.toggle()
        styleFillButton(sender, filled: pin.drawingFilled)
    }

    @objc private func undoTapped() { pin?.undoEdit() }
    @objc private func redoTapped() { pin?.redoEdit() }
    @objc private func cancelTapped() { pin?.cancelEdit() }
    @objc private func ocrTapped() {
        guard let pin else { return }
        let f = pin.frame
        let anchor = NSPoint(x: f.maxX + 20, y: f.maxY)
        (NSApp.delegate as? AppDelegate)?.recognizeAndCopy(pin.image, overlayRect: nil, nearScreenPoint: anchor)
    }

    @objc private func doneTapped() { pin?.finishEdit() }
}

/// Commits inline text via NSTextViewDelegate; retained by the text view, no NotificationCenter observer.
final class PinTextCommitCoordinator: NSObject, NSTextViewDelegate {
    private weak var contentView: PinContentView?
    private let point: CGPoint
    private let normalized: (Double, Double)
    private weak var pin: PinnedImageWindow?
    private weak var textView: NSTextView?
    private var committed = false

    init(contentView: PinContentView, point: CGPoint, normalized: (Double, Double), pin: PinnedImageWindow) {
        self.contentView = contentView
        self.point = point
        self.normalized = normalized
        self.pin = pin
    }

    func textDidEndEditing(_ notification: Notification) { commit() }

    func attach(_ textView: NSTextView) { self.textView = textView }

    private func commit() {
        guard !committed, let textView, let pin else { return }
        committed = true
        contentView?.commitPinText(textView, at: point, normalized: normalized, pin: pin)
    }
}
