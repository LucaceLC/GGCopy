import AppKit
import Carbon
import GGCopyCore

/// Global hotkeys via Carbon RegisterEventHotKey.
///
/// NSEvent.addGlobalMonitorForEvents is NOT reliable for MacBook function keys:
/// on Apple Silicon / Touch Bar keyboards the system consumes the media-mode key
/// before it reaches NSEvent monitors, and global key monitors also require
/// Input Monitoring permission. RegisterEventHotKey is the OS-level API used by
/// Raycast/Alfred and receives fn+F1 as F1 without extra TCC permissions.
final class HotkeyMonitor {
    typealias Handler = (HotkeyAction) -> Void

    private struct Registration {
        let ref: EventHotKeyRef?
        let carbonID: UInt32
    }

    private var bindings: [HotkeyAction: Hotkey] = [:]
    private var registrations: [HotkeyAction: Registration] = [:]
    private var handler: Handler?
    private var handlerInstalled = false

    deinit { stop() }

    func start(bindings: [HotkeyAction: Hotkey], handler: @escaping Handler) {
        stop()
        self.bindings = bindings
        self.handler = handler
        installEventHandlerIfNeeded()
        reregisterAll()
        GGLog.write("Carbon hotkeys installed actions=\(bindings.map { "\($0.key.rawValue):\($0.value.display)" }.sorted().joined(separator: " "))")
    }

    func update(bindings: [HotkeyAction: Hotkey]) {
        self.bindings = bindings
        reregisterAll()
    }

    func stop() {
        for (_, reg) in registrations {
            if let ref = reg.ref { UnregisterEventHotKey(ref) }
        }
        registrations.removeAll()
        if handlerInstalled {
            if let h = appEventHandler { RemoveEventHandler(h) }
            appEventHandler = nil
            handlerInstalled = false
            Self.current = nil
        }
    }

    // MARK: - Carbon plumbing

    private var appEventHandler: EventHandlerRef?
    private static var current: HotkeyMonitor?
    private static let hotkeySignature: OSType = {
        let bytes: [UInt8] = [0x47, 0x47, 0x43, 0x43] // "GGCC"
        return bytes.reduce(0) { ($0 << 8) | OSType($1) }
    }()

    private func installEventHandlerIfNeeded() {
        guard !handlerInstalled else { return }
        var eventType = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        let status = InstallEventHandler(
            GetApplicationEventTarget(),
            { _, event, _ -> OSStatus in
                guard let event else { return noErr }
                var hk = EventHotKeyID()
                let result = GetEventParameter(
                    event,
                    EventParamName(kEventParamDirectObject),
                    EventParamType(typeEventHotKeyID),
                    nil,
                    MemoryLayout<EventHotKeyID>.size,
                    nil,
                    &hk
                )
                guard result == noErr, hk.signature == HotkeyMonitor.hotkeySignature,
                      let monitor = HotkeyMonitor.current,
                      let action = HotkeyAction.allCases.first(where: { $0.carbonHotKeyID == hk.id })
                else { return result }
                DispatchQueue.main.async {
                    GGLog.write("hotkey fired: \(action.rawValue) (carbon)")
                    monitor.handler?(action)
                }
                return noErr
            },
            1,
            &eventType,
            nil,
            &appEventHandler
        )
        if status == noErr {
            handlerInstalled = true
            Self.current = self
        } else {
            GGLog.write("Carbon hotkey handler install failed status=\(status)")
        }
    }

    private func reregisterAll() {
        for (_, reg) in registrations {
            if let ref = reg.ref { UnregisterEventHotKey(ref) }
        }
        registrations.removeAll()

        for action in HotkeyAction.allCases {
            guard let hotkey = bindings[action], let code = Self.carbonKeyCode(for: hotkey.key) else {
                if bindings[action] != nil {
                    GGLog.write("hotkey unsupported for Carbon registration: \(action.rawValue)")
                }
                continue
            }
            let hotKeyID = EventHotKeyID(signature: Self.hotkeySignature, id: action.carbonHotKeyID)
            var ref: EventHotKeyRef?
            let status = RegisterEventHotKey(
                code,
                Self.carbonModifiers(for: hotkey.modifiers),
                hotKeyID,
                GetApplicationEventTarget(),
                0,
                &ref
            )
            if status == noErr {
                registrations[action] = Registration(ref: ref, carbonID: action.carbonHotKeyID)
            } else {
                GGLog.write("hotkey register failed: \(action.rawValue) status=\(status)")
            }
        }
    }

