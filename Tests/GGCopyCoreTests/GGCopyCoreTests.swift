import XCTest
@testable import GGCopyCore

final class SelectionTests: XCTestCase {
    func testNormalizeNegativeDrag() {
        let r = SelectionRect(x: 100, y: 100, width: -50, height: -30).normalized
        XCTAssertEqual(r, SelectionRect(x: 50, y: 70, width: 50, height: 30))
    }
    func testFromAnchorCurrent() {
        let r = SelectionRect.from(anchor: (200, 300), current: (50, 100))
        XCTAssertEqual(r.x, 50); XCTAssertEqual(r.y, 100); XCTAssertEqual(r.width, 150); XCTAssertEqual(r.height, 200)
    }
    func testHandleDetection() {
        let r = SelectionRect(x: 10, y: 10, width: 100, height: 100)
        XCTAssertEqual(SelectionHandle.at(point: (10, 10), in: r), .topLeft)
        XCTAssertEqual(SelectionHandle.at(point: (110, 10), in: r), .topRight)
        XCTAssertEqual(SelectionHandle.at(point: (60, 10), in: r), .top)
        XCTAssertEqual(SelectionHandle.at(point: (60, 60), in: r), .body)
        XCTAssertNil(SelectionHandle.at(point: (200, 200), in: r))
    }
    func testResizeKeepsNormalized() {
        let r = SelectionRect(x: 10, y: 10, width: 100, height: 100)
        let moved = resize(r, handle: .topLeft, to: (150, 150))
        XCTAssertEqual(moved.x, 110); XCTAssertEqual(moved.y, 110); XCTAssertEqual(moved.width, 40); XCTAssertEqual(moved.height, 40)
    }
    func testMoveClampsToBounds() {
        let r = SelectionRect(x: 10, y: 10, width: 50, height: 50)
        let m = move(r, dx: -100, dy: 1000, within: SelectionRect(x: 0, y: 0, width: 500, height: 500))
        XCTAssertEqual(m.x, 0); XCTAssertEqual(m.y, 450)
    }
}

final class HotkeyTests: XCTestCase {
    func testParseSimple() {
        XCTAssertEqual(Hotkey.parse("F1"), Hotkey(modifiers: [], key: "f1"))
        XCTAssertEqual(Hotkey.parse("cmd+shift+a"), Hotkey(modifiers: [.command, .shift], key: "a"))
        XCTAssertEqual(Hotkey.parse("Ctrl+Alt+T"), Hotkey(modifiers: [.control, .option], key: "t"))
        XCTAssertNil(Hotkey.parse("cmd"))
        XCTAssertNil(Hotkey.parse(""))
    }
    func testDisplay() {
        XCTAssertEqual(Hotkey(modifiers: [.command, .shift], key: "a").display, "⇧⌘A")
        XCTAssertEqual(Hotkey(key: "f1").display, "F1")
    }
    func testFunctionKey() {
        XCTAssertTrue(Hotkey(key: "f12").isFunctionKey)
        XCTAssertFalse(Hotkey(key: "a").isFunctionKey)
    }
    func testDefaultHotkeysNeedNoFn() {
        // MacBook keyboards map F1 to brightness; defaults must be plain letter combos.
        for action in HotkeyAction.allCases {
            XCTAssertFalse(action.defaultHotkey.isFunctionKey, "\(action) default should not be a bare function key")
        }
        XCTAssertEqual(HotkeyAction.startCapture.defaultHotkey, Hotkey(modifiers: [.command, .shift], key: "a"))
    }
}

final class HistoryTests: XCTestCase {
    func testUndoRedo() {
        var h = AnnotationHistory()
        h.record([Annotation(kind: .rect, x1: 0, y1: 0, x2: 1, y2: 1)])
        h.record([Annotation(kind: .pen, x1: 0, y1: 0, x2: 0, y2: 0)])
        XCTAssertEqual(h.current.count, 1)
        XCTAssertTrue(h.undo()); XCTAssertEqual(h.current.count, 1)   // back to rect
        XCTAssertTrue(h.undo()); XCTAssertEqual(h.current.count, 0)   // back to empty
        XCTAssertFalse(h.undo())                                     // nothing left
        XCTAssertTrue(h.redo()); XCTAssertEqual(h.current.count, 1)   // rect again
        XCTAssertTrue(h.undo()); XCTAssertEqual(h.current.count, 0)
        XCTAssertTrue(h.redo()); XCTAssertTrue(h.redo()); XCTAssertEqual(h.current.count, 1)
        XCTAssertFalse(h.redo())
    }
    func testNextNumber() {
        let a = [Annotation(kind: .number, x1: 0, y1: 0, x2: 0, y2: 0, text: "1"),
                 Annotation(kind: .number, x1: 0, y1: 0, x2: 0, y2: 0, text: "3")]
        XCTAssertEqual(nextNumber(in: a), 4)
        XCTAssertEqual(nextNumber(in: []), 1)
    }
}

final class SettingsTests: XCTestCase {
    func testFileNamePattern() {
        var s = AppSettings()
        s.fileNamePattern = "GGCopy-yyyyMMdd-HHmmss"
        let name = s.fileName()
        XCTAssertTrue(name.hasPrefix("GGCopy-"))
        XCTAssertTrue(name.hasSuffix(".png"))
        XCTAssertFalse(name.contains("yyyy"))
    }
    func testCodableRoundTrip() throws {
        var s = AppSettings()
        s.imageFormat = .jpeg
        s.hotkeys[.startCapture] = Hotkey(modifiers: [.command, .shift], key: "x")
        let data = try JSONEncoder().encode(s)
        let back = try JSONDecoder().decode(AppSettings.self, from: data)
        XCTAssertEqual(back.imageFormat, .jpeg)
        XCTAssertEqual(back.hotkeys[.startCapture]?.display, "⇧⌘X")
    }
}
