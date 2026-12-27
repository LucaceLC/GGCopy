import AppKit

/// NSTextView with explicit ⌘A/⌘C/⌘X/⌘V handling, since the app is a menu-bar
/// (accessory) app without a standard Edit menu in the responder chain.
final class OCRTextView: NSTextView {
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        let mods = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        guard mods == [.command], let ch = event.charactersIgnoringModifiers else {
            return super.performKeyEquivalent(with: event)
        }
        switch ch {
        case "a": selectAll(nil); return true
        case "c": copy(nil); return true
        case "x": cut(nil); return true
        case "v": paste(nil); return true
        default: return super.performKeyEquivalent(with: event)
        }
    }
}

/// Small editable popup showing OCR text. Text is auto-copied to clipboard
/// when the window is created; the user can edit it and re-copy with ⌘C or the button.
/// Closing (Esc / ✕ / ⌘W) dismisses the window.
final class OCRTextWindow: NSWindow {

    init(ocrText: String, overlayRect: CGRect? = nil, screenPoint: NSPoint? = nil) {
        let size = NSSize(width: 320, height: 240)
        let origin: NSPoint
        if let sp = screenPoint {
            // Pin mode: place near the given top-left screen point
            let union = NSScreen.screens.reduce(CGRect.zero) { $0.union($1.frame) }
            origin = NSPoint(x: min(sp.x, union.maxX - size.width - 16),
                             y: min(sp.y, union.maxY - size.height - 40))
        } else if let r = overlayRect, !NSScreen.screens.isEmpty {
            // Capture mode: place to the right of the selected rect (top-left desktop coords)
            let union = NSScreen.screens.reduce(CGRect.zero) { $0.union($1.frame) }
            let x = union.minX + r.maxX + 24
            let yTop = union.minY + r.minY
            origin = NSPoint(x: min(x, union.maxX - size.width - 16),
                             y: union.maxY - yTop - size.height - 16)
        } else {
            let bounds = NSScreen.main?.frame ?? CGRect(x: 0, y: 0, width: 1440, height: 900)
            origin = NSPoint(x: bounds.midX - size.width / 2, y: bounds.midY - size.height / 2)
        }

        super.init(contentRect: NSRect(origin: origin, size: size),
                   styleMask: [.titled, .closable, .resizable, .miniaturizable],
                   backing: .buffered, defer: false)
        title = "OCR 文字（已复制到剪贴板）"
        level = .floating
        isMovableByWindowBackground = true
        isReleasedWhenClosed = false
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]

        let container = NSView(frame: NSRect(origin: .zero, size: size))

        let text = OCRTextView(frame: NSRect(x: 0, y: 0, width: size.width, height: size.height - 36))
        text.string = ocrText
        text.font = .systemFont(ofSize: 13)
        text.isEditable = true
        text.isSelectable = true
        text.autoresizingMask = [.width]
        text.isVerticallyResizable = true
        text.textContainer?.widthTracksTextView = true
        text.enclosingScrollView?.hasVerticalScroller = true

        let scroll = NSScrollView(frame: NSRect(x: 12, y: 40, width: size.width - 24, height: size.height - 52))
        scroll.documentView = text
        scroll.hasVerticalScroller = true
        scroll.autoresizingMask = [.width, .height]
        container.addSubview(scroll)

        let hint = NSTextField(labelWithString: "可编辑 · 点「复制」重新复制 · Esc 关闭")
        hint.font = .systemFont(ofSize: 11)
        hint.textColor = .secondaryLabelColor
        hint.frame = NSRect(x: 12, y: 12, width: 200, height: 16)
        hint.autoresizingMask = [.maxXMargin]
        container.addSubview(hint)

        let copyBtn = NSButton(title: "复制", target: nil, action: nil)
        copyBtn.bezelStyle = .rounded
        copyBtn.frame = NSRect(x: size.width - 76, y: 8, width: 64, height: 24)
        copyBtn.autoresizingMask = [.minXMargin]
        copyBtn.target = self
        copyBtn.action = #selector(copyTapped)
        container.addSubview(copyBtn)

        contentView = container
    }

    @objc private func copyTapped() {
        guard let sv = contentView?.subviews.compactMap({ $0 as? NSScrollView }).first,
              let tv = sv.documentView as? NSTextView else { return }
        Clipboard.copyText(tv.string)
        title = "OCR 文字（已复制 ✓）"
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) { [weak self] in
            self?.title = "OCR 文字（已复制到剪贴板）"
        }
    }

    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { close() }  // Esc closes even when the text view is first responder
        else { super.keyDown(with: event) }
    }

    override var canBecomeKey: Bool { true }
}