    // MARK: - Key mapping (used by Settings recording and overlay)

    static func keyString(from event: CGEvent) -> String {
        keyString(fromKeyCode: Int(event.getIntegerValueField(.keyboardEventKeycode)))
    }
    static func keyString(fromKeycode code: UInt16) -> String { keyString(fromKeyCode: Int(code)) }

    static let keyCodeMap: [Int: String] = [
        0: "a", 1: "s", 2: "d", 3: "f", 4: "h", 5: "g", 6: "z", 7: "x", 8: "c", 9: "v", 11: "b", 12: "q", 13: "w", 14: "e",
        15: "r", 16: "y", 17: "t", 18: "1", 19: "2", 20: "3", 21: "4", 22: "6", 23: "5", 24: "=", 25: "9", 26: "7", 27: "-",
        28: "8", 29: "0", 30: "]", 31: "o", 32: "u", 33: "[", 34: "i", 35: "p", 36: "return", 37: "l", 38: "j", 39: "'",
        40: "k", 41: ";", 42: "\\", 43: ",", 44: "/", 45: "n", 46: "m", 47: ".", 48: "tab", 49: "space", 50: "`",
        51: "delete", 53: "escape", 64: "f17", 79: "f18", 80: "f19", 90: "f20",
        96: "f5", 97: "f6", 98: "f7", 99: "f3", 100: "f8", 101: "f9", 103: "f11",
        105: "f13", 106: "f16", 107: "f14", 109: "f10", 111: "f12", 113: "f15",
        118: "f4", 120: "f2", 122: "f1",
        123: "left", 124: "right", 125: "down", 126: "up",
    ]

    static func keyString(fromKeyCode code: Int) -> String {
        keyCodeMap[code] ?? "k\(code)"
    }

    static func modifiers(from event: CGEvent) -> Set<Hotkey.Modifier> {
        modifiers(fromFlags: NSEvent.ModifierFlags(rawValue: UInt(event.flags.rawValue)))
    }

    /// Device-independent modifier flags only (strips fn, capsLock, numericPad, help).
    /// MacBook users press fn+F1 for a real F1; the fn bit must not break matching.
    static func modifiers(fromFlags flags: NSEvent.ModifierFlags) -> Set<Hotkey.Modifier> {
        let relevant: NSEvent.ModifierFlags = [.command, .option, .control, .shift]
        let f = flags.intersection(relevant)
        var set = Set<Hotkey.Modifier>()
        if f.contains(.command) { set.insert(.command) }
        if f.contains(.option) { set.insert(.option) }
        if f.contains(.control) { set.insert(.control) }
        if f.contains(.shift) { set.insert(.shift) }
        return set
    }

    // MARK: - Carbon conversion

    static func carbonKeyCode(for key: String) -> UInt32? {
        let normalized = key.lowercased()
        if let entry = keyCodeMap.first(where: { $0.value == normalized }) {
            return UInt32(entry.key)
        }
        return nil
    }

    static func carbonModifiers(for modifiers: Set<Hotkey.Modifier>) -> UInt32 {
        var result: UInt32 = 0
        if modifiers.contains(.command) { result |= UInt32(cmdKey) }
        if modifiers.contains(.option) { result |= UInt32(optionKey) }
        if modifiers.contains(.control) { result |= UInt32(controlKey) }
        if modifiers.contains(.shift) { result |= UInt32(shiftKey) }
        return result
    }
}

private extension HotkeyAction {
    /// Stable numeric Carbon hotkey IDs, ordered by allCases.
    var carbonHotKeyID: UInt32 {
        UInt32(HotkeyAction.allCases.firstIndex(of: self) ?? 0) + 1
    }
}
