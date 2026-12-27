import AppKit
import GGCopyCore

/// Settings window content (built in code — no storyboards).
final class SettingsViewController: NSViewController {
    private var settings: AppSettings
    private let onChange: (AppSettings) -> Void
    private var controls: [String: NSControl] = [:]

    init(settings: AppSettings, onChange: @escaping (AppSettings) -> Void) {
        self.settings = settings
        self.onChange = onChange
        super.init(nibName: nil, bundle: nil)
    }
    required init?(coder: NSCoder) { fatalError() }

    override func loadView() {
        let scroll = NSScrollView(frame: NSRect(x: 0, y: 0, width: 520, height: 520))
        let root = NSView(frame: NSRect(x: 0, y: 0, width: 520, height: 760))
        scroll.documentView = root
        scroll.hasVerticalScroller = true
        view = scroll

        var y: CGFloat = 740
        func section(_ title: String) { let l = NSTextField(labelWithString: title); l.font = .boldSystemFont(ofSize: 13); l.frame = NSRect(x: 20, y: y, width: 480, height: 20); root.addSubview(l); y -= 30 }
        func row(_ label: String, _ control: NSControl, width: CGFloat = 220, hint: String = "") {
            let l = NSTextField(labelWithString: label); l.frame = NSRect(x: 20, y: y + 2, width: 150, height: 20); root.addSubview(l)
            control.frame = NSRect(x: 180, y: y - 2, width: width, height: 24); root.addSubview(control)
            if !hint.isEmpty { let h = NSTextField(labelWithString: hint); h.font = .systemFont(ofSize: 11); h.textColor = .secondaryLabelColor; h.frame = NSRect(x: 180, y: y - 18, width: 320, height: 16); root.addSubview(h) }
            y -= hint.isEmpty ? 32 : 46
        }
        func popup(_ items: [String], selected: Int, action: Selector) -> NSPopUpButton {
            let p = NSPopUpButton(frame: .zero, pullsDown: false); p.addItems(withTitles: items); p.selectItem(at: selected); p.target = self; p.action = action; return p
        }
        func checkbox(_ title: String, value: Bool, action: Selector) -> NSButton {
            let c = NSButton(checkboxWithTitle: title, target: self, action: action); c.state = value ? .on : .off; return c
        }
        func hotkeyField(_ action: HotkeyAction) -> NSControl {
            let b = makeButton(frame: NSRect(x: 0, y: 0, width: 120, height: 24), target: self, action: #selector(recordHotkey(_:)))
            b.title = settings.hotkeys[action]?.display ?? "—"
            b.bezelStyle = .rounded
            b.tag = HotkeyAction.allCases.firstIndex(of: action)!
            return b
        }

        section("快捷键")
        for a in HotkeyAction.allCases {
            let field = hotkeyField(a)
            row(a.label, field)
            controls["hk-\(a.rawValue)"] = field
        }
        y -= 10

        section("截图")
        let copy = popup(CopyBehavior.allCases.map(\.label), selected: CopyBehavior.allCases.firstIndex(of: settings.copyToClipboard)!, action: #selector(copyChanged(_:)))
        row("完成后", copy)
        let fmt = popup(ImageFormat.allCases.map(\.label), selected: ImageFormat.allCases.firstIndex(of: settings.imageFormat)!, action: #selector(formatChanged(_:)))
        row("图片格式", fmt)
        let quality = makeSlider(value: settings.jpegQuality, min: 0.3, max: 1, target: self, action: #selector(qualityChanged(_:)))
        row("JPEG 质量", quality, hint: "仅 JPEG/HEIC 生效")
        let folder = makeButton(frame: NSRect(x: 0, y: 0, width: 260, height: 24), target: self, action: #selector(chooseFolder(_:)))
        folder.title = settings.saveFolder; folder.bezelStyle = .rounded
        row("保存目录", folder, width: 260)
        let pattern = NSTextField(string: settings.fileNamePattern); pattern.target = self; pattern.action = #selector(patternChanged(_:))
        row("文件名", pattern, hint: "支持 yyyyMMdd HHmmss 等日期占位")
        controls["pattern"] = pattern
        let mag = checkbox("显示放大镜（取色）", value: settings.showMagnifier, action: #selector(toggleMagnifier(_:)))
        row("", mag, width: 220)
        let win = checkbox("自动检测窗口边界", value: settings.detectWindows, action: #selector(toggleWindows(_:)))
        row("", win, width: 220)
        let snap = checkbox("选区边缘吸附", value: settings.snapToEdges, action: #selector(toggleSnap(_:)))
        row("", snap, width: 220)
        y -= 10

        section("贴图")
        let pinTop = checkbox("贴图始终置顶", value: settings.pinAlwaysOnTop, action: #selector(togglePinTop(_:)))
        row("", pinTop, width: 220)
        let pinShadow = checkbox("贴图显示阴影", value: settings.pinShadow, action: #selector(togglePinShadow(_:)))
        row("", pinShadow, width: 220)
        let pinOpacity = makeSlider(value: settings.pinOpacity, min: 0.2, max: 1, target: self, action: #selector(pinOpacityChanged(_:)))
        row("默认透明度", pinOpacity)
        let hist = makeSlider(value: Double(settings.historyLimit), min: 0, max: 200, target: self, action: #selector(historyChanged(_:)))
        row("历史记录上限", hist, hint: "0 = 不保留")
        y -= 10

        section("通用")
        let login = checkbox("开机自动启动", value: settings.launchAtLogin, action: #selector(toggleLogin(_:)))
        row("", login, width: 220)
        let reset = makeButton(frame: NSRect(x: 0, y: 0, width: 140, height: 24), target: self, action: #selector(resetDefaults(_:)))
        reset.title = "恢复默认设置"; reset.bezelStyle = .rounded
        row("", reset, width: 140)

        root.frame.size = NSSize(width: 520, height: 760 - y + 20)
        scroll.documentView?.scroll(NSPoint(x: 0, y: 760 - 520))
    }

    private func commit() { onChange(settings) }

    @objc private func copyChanged(_ s: NSPopUpButton) { settings.copyToClipboard = CopyBehavior.allCases[s.indexOfSelectedItem]; commit() }
    @objc private func formatChanged(_ s: NSPopUpButton) { settings.imageFormat = ImageFormat.allCases[s.indexOfSelectedItem]; commit() }
    @objc private func qualityChanged(_ s: NSSlider) { settings.jpegQuality = s.doubleValue; commit() }
    @objc private func patternChanged(_ t: NSTextField) { settings.fileNamePattern = t.stringValue; commit() }
    @objc private func toggleMagnifier(_ b: NSButton) { settings.showMagnifier = b.state == .on; commit() }
    @objc private func toggleWindows(_ b: NSButton) { settings.detectWindows = b.state == .on; commit() }
    @objc private func toggleSnap(_ b: NSButton) { settings.snapToEdges = b.state == .on; commit() }
    @objc private func togglePinTop(_ b: NSButton) { settings.pinAlwaysOnTop = b.state == .on; commit() }
    @objc private func togglePinShadow(_ b: NSButton) { settings.pinShadow = b.state == .on; commit() }
    @objc private func pinOpacityChanged(_ s: NSSlider) { settings.pinOpacity = s.doubleValue; commit() }
    @objc private func historyChanged(_ s: NSSlider) { settings.historyLimit = Int(s.doubleValue); commit() }
    @objc private func toggleLogin(_ b: NSButton) { settings.launchAtLogin = b.state == .on; commit() }
    @objc private func resetDefaults(_ s: NSButton) { settings = AppSettings(); settings.save(); onChange(settings); view.window?.close() }

    @objc private func chooseFolder(_ b: NSButton) {
        let p = NSOpenPanel(); p.canChooseDirectories = true; p.canChooseFiles = false; p.allowsMultipleSelection = false
        if p.runModal() == .OK, let url = p.url {
            settings.saveFolder = url.path
            b.title = url.path
            commit()
        }
    }

    /// Click a hotkey button, then press the new key combo.
    private var recording: HotkeyAction? = nil
    private var monitor: Any? = nil
    @objc private func recordHotkey(_ b: NSButton) {
        let action = HotkeyAction.allCases[b.tag]
        recording = action
        b.title = "请按下新快捷键…"
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] e in
            guard let self else { return e }
            if e.keyCode == 53 { self.finishRecording(nil, button: b); return nil }   // esc cancels
            let key = HotkeyMonitor.keyString(fromKeyCode: Int(e.keyCode))
            var mods = HotkeyMonitor.modifiers(fromFlags: e.modifierFlags)
            if key == "shift" || key == "cmd" || key == "alt" || key == "ctrl" { mods = [] }
            let hk = Hotkey(modifiers: mods, key: key)
            self.finishRecording(hk, button: b)
            return nil
        }
    }
    private func finishRecording(_ hk: Hotkey?, button: NSButton) {
        if let m = monitor { NSEvent.removeMonitor(m) }
        monitor = nil
        if let hk, let action = recording {
            settings.hotkeys[action] = hk
            button.title = hk.display
            commit()
        } else {
            button.title = recording.flatMap { settings.hotkeys[$0]?.display } ?? "—"
        }
        recording = nil
    }
}

func makeSlider(value: Double, min: Double, max: Double, target: AnyObject?, action: Selector?) -> NSSlider {
    let s = NSSlider(value: value, minValue: min, maxValue: max, target: target, action: action)
    return s
}
