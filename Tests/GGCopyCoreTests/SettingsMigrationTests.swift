import XCTest
@testable import GGCopyCore

final class SettingsMigrationTests: XCTestCase {
    /// Simulates a settings.json written by v0.1 (bare F1/F3, no hotkeySchema key).
    func testLegacyBareFunctionKeysMigrateToCmdShift() throws {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("ggcopy-migration-\(UUID().uuidString).json")
        let legacyJSON = """
        {"hotkeys":["toggleColors",{"key":"f3","modifiers":["shift"]},"quickSave",{"key":"s","modifiers":["cmd","ctrl"]},"pasteImage",{"modifiers":[],"key":"f3"},"startCapture",{"modifiers":[],"key":"f1"}],"copyToClipboard":"always","imageFormat":"png","jpegQuality":0.9,"saveFolder":"~/Pictures/GGCopy","fileNamePattern":"GGCopy-yyyyMMdd-HHmmss","launchAtLogin":false,"showMagnifier":true,"magnifierSize":120,"detectWindows":true,"snapToEdges":true,"defaultColor":{"r":1.0,"g":0.2,"b":0.2,"a":1.0},"defaultStrokeWidth":3.0,"historyLimit":30,"pinOpacity":1.0,"pinAlwaysOnTop":true,"pinShadow":true,"language":"zh-Hans","firstRunDone":true}
        """
        try legacyJSON.data(using: .utf8)!.write(to: tmp)
        let settings = AppSettings.load(from: tmp)
        XCTAssertEqual(settings.hotkeys[.startCapture], Hotkey(modifiers: [.command, .shift], key: "a"), "bare F1 must migrate to Cmd+Shift+A")
        XCTAssertEqual(settings.hotkeys[.pasteImage], Hotkey(modifiers: [.command, .shift], key: "p"), "bare F3 must migrate to Cmd+Shift+P")
        XCTAssertEqual(settings.hotkeySchema, 2)
        // user-customised bindings must be left alone
        XCTAssertEqual(settings.hotkeys[.quickSave], Hotkey(modifiers: [.command, .control], key: "s"))
        // and the file must be rewritten so the migration is persistent
        let rewritten = try JSONDecoder().decode(AppSettings.self, from: Data(contentsOf: tmp))
        XCTAssertEqual(rewritten.hotkeys[.startCapture]?.key, "a")
        XCTAssertEqual(rewritten.hotkeySchema, 2)
    }
}
