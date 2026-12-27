import Foundation

/// A keyboard hotkey: modifiers + key. Stored as a stable string like "F1", "cmd+shift+A".
public struct Hotkey: Equatable, Codable, Sendable {
    public var modifiers: Set<Modifier>
    public var key: String

    public init(modifiers: Set<Modifier> = [], key: String) {
        self.modifiers = modifiers
        self.key = key.lowercased()
    }

    public enum Modifier: String, Codable, CaseIterable, Sendable {
        case command = "cmd"
        case option = "alt"
        case control = "ctrl"
        case shift = "shift"
    }

    /// Parse "cmd+shift+a", "F1", "Ctrl+Alt+T". Unknown tokens are ignored.
    public static func parse(_ raw: String) -> Hotkey? {
        let parts = raw.split(separator: "+").map { $0.trimmingCharacters(in: .whitespaces).lowercased() }.filter { !$0.isEmpty }
        guard let key = parts.last else { return nil }
        var mods = Set<Modifier>()
        for token in parts.dropLast() {
            switch token {
            case "cmd", "command", "⌘": mods.insert(.command)
            case "alt", "option", "opt", "⌥": mods.insert(.option)
            case "ctrl", "control", "⌃": mods.insert(.control)
            case "shift", "⇧": mods.insert(.shift)
            default: break
            }
        }
        // If a single token was given it must be a key, not a bare modifier.
        if parts.count == 1, ["cmd", "command", "alt", "option", "ctrl", "control", "shift"].contains(key) { return nil }
        return Hotkey(modifiers: mods, key: key)
    }

    public var display: String {
        var parts: [String] = []
        if modifiers.contains(.control) { parts.append("⌃") }
        if modifiers.contains(.option) { parts.append("⌥") }
        if modifiers.contains(.shift) { parts.append("⇧") }
        if modifiers.contains(.command) { parts.append("⌘") }
        parts.append(Self.displayKey(key))
        return parts.joined()
    }

    public static func displayKey(_ key: String) -> String {
        switch key.lowercased() {
        case "space": return "Space"
        case "return", "enter": return "↩"
        case "escape", "esc": return "⎋"
        case "tab": return "⇥"
        case "delete", "backspace": return "⌫"
        case "up": return "↑"
        case "down": return "↓"
        case "left": return "←"
        case "right": return "→"
        default:
            if key.count == 1 { return key.uppercased() }
            return key.uppercased()
        }
    }

    /// Whether this hotkey is only modifiers + a function key (F1...F19) - simplest for screenshots.
    public var isFunctionKey: Bool {
        if let n = Int(key.dropFirst()), key.first == "f", (1...19).contains(n) { return true }
        return false
    }
}

/// Action identifiers persisted in settings.
public enum HotkeyAction: String, Codable, CaseIterable, Sendable {
    case startCapture      // begin region screenshot
    case pasteImage        // pin last screenshot / clipboard image to screen
    case toggleColors      // show/hide all pinned images
    case quickSave         // save last screenshot

    /// Defaults avoid bare function keys: MacBook keyboards need fn+F1, which is awkward.
    public var defaultHotkey: Hotkey {
        switch self {
        case .startCapture: return Hotkey(modifiers: [.command, .shift], key: "a")
        case .pasteImage:   return Hotkey(modifiers: [.command, .shift], key: "p")
        case .toggleColors: return Hotkey(modifiers: [.command, .shift], key: "h")
        case .quickSave:    return Hotkey(modifiers: [.command, .control], key: "s")
        }
    }

    public var label: String {
        switch self {
        case .startCapture: return "截图"
        case .pasteImage: return "贴图"
        case .toggleColors: return "显示/隐藏贴图"
        case .quickSave: return "快速保存"
        }
    }
}
