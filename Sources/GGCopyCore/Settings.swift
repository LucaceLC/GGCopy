import Foundation

public enum ImageFormat: String, Codable, CaseIterable, Sendable {
    case png, jpeg, heic
    public var label: String {
        switch self { case .png: return "PNG（无损）"; case .jpeg: return "JPEG（体积小）"; case .heic: return "HEIC（高压缩）" }
    }
    public var fileExtension: String { rawValue }
}

public enum CopyBehavior: String, Codable, CaseIterable, Sendable {
    case always, never, ask
    public var label: String {
        switch self { case .always: return "总是复制到剪贴板"; case .never: return "从不"; case .ask: return "每次询问" }
    }
}

/// Persisted user settings. Codable for JSON in Application Support.
public struct AppSettings: Codable, Equatable, Sendable {
    public var hotkeys: [HotkeyAction: Hotkey] = [
        .startCapture: .init(modifiers: [.command, .shift], key: "a"),
        .pasteImage: .init(modifiers: [.command, .shift], key: "p"),
        .toggleColors: .init(modifiers: [.command, .shift], key: "h"),
        .quickSave: .init(modifiers: [.command, .control], key: "s"),
    ]
    public var copyToClipboard: CopyBehavior = .always
    public var imageFormat: ImageFormat = .png
    public var jpegQuality: Double = 0.9
    public var saveFolder: String = "~/Pictures/GGCopy"
    public var fileNamePattern: String = "GGCopy-yyyyMMdd-HHmmss"
    public var launchAtLogin: Bool = false
    public var showMagnifier: Bool = true
    public var magnifierSize: Double = 120
    public var detectWindows: Bool = true
    public var snapToEdges: Bool = true
    public var defaultColor: AnnotationColor = .red
    public var defaultStrokeWidth: Double = StrokePreset.standard.rawValue
    public var defaultFilled: Bool = false
    public var historyLimit: Int = 30
    public var pinOpacity: Double = 1.0
    public var pinAlwaysOnTop: Bool = true
    public var pinShadow: Bool = true
    public var language: String = "zh-Hans"
    public var firstRunDone: Bool = false
    /// Bumped when default hotkeys change so existing installs migrate automatically.
    /// Optional so settings.json written by older builds (no key) still decodes.
    public var hotkeySchema: Int? = 2

    public init() {}

    private enum CodingKeys: String, CodingKey {
        case hotkeys, copyToClipboard, imageFormat, jpegQuality, saveFolder, fileNamePattern
        case launchAtLogin, showMagnifier, magnifierSize, detectWindows, snapToEdges
        case defaultColor, defaultStrokeWidth, defaultFilled
        case historyLimit, pinOpacity, pinAlwaysOnTop, pinShadow, language, firstRunDone, hotkeySchema
    }

