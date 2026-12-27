import AppKit
import ServiceManagement
import ScreenCaptureKit
import GGCopyCore

/// Main entry. Lives in the menu bar (no dock icon) like Snipaste.
final class AppDelegate: NSObject, NSApplicationDelegate {
    private var statusItem: NSStatusItem!
    private var settings: AppSettings
    private let history = HistoryStore()
    private var hotkeys = HotkeyMonitor()
    private var overlayWindow: OverlayWindow?
    private var overlayController: OverlayController?
    private var pins: [PinnedImageWindow] = []
    private var ocrWindows: [OCRTextWindow] = []
    /// Browsing history of pin images (bounded to 30). Snipaste-style: press the
    /// capture hotkey, then ← /  to flip through past pins anchored at the mouse.
    /// Each entry stores the image plus its ORIGINAL frame (position+size) from the
    /// moment the pin was created, so browsing restores the exact original geometry.
    private struct PinHistoryEntry {
        let image: NSImage
        let frame: NSRect
    }
    private var pinHistory: [PinHistoryEntry] = []
    private var pinHistoryIndex: Int? = nil
    private var browsePin: PinnedImageWindow? = nil
    private var lastFocusedPin: PinnedImageWindow? = nil
    private var capturing = false
    private var lastHotkeyFire: [HotkeyAction: Date] = [:]
    private var settingsWindow: NSWindow?

