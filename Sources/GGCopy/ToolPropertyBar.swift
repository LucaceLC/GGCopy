import AppKit
import GGCopyCore

/// Secondary property strip anchored next to the main toolbar when a drawing tool is active.
/// Clean translucent light-slate appearance, no noisy text labels:
///   [2x8 color swatches] | [4 stroke dots (thin/standard/thick/extra)] | [fill icon toggle (rect/ellipse)]
final class ToolPropertyBar: NSView {
    private weak var controller: OverlayController?
    private let tool: ToolKind
    private var swatches: [(AnnotationColor, NSButton)] = []
    private var strokeButtons: [NSButton] = []
    private var settings: AppSettings

    static let height: CGFloat = 52

    init(controller: OverlayController, settings: AppSettings, tool: ToolKind) {
        self.controller = controller
        self.settings = settings
        self.tool = tool
        super.init(frame: NSRect(x: 0, y: 0, width: 320, height: Self.height))
        wantsLayer = true
        // Light frosted slate instead of pitch black — readable on both dark and light screenshots.
        layer?.backgroundColor = NSColor(calibratedRed: 0.96, green: 0.97, blue: 0.98, alpha: 0.95).cgColor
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
        // 4 stroke dot presets on the left (visual dot size instead of text!)
        var x: CGFloat = 10
        let dotSizes: [CGFloat] = [4, 7, 11, 15]
        let presets = StrokePreset.allCases
        for (i, preset) in presets.enumerated() {
            let b = makeButton(frame: NSRect(x: x, y: 10, width: 28, height: 32),
                               target: self, action: #selector(strokeTapped(_:)))
            b.isBordered = false
            b.title = ""
            b.toolTip = preset.label
            b.tag = Int(preset.rawValue)
            b.wantsLayer = true
            b.layer?.cornerRadius = 7
            let d = dotSizes[i]
            let dot = NSView(frame: NSRect(x: (28 - d) / 2, y: (32 - d) / 2, width: d, height: d))
            dot.wantsLayer = true
            dot.layer?.cornerRadius = d / 2
            dot.layer?.backgroundColor = NSColor(calibratedWhite: 0.18, alpha: 1).cgColor
                        b.addSubview(dot)
            highlight(b, on: settings.defaultStrokeWidth == preset.rawValue)
            strokeButtons.append(b)
            addSubview(b)
            x += 30
        }

        // Fill toggle icon button for rect / ellipse (no text)
        if tool == .rect || tool == .ellipse {
            let fb = makeButton(frame: NSRect(x: x + 2, y: 10, width: 30, height: 32),
                                target: self, action: #selector(fillTapped(_:)))
            fb.isBordered = false
            fb.toolTip = "切换填充 / 仅边框"
            fb.wantsLayer = true
            fb.layer?.cornerRadius = 7
            updateFillButton(fb, filled: settings.defaultFilled)
            addSubview(fb)
            x += 36
        }

        // Vertical divider
        x += 6
        let sep = NSView(frame: NSRect(x: x, y: 10, width: 1, height: Self.height - 20))
        sep.wantsLayer = true
        sep.layer?.backgroundColor = NSColor(calibratedWhite: 0.0, alpha: 0.12).cgColor
        addSubview(sep)
        x += 9

        // 16 color swatches in 2 clean rows x 8 columns, NO text labels
        let sw: CGFloat = 17, gap: CGFloat = 5
        for (i, c) in AnnotationColor.palette.enumerated() {
            let row = CGFloat(i / 8), col = CGFloat(i % 8)
            let b = makeButton(frame: NSRect(x: x + col * (sw + gap),
                                             y: 7 + row * (sw + gap),
                                             width: sw, height: sw),
                               target: self, action: #selector(colorTapped(_:)))
            b.isBordered = false
            b.title = ""
            b.wantsLayer = true
            b.layer?.backgroundColor = NSColor(calibratedRed: c.r, green: c.g, blue: c.b, alpha: 1).cgColor
            b.layer?.cornerRadius = 4
            styleSwatch(b, color: c, selected: c == settings.defaultColor)
            b.tag = i
            swatches.append((c, b))
            addSubview(b)
        }
        x += 8 * sw + 7 * gap + 10
        frame.size.width = x
    }

    private func styleSwatch(_ b: NSButton, color c: AnnotationColor, selected: Bool) {
        if selected {
            b.layer?.borderWidth = 2
            b.layer?.borderColor = NSColor.controlAccentColor.cgColor
        } else {
            // Give white/very-light swatches a crisp border so they don't vanish into the frosted bar
            let isVeryLight = c.r > 0.85 && c.g > 0.85 && c.b > 0.85
            b.layer?.borderWidth = 1
            b.layer?.borderColor = NSColor(calibratedWhite: 0, alpha: isVeryLight ? 0.25 : 0.12).cgColor
        }
    }

    private func highlight(_ b: NSButton, on: Bool) {
        b.layer?.backgroundColor = on ? NSColor.controlAccentColor.withAlphaComponent(0.18).cgColor : .clear
        b.layer?.borderWidth = on ? 1 : 0
        b.layer?.borderColor = on ? NSColor.controlAccentColor.withAlphaComponent(0.6).cgColor : .clear
        if let dot = b.subviews.first {
            dot.layer?.backgroundColor = on ? NSColor.controlAccentColor.cgColor : NSColor(calibratedWhite: 0.22, alpha: 1).cgColor
        }
    }

    private func updateFillButton(_ b: NSButton, filled: Bool) {
        let name = tool == .ellipse ? (filled ? "circle.fill" : "circle") : (filled ? "square.fill" : "square")
        b.image = NSImage(systemSymbolName: name, accessibilityDescription: filled ? "填充" : "仅边框")
        b.image?.size = NSSize(width: 15, height: 15)
        b.contentTintColor = filled ? .controlAccentColor : NSColor(calibratedWhite: 0.22, alpha: 1)
        b.layer?.backgroundColor = filled ? NSColor.controlAccentColor.withAlphaComponent(0.16).cgColor : .clear
    }

    @objc private func colorTapped(_ sender: NSButton) {
        let c = AnnotationColor.palette[sender.tag]
        controller?.setColor(c)
        for (k, b) in swatches { styleSwatch(b, color: k, selected: k == c) }
    }

    @objc private func strokeTapped(_ sender: NSButton) {
        guard let preset = StrokePreset(rawValue: Double(sender.tag)) else { return }
        controller?.setStroke(preset)
        for b in strokeButtons { highlight(b, on: b === sender) }
    }

    @objc private func fillTapped(_ sender: NSButton) {
        controller?.toggleFilled()
        updateFillButton(sender, filled: controller?.isFilled ?? false)
    }
}