    /// Tolerant decoder: settings.json written by older builds may lack newer keys.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        if let h = try? c.decode([HotkeyAction: Hotkey].self, forKey: .hotkeys) { hotkeys = h }
        if let v = try? c.decode(CopyBehavior.self, forKey: .copyToClipboard) { copyToClipboard = v }
        if let v = try? c.decode(ImageFormat.self, forKey: .imageFormat) { imageFormat = v }
        if let v = try? c.decode(Double.self, forKey: .jpegQuality), (0..<1).contains(v) { jpegQuality = v }
        if let v = try? c.decode(String.self, forKey: .saveFolder) { saveFolder = v }
        if let v = try? c.decode(String.self, forKey: .fileNamePattern) { fileNamePattern = v }
        if let v = try? c.decode(Bool.self, forKey: .launchAtLogin) { launchAtLogin = v }
        if let v = try? c.decode(Bool.self, forKey: .showMagnifier) { showMagnifier = v }
        if let v = try? c.decode(Double.self, forKey: .magnifierSize), v > 40 { magnifierSize = v }
        if let v = try? c.decode(Bool.self, forKey: .detectWindows) { detectWindows = v }
        if let v = try? c.decode(Bool.self, forKey: .snapToEdges) { snapToEdges = v }
        if let v = try? c.decode(AnnotationColor.self, forKey: .defaultColor) { defaultColor = v }
        if let v = try? c.decode(Double.self, forKey: .defaultStrokeWidth), v >= 1 { defaultStrokeWidth = v }
        if let v = try? c.decode(Bool.self, forKey: .defaultFilled) { defaultFilled = v }
        if let v = try? c.decode(Int.self, forKey: .historyLimit), v >= 0 { historyLimit = v }
        if let v = try? c.decode(Double.self, forKey: .pinOpacity), v > 0 { pinOpacity = v }
        if let v = try? c.decode(Bool.self, forKey: .pinAlwaysOnTop) { pinAlwaysOnTop = v }
        if let v = try? c.decode(Bool.self, forKey: .pinShadow) { pinShadow = v }
        if let v = try? c.decode(String.self, forKey: .language) { language = v }
        if let v = try? c.decode(Bool.self, forKey: .firstRunDone) { firstRunDone = v }
        self.hotkeySchema = try? c.decodeIfPresent(Int.self, forKey: .hotkeySchema)
    }

    // MARK: - Default storage

    public static var defaultURL: URL {
        let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("GGCopy", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir.appendingPathComponent("settings.json")
    }

    public static func load(from url: URL = defaultURL) -> AppSettings {
        guard let data = try? Data(contentsOf: url) else {
            debugLog("settings: no file at \(url.path)")
            return AppSettings()
        }
        guard var settings = try? JSONDecoder().decode(AppSettings.self, from: data) else {
            debugLog("settings: decode FAILED for \(data.count) bytes")
            return AppSettings()
        }
        debugLog("settings: loaded schema=\(settings.hotkeySchema ?? -1)")
        // v0.1 shipped bare F1/F3 defaults which are unusable on MacBook keyboards (fn required).
        // Migrate any still-vanilla legacy binding to the new Cmd+Shift combos exactly once.
        if (settings.hotkeySchema ?? 0) < 2 {
            let legacy: [HotkeyAction: Hotkey] = [
                .startCapture: Hotkey(key: "f1"),
                .pasteImage: Hotkey(key: "f3"),
                .toggleColors: Hotkey(modifiers: [.shift], key: "f3"),
            ]
            for (action, old) in legacy where settings.hotkeys[action] == old {
                settings.hotkeys[action] = action.defaultHotkey
            }
            settings.hotkeySchema = 2
            settings.save(to: url)
        }
        return settings
    }

    private static func debugLog(_ m: String) {
        let line = "[settings] \(m)\n"
        if let h = try? FileHandle(forWritingTo: URL(fileURLWithPath: "/tmp/ggcopy.log")) { h.seekToEndOfFile(); h.write(line.data(using: .utf8)!); try? h.close() }
    }

    public func save(to url: URL = defaultURL) {
        if let data = try? JSONEncoder().encode(self) {
            try? data.write(to: url, options: .atomic)
        }
    }

    /// Expand `~` and create the folder if needed.
    public func resolvedSaveFolder() -> URL {
        let path = (saveFolder as NSString).expandingTildeInPath
        let url = URL(fileURLWithPath: path)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    /// Format file name from pattern with date tokens.
    public func fileName(for date: Date = Date()) -> String {
        let fmt = DateFormatter()
        fmt.locale = Locale(identifier: "en_US_POSIX")
        let tokens: [(String, String)] = [("yyyyMMdd", "yyyyMMdd"), ("HHmmss", "HHmmss"), ("yyyy", "yyyy"), ("MM", "MM"), ("dd", "dd"), ("HH", "HH"), ("mm", "mm"), ("ss", "ss")]
        var pattern = fileNamePattern
        for (token, format) in tokens where pattern.contains(token) {
            fmt.dateFormat = format
            pattern = pattern.replacingOccurrences(of: token, with: fmt.string(from: date))
        }
        return pattern + "." + imageFormat.fileExtension
    }
}

/// Screenshot history entry metadata (images stored on disk).
public struct HistoryEntry: Codable, Equatable, Identifiable, Sendable {
    public var id: UUID
    public var date: Date
    public var fileURL: URL
    public var width: Int
    public var height: Int
    public var pinned: Bool

    public init(id: UUID = UUID(), date: Date = Date(), fileURL: URL, width: Int, height: Int, pinned: Bool = false) {
        self.id = id; self.date = date; self.fileURL = fileURL; self.width = width; self.height = height; self.pinned = pinned
    }
}