    override init() {
        settings = AppSettings.load()
        super.init()
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)   // menu bar app
        setupStatusItem()
        // Track which pin is focused for / history browsing.
        NotificationCenter.default.addObserver(
            forName: NSWindow.didBecomeKeyNotification, object: nil, queue: .main
        ) { [weak self] note in
            guard let self, let w = note.object as? PinnedImageWindow, self.pins.contains(w) else { return }
            self.lastFocusedPin = w
        }
        GGLog.write("launched, screenPermission=\(ScreenCapturer.shared.hasPermission)")
        hotkeys.start(bindings: settings.hotkeys) { [weak self] action in
            GGLog.write("hotkey fired: \(action.rawValue)")
            self?.handle(action)
        }
        Task { await ScreenCapturer.shared.ensurePermission() }
        if settings.launchAtLogin { enableLaunchAtLogin(true) }
        if CommandLine.arguments.contains("--snapshot-ui") {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { self.snapshotUI() }
        }
        if CommandLine.arguments.contains("--self-test-pin") {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { self.selfTestPinEdit() }
        }
        if CommandLine.arguments.contains("--capture") {
            Task { @MainActor in
                try? await Task.sleep(nanoseconds: 400_000_000)
                self.startCapture()
            }
        }
        // Show a quick hint on first run
        if !settings.firstRunDone {
            settings.firstRunDone = true
            settings.save()
            showNotification(title: "GGCopy 已启动", body: "按 \(settings.hotkeys[.startCapture]?.display ?? "⇧⌘A") 开始截图，\(settings.hotkeys[.pasteImage]?.display ?? "⇧⌘P") 贴图。")
        }
    }

    // MARK: - Status bar

    private func setupStatusItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let b = statusItem.button {
            // Configure template image properly; SF Symbols sized before assignment without
            // isTemplate=true can render blank in the menu bar on some macOS builds.
            if let sym = NSImage(systemSymbolName: "scissors", accessibilityDescription: "GGCopy") {
                let config = NSImage.SymbolConfiguration(pointSize: 14, weight: .medium)
                let configured = sym.withSymbolConfiguration(config) ?? sym
                configured.isTemplate = true
                b.image = configured
            } else {
                b.title = "GG"
            }
            b.toolTip = "GGCopy"
        }
        rebuildMenu()
    }

    private func rebuildMenu() {
        let menu = NSMenu()
        let capture = settings.hotkeys[.startCapture]?.display ?? "F1"
        let pin = settings.hotkeys[.pasteImage]?.display ?? "F3"
        menu.addItem(withTitle: "截图  \(capture)", action: #selector(startCapture), keyEquivalent: "")
        menu.addItem(withTitle: "贴图（剪贴板/上次截图）  \(pin)", action: #selector(pastePin), keyEquivalent: "")
        menu.addItem(withTitle: "历史记录", action: #selector(showHistory), keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: "设置…", action: #selector(openSettings), keyEquivalent: ",")
        let login = menu.addItem(withTitle: "开机启动", action: #selector(toggleLogin), keyEquivalent: "")
        login.state = settings.launchAtLogin ? .on : .off
        menu.addItem(.separator())
        menu.addItem(withTitle: "退出 GGCopy", action: #selector(quit), keyEquivalent: "q")
        statusItem.menu = menu
    }

    // MARK: - Hotkey actions

    private func handle(_ action: HotkeyAction) {
        // Debounce: key repeat / double-press must not stack captures.
        if let last = lastHotkeyFire[action], Date().timeIntervalSince(last) < 0.35 { return }
        lastHotkeyFire[action] = Date()
        switch action {
        case .startCapture: startCapture()
        case .pasteImage: pastePin()
        case .toggleColors:
            pins.forEach { $0.setOpacity($0.alphaValue < 0.95 ? 1 : 0.3) }
        case .quickSave: quickSave()
        }
    }

    @objc func startCapture() {
        guard !capturing else { return }
        capturing = true
        // If an overlay is already up (e.g. hotkey pressed again), drop it first.
        if overlayWindow != nil { dismissOverlay() }
        Task { @MainActor in
            defer { self.capturing = false }
            let ok = await ScreenCapturer.shared.ensurePermission()
            GGLog.write("ensurePermission=\(ok) preflight=\(ScreenCapturer.shared.hasPermission)")
            // Probe SCKit directly so we see the real TCC verdict, not just CGPreflight.
            if #available(macOS 12.3, *) {
                do {
                    let c = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
                    GGLog.write("SCKit OK displays=\(c.displays.count) windows=\(c.windows.count)")
                } catch { GGLog.write("SCKit error: \(error.localizedDescription)") }
            }
            guard ok else {
                showNotification(title: "需要屏幕录制权限", body: "请在 系统设置 → 隐私与安全性 → 屏幕录制 中允许 GGCopy")
                return
            }
            // Keep pins visible during capture — Snipaste-style "pin is part of the screen".
            // Users often want to capture a pinned image together with new screen content.
            // Temporarily raise pins above the capture layer so ScreenCaptureKit sees them,
            // then restore their normal level after the shot is taken.
            let pinnedLevels = pins.map { ($0, $0.level) }
            pins.forEach { $0.level = .screenSaver }  // same level as overlay; SCKit will include them
            try? await Task.sleep(nanoseconds: 80_000_000)
            do {
                let cap = try await ScreenCapturer.shared.capture(excluding: [])
                GGLog.write("captured \(cap.pixelWidth)x\(cap.pixelHeight)")
                self.showOverlay(with: cap)
            } catch {
                GGLog.write("capture error: \(error)")
                showNotification(title: "截图失败", body: error.localizedDescription)
            }
            // Restore pins to their normal levels after capture.
            for (pin, lvl) in pinnedLevels { pin.level = lvl }
        }
    }

    private func showOverlay(with capture: ScreenCapturer.Capture) {
        GGLog.write("showOverlay begin")
        let union = NSScreen.screens.reduce(CGRect.zero) { $0.union($1.frame) }
        let win = OverlayWindow(frame: union)
        GGLog.write("showOverlay window created union=\(union)")
        let ctrl = OverlayController(capture: capture, settings: settings, onFinish: { [weak self] image, rect, _, mode in
            self?.finishCapture(image: image, rect: rect, mode: mode)
        }, onCancel: { [weak self] in self?.dismissOverlay() })
        win.setFrame(union, display: true)
        GGLog.write("showOverlay accessing ctrl.view")
        win.contentView = ctrl.view
        GGLog.write("showOverlay contentView set")
        win.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        win.makeKey()
        overlayWindow = win
        GGLog.write("overlay shown frame=\(win.frame) isKey=\(win.isKeyWindow)")
        overlayController = ctrl
        // Keep the status item from being captured (it's fine) and prevent app from being frontmost-visible
        ctrl.becomeKey()
    }

    func dismissOverlay() {
        // Cancel any temporary browse pin from Snipaste-style navigation.
        if browsePin != nil { endPinBrowse(commit: false) }
        guard overlayWindow != nil else { return }
        GGLog.write("overlay dismissed")
        let win = overlayWindow
        overlayWindow = nil
        overlayController = nil
        // Order out immediately, but close AFTER the current event callback returns.
        win?.orderOut(nil)
        DispatchQueue.main.async { win?.close() }
    }

    /// Runs Vision OCR on the image: copies text to clipboard and opens an editable popup window.
    func recognizeAndCopy(_ image: NSImage, overlayRect: CGRect? = nil, nearScreenPoint: NSPoint? = nil) {
        guard let cg = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else {
            showNotification(title: "OCR 失败", body: "无法读取图像数据")
            return
        }
        Task { @MainActor in
            do {
                let text = try await OCRExtractor.recognize(cg)
                if text.isEmpty {
                    showNotification(title: "OCR 未识别到文字", body: "请确认选区内有清晰文字")
                    return
                }
                Clipboard.copyText(text)
                GGLog.write("ocr ok chars=\(text.count)")
                let popup = OCRTextWindow(ocrText: text, overlayRect: overlayRect, screenPoint: nearScreenPoint)
                ocrWindows.append(popup)
                popup.makeKeyAndOrderFront(nil)
                NSApp.activate(ignoringOtherApps: true)
            } catch {
                showNotification(title: "OCR 失败", body: error.localizedDescription)
                GGLog.write("ocr error: \(error.localizedDescription)")
            }
        }
    }

    private func finishCapture(image: NSImage, rect: CGRect, mode: OverlayController.FinishMode) {
        dismissOverlay()
        history.add(image, settings: settings)
        switch mode {
        case .save:
            let panel = NSSavePanel()
            panel.directoryURL = settings.resolvedSaveFolder()
            panel.nameFieldStringValue = settings.fileName()
            NSApp.activate(ignoringOtherApps: true)
            if panel.runModal() == .OK, let url = panel.url,
               let data = Clipboard.encode(image, format: settings.imageFormat, quality: settings.jpegQuality) {
                try? data.write(to: url, options: .atomic)
                showNotification(title: "已保存", body: url.lastPathComponent)
            }
        case .pin:
            if settings.copyToClipboard == .always { Clipboard.copy(image) }
            pin(image: image, at: rect)
        case .copy:
            if settings.copyToClipboard != .never {
                Clipboard.copy(image)
                showNotification(title: "已复制到剪贴板", body: "按 \(settings.hotkeys[.pasteImage]?.display ?? "⇧⌘P") 可贴图到桌面")
            }
        case .ocr:
            recognizeAndCopy(image, overlayRect: rect)
        }
        // Do NOT steal focus back to pins here; the caller (or user) decides who is key.
        pins.forEach { $0.orderFrontRegardless() }
    }

    @objc func pastePin() {
        guard let img = Clipboard.readImage() ?? history.lastImage else {
            showNotification(title: "剪贴板没有图片", body: "先截图或复制一张图片")
            return
        }
        pin(image: img)
    }

    func pin(image: NSImage, at overlayRect: CGRect? = nil) {
        let w = PinnedImageWindow(image: image, settings: settings, overlayRect: overlayRect)
        w.onClose = { [weak self] win in
            self?.pins.removeAll { $0 === win }
            if self?.lastFocusedPin === win { self?.lastFocusedPin = nil; self?.pinHistoryIndex = nil }
        }
        pins.append(w)
        // Snapshot the frame AT CREATION — user may drag/resize afterward;
        // history remembers where/size the pin first landed.
        let entry = PinHistoryEntry(image: image, frame: w.frame)
        if let last = pinHistory.last, last.image == image { } else {
            pinHistory.append(entry)
            if pinHistory.count > 30 { pinHistory.removeFirst(pinHistory.count - 30) }
        }
        pinHistoryIndex = pinHistory.count - 1
        lastFocusedPin = w
        w.makeKeyAndOrderFront(nil)
        w.makeKey()
    }

    /// Snipaste-style browse: called from the capture overlay when no selection exists.
    /// Left arrow = previous image, Right arrow = next image, anchored at the mouse.
    func browsePinHistory(atMouse: Bool, backward: Bool) {
        // Lazily create the browse pin under the mouse on the first press.
        if browsePin == nil {
            let mouse = NSEvent.mouseLocation
            guard let first = pinHistory.last else {
                showNotification(title: "还没有贴图历史", body: "先贴几张图再试")
                return
            }
            let w = PinnedImageWindow(image: first.image, settings: settings, overlayRect: nil)
            // Position: centered under the mouse, but sized to the ORIGINAL entry frame
            // so aspect ratio and perceived size match what was pinned before.
            let f = first.frame
            w.setFrame(NSRect(x: mouse.x - f.width / 2, y: mouse.y - f.height / 2,
                              width: f.width, height: f.height),
                       display: true, animate: false)
            // The capture overlay sits at screenSaver level — show the browse preview above it.
            w.level = .screenSaver
            browsePin = w
            pinHistoryIndex = pinHistory.count - 1
            w.orderFrontRegardless()
            GGLog.write("browse start idx=\(pinHistoryIndex!) total=\(pinHistory.count)")
            return
        }
        guard let pin = browsePin, let idx = pinHistoryIndex else { return }
        let next: Int
        if backward {
            guard idx > 0 else { GGLog.write("browse at oldest"); return }
            next = idx - 1
        } else {
            guard idx < pinHistory.count - 1 else { GGLog.write("browse at newest"); return }
            next = idx + 1
        }
        pinHistoryIndex = next
        let entry = pinHistory[next]
        pin.swapImageKeepFrame(entry.image)
        pin.setFrame(entry.frame, display: true, animate: false)
        GGLog.write("browse \(backward ? "back" : "fwd") idx=\(next) total=\(pinHistory.count)")
    }

    /// Called when the capture overlay is dismissed without pinning — remove the temp browse pin.
    func endPinBrowse(commit: Bool) {
        guard let pin = browsePin else { return }
        browsePin = nil
        if commit {
            // Keep the image on screen as a real pin.
            pin.level = settings.pinAlwaysOnTop ? .floating : .normal
            pinHistoryIndex = pinHistory.count - 1
            lastFocusedPin = pin
            pins.append(pin)
            pin.makeKeyAndOrderFront(nil)
            GGLog.write("browse committed")
        } else {
            pin.closePin()
            GGLog.write("browse cancelled")
        }
    }



    /// Renders the two toolbars to /tmp/ggcopy-ui-*.png for pixel-level visual QA.
    func snapshotUI() {
        let cg = CGContext(data: nil, width: 400, height: 220, bitsPerComponent: 8, bytesPerRow: 0,
                           space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        cg.setFillColor(NSColor(calibratedWhite: 0.55, alpha: 1).cgColor)
        cg.fill(CGRect(x: 0, y: 0, width: 400, height: 220))
        let cap = ScreenCapturer.Capture(cgImage: cg.makeImage()!, pixelWidth: 400, pixelHeight: 220, scale: 1,
                                         desktopSize: CGSize(width: 400, height: 220))
        let ctrl = OverlayController(capture: cap, settings: settings, onFinish: { _,_,_,_ in }, onCancel: {})
        let prop = ToolPropertyBar(controller: ctrl, settings: settings, tool: .rect)
        render(prop, to: "/tmp/ggcopy-ui-propbar.png")
        let pin = PinnedImageWindow(image: NSImage(size: NSSize(width: 200, height: 100)), settings: settings)
        pin.beginEdit()
        if let bar = pin.editingToolbar { render(bar, to: "/tmp/ggcopy-ui-pintoolbar.png") }
        pin.closePin()
        GGLog.write("UI snapshots written")
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { exit(0) }
    }

    private func render(_ view: NSView, to path: String) {
        let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds)!
        view.cacheDisplay(in: view.bounds, to: rep)
        try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
    }

    /// Regression harness for the embedded pin editor. No Screen Recording permission needed.
    /// Run: open -a /Applications/GGCopy.app --args --self-test-pin
    func selfTestPinEdit() {
        do {
            let image = NSImage(size: NSSize(width: 320, height: 180))
            image.lockFocus()
            NSColor(calibratedRed: 0.9, green: 0.9, blue: 0.9, alpha: 1).setFill()
            NSRect(x: 0, y: 0, width: 320, height: 180).fill()
            image.unlockFocus()
            let pin = PinnedImageWindow(image: image, settings: settings,
                                        overlayRect: CGRect(x: 100, y: 100, width: 320, height: 180))
            pin.makeKeyAndOrderFront(nil)
            let normalFrame = pin.frame

            pin.beginEdit()
            try check(pin.isEditing, "enter edit")
            try check(pin.frame.height > normalFrame.height, "toolbar grows below image")
            // Exercise real toolbar buttons (target/action wiring, not just model APIs).
            guard let toolbar = pin.editingToolbar else { throw selfTestError("toolbar missing") }
            let toolButton = toolbar.subviews.compactMap { $0 as? NSButton }.first { $0.tag == 0 && $0.image != nil }
            try check(toolButton != nil, "rect tool button exists")
            toolButton?.performClick(nil)
            try check(pin.drawingTool == .rect, "rect tool button arms tool")
            try check(toolbar.subviews.compactMap { $0 as? NSTextField }.isEmpty, "no stray text labels in pin toolbar")
            let swatches = toolbar.subviews.compactMap { $0 as? NSButton }.filter { $0.image == nil && $0.frame.width == 16 && $0.frame.height == 16 }
            try check(swatches.count == 16, "16 color swatches present (got \(swatches.count))")
            let ys = Set(swatches.map { Int($0.frame.minY) })
            try check(ys.count == 2, "swatches arranged in 2 rows (got \(ys.sorted()))")
            if let swatch = swatches.last { swatch.performClick(nil); try check(pin.drawingColor == AnnotationColor.palette[swatch.tag], "color swatch applies") }
            // Also verify ToolPropertyBar layout (used by screenshot overlay secondary bar)
            let dummyCtrl = OverlayController(capture: ScreenCapturer.Capture(cgImage: image.cgImage(forProposedRect: nil, context: nil, hints: nil)!, pixelWidth: 320, pixelHeight: 180, scale: 1, desktopSize: CGSize(width: 320, height: 180)), settings: settings, onFinish: { _,_,_,_ in }, onCancel: {})
            let propBar = ToolPropertyBar(controller: dummyCtrl, settings: settings, tool: .rect)
            try check(propBar.subviews.compactMap { $0 as? NSTextField }.isEmpty, "no text labels in overlay secondary bar")
            let propSwatches = propBar.subviews.compactMap { $0 as? NSButton }.filter { $0.image == nil && $0.frame.width == 17 && $0.frame.height == 17 }
            try check(propSwatches.count == 16, "overlay secondary bar has 16 swatches")
            try check(Set(propSwatches.map { Int($0.frame.minY) }).count == 2, "overlay swatches in 2 rows")
            let rectangle = Annotation(kind: .rect, x1: 0.1, y1: 0.1, x2: 0.8, y2: 0.8,
                                       color: AnnotationColor(hex: 0xFF3B30), strokeWidth: 8)
            pin.addEditAnnotation(rectangle)
            try check(pin.editHistory.current.count == 1, "annotation appended")
            pin.undoEdit()
            try check(pin.editHistory.current.isEmpty, "undo")
            pin.redoEdit()
            try check(pin.editHistory.current.count == 1, "redo")
            pin.finishEdit()
            try check(!pin.isEditing, "finish exits edit")
            try check(pin.frame == normalFrame, "finish restores window frame")
            try check(pin.image !== image, "finish rebakes image")
            try check(pin.image.cgImage(forProposedRect: nil, context: nil, hints: nil) != nil, "baked image valid")

            pin.beginEdit()
            pin.addEditAnnotation(Annotation(kind: .rect, x1: 0.2, y1: 0.2, x2: 0.4, y2: 0.4))
            pin.cancelEdit()
            try check(!pin.isEditing, "cancel exits edit")
            try check(pin.frame == normalFrame, "cancel restores window frame")
            pin.closePin()
            GGLog.write("SELF-TEST PASS: pin edit/draw/undo/redo/finish/cancel/close")
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { exit(0) }
        } catch {
            GGLog.write("SELF-TEST FAIL: \(error.localizedDescription)")
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { exit(1) }
        }
    }

    private func check(_ condition: Bool, _ label: String) throws {
        if !condition { throw selfTestError(label) }
    }
    private func selfTestError(_ label: String) -> NSError {
        NSError(domain: "GGCopySelfTest", code: 1, userInfo: [NSLocalizedDescriptionKey: label])
    }

    @objc func quickSave() {
        guard let img = history.lastImage else { showNotification(title: "没有截图", body: "先按 \(settings.hotkeys[.startCapture]?.display ?? "F1") 截图"); return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.png]
        panel.nameFieldStringValue = settings.fileName()
        if panel.runModal() == .OK, let url = panel.url, let data = Clipboard.encode(img, format: settings.imageFormat, quality: settings.jpegQuality) {
            try? data.write(to: url, options: .atomic)
        }
    }

    @objc func showHistory() {
        let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 640, height: 420), styleMask: [.titled, .closable, .resizable], backing: .buffered, defer: false)
        w.title = "GGCopy 历史记录"
        w.center()
        let vc = HistoryViewController(history: history, settings: settings) { [weak self] img in
            self?.pin(image: img)
            w.close()
        } onCopy: { img in Clipboard.copy(img) }
        w.contentViewController = vc
        w.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    @objc func openSettings() {
        if let w = settingsWindow { w.makeKeyAndOrderFront(nil); return }
        let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: 520), styleMask: [.titled, .closable], backing: .buffered, defer: false)
        w.title = "GGCopy 设置"
        w.center()
        let vc = SettingsViewController(settings: settings) { [weak self] s in
            self?.settings = s
            s.save()
            self?.hotkeys.update(bindings: s.hotkeys)
            self?.rebuildMenu()
            self?.enableLaunchAtLogin(s.launchAtLogin)
        }
        w.contentViewController = vc
        settingsWindow = w
        w.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    @objc func toggleLogin() {
        settings.launchAtLogin.toggle()
        settings.save()
        enableLaunchAtLogin(settings.launchAtLogin)
        rebuildMenu()
    }

    private func enableLaunchAtLogin(_ on: Bool) {
        if #available(macOS 13, *) {
            do { if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() } }
            catch { /* running unsigned from terminal: not available */ }
        }
    }

    @objc func quit() { NSApp.terminate(nil) }

    private func showNotification(title: String, body: String) {
        Notifier.show(title: title, body: body)
    }
}
