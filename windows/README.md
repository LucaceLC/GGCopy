# GGCopy for Windows

Windows port of [GGCopy](https://github.com/LucaceLC/GGCopy) — a lightweight Snipaste-style
screenshot + pin tool. Native WinForms / GDI+ implementation, **no third-party dependencies**,
matching the macOS feature set 1:1.

## Features (parity with macOS)

| Feature | macOS | Windows |
|---|---|---|
| Region capture (drag / auto-window / magnifier / arrow-key nudge) | ScreenCaptureKit | GDI `BitBlt` + DIB section, per-monitor DPI aware |
| Global hotkeys | Carbon `RegisterEventHotKey` | Win32 `RegisterHotKey` |
| Annotation: rect, ellipse, arrow, line, pen, mosaic, text, number, highlight | ✅ | ✅ |
| 16-color palette (2×8), 4 stroke widths, fill toggle, undo/redo | ✅ | ✅ |
| Pin floating window (drag / edge resize / wheel zoom / double-click close / context menu) | ✅ | ✅ |
| In-place pin editor (Space, toolbar embedded **in the same window**) | ✅ | ✅ |
| Pin history browse (capture key → ←/→, Enter to commit) | ✅ | ✅ |
| Pin opacity toggle, mouse-through, always-on-top | ✅ | ✅ |
| Offline OCR (zh + en), editable result popup | Apple Vision | `Windows.Media.Ocr` (WinRT) |
| Screenshot history grid (double-click pin, Enter copy, Delete) | ✅ | ✅ |
| Settings (hotkeys, format, quality, save folder, pin options, launch-at-login) | ✅ | ✅ |
| Settings file compatible with macOS `settings.json` | — | ✅ same JSON schema |
| Single instance guard | ✅ | ✅ named mutex |
| Tray icon menu | ✅ | ✅ |

## Default hotkeys

Windows defaults follow the Snipaste convention (F1 / F3); the remaining actions use Ctrl+Shift combos:

| Action | Default | Note |
|---|---|---|
| 截图 Capture | `F1` | Snipaste-style |
| 贴图 Pin | `F3` | clipboard image or last capture; Snipaste-style |
| 显隐贴图透明度 Toggle pin opacity | `Ctrl+Shift+H` | all pins 100% ↔ 30% |
| 快速保存 Quick save | `Ctrl+Shift+S` | last capture → save dialog |
| 进入/完成贴图编辑 | `Space` | toolbar embedded below the pin |
| 取消编辑 / 关闭贴图 | `Esc` | editing / not editing |
| 撤销 / 重做 | `Ctrl+Z` / `Ctrl+Shift+Z` | while editing |
| 复制选区 | `Enter` / `Ctrl+C` / **双击选区** | double-click works even if a keyboard hook swallows input |
| 保存选区 | `Ctrl+S` | |
| 全选 | `Ctrl+A` | |
| 工具 1-9 | `1`…`9` | rect … highlight |
| 贴图缩放 | Mouse wheel | anchored at cursor |

All hotkeys are configurable in Settings.

## Install (per-user, no admin)

```powershell
cd windows
powershell -ExecutionPolicy Bypass -File build.ps1 -Publish   # produce publish\win-x64\GGCopy.exe
powershell -ExecutionPolicy Bypass -File install.ps1              # copy to %LOCALAPPDATA%\Programs\GGCopy
```

install.ps1 creates the **desktop shortcut**, a Start Menu entry, registers **launch at login**,
adds an Add/Remove Programs entry, and starts the app.

Uninstall:

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
```

## Build

Requirements: **.NET 8 SDK** (Windows), no other dependencies.

```powershell
cd windows
powershell -ExecutionPolicy Bypass -File build.ps1              # test + Release build
powershell -ExecutionPolicy Bypass -File build.ps1 -Publish     # self-contained single-file exe -> publish\win-x64\GGCopy.exe (~69 MB, no runtime needed)
powershell -ExecutionPolicy Bypass -File build.ps1 -Publish -FDD # framework-dependent -> publish\win-x64-fd\GGCopy.exe (~25 MB, needs .NET 8 Desktop Runtime)
```

Or directly:

```powershell
dotnet test windows\GGCopy.Tests\GGCopy.Tests.csproj
dotnet build  windows\GGCopy.WinForms\GGCopy.csproj -c Release
```

## Project layout

```
windows/
├── GGCopy.Core/           # Pure logic, no UI dependency (mirrors Sources/GGCopyCore)
│   ├── Selection.cs       # selection rect, 8 resize handles, snapping
│   ├── Annotation.cs      # 9 tools, 16-color palette, stroke presets, undo/redo stack
│   ├── Hotkey.cs          # hotkey model, parsing, defaults, action labels
│   ├── Settings.cs        # settings.json (macOS-compatible schema) + v1→v2 migration
│   ├── HistoryStore.cs    # on-disk screenshot history + JSON index
│   └── GGLog.cs           # %LOCALAPPDATA%\GGCopy\ggcopy.log
├── GGCopy.WinForms/       # UI layer (mirrors Sources/GGCopy)
│   ├── Program.cs             # entry, single-instance mutex, global exception logging
│   ├── GGCopyContext.cs       # tray, hotkeys, capture/pin/history/OCR orchestration
│   ├── ScreenCapturer.cs      # GDI BitBlt virtual-desktop capture + window enumeration
│   ├── GlobalHotkeys.cs       # RegisterHotKey + message-only window
│   ├── OverlayForm.cs         # selection/tool/keyboard state machine
│   ├── OverlayViews.cs        # canvas, size label, magnifier
│   ├── CaptureToolbar.cs      # main toolbar (9 tools + undo/redo + pin/ocr/save/copy)
│   ├── ToolPropertyBar.cs     # secondary bar (stroke dots, fill, 16 swatches 2×8)
│   ├── AnnotationRenderer.cs  # shared preview/export renderer (mosaic, arrows, text, numbers)
│   ├── PinnedImageForm.cs     # pin window (zoom, opacity, mouse-through, edit mode)
│   ├── PinContent.cs          # pin image view + drag/resize + annotation drawing
│   ├── PinEditToolbar.cs      # two-row embedded editor toolbar
│   ├── OcrEngine.cs           # Windows.Media.Ocr (offline zh/en) + CJK space tidy
│   ├── OcrTextForm.cs         # editable OCR popup
│   ├── HistoryForm.cs         # history grid
│   ├── SettingsForm.cs        # settings dialog with hotkey recording
│   ├── ClipboardService.cs    # image/text clipboard, PNG/JPEG encode, save dialog
│   ├── Native.cs / MessageWindow.cs  # Win32 declarations
│   └── ggcopy.ico             # generated multi-size icon (embedded resource)
├── GGCopy.Tests/          # 18 xUnit tests ported from Tests/GGCopyCoreTests
├── tools/                 # IconGen (build-time icon generator), OcrProbe (OCR diagnostic)
└── build.ps1
```

## Design notes (Windows-specific)

1. **No child windows for the pin editor.** The macOS build documents a `SIGSEGV` when the pin
   toolbar was a separate `NSWindow`. On Windows the toolbar is a `Control` inside the same
   `PinnedImageForm`, grown downward while editing and restored on finish/cancel — same architecture,
   same crash-free result.
2. **Physical pixel coordinates.** The app is PerMonitorV2 DPI-aware; the overlay is sized to the
   virtual screen in physical pixels so selection → crop → export is 1:1 with no scaling blur.
3. **Right-click cancel is handled on `MouseDown`**, not `OnClick`. WinForms can raise `Click`
   after the form has been torn down by a prior handler, which throws `ObjectDisposedException`.
4. **`SizeLabel` measures text with `TextRenderer`** (no window handle needed) — `CreateGraphics()`
   throws once the control is disposed.
5. **Tray icon is an embedded `.ico`** loaded from a manifest resource stream. `Icon.FromHandle(bmp.GetHicon())`
   crashed with an access violation because the source bitmap was disposed before use.
6. **OCR CJK tidy.** `Windows.Media.Ocr` inserts a space between every CJK glyph; `TidyLine` removes
   spaces that sit between two CJK characters while leaving Latin word spacing intact.
7. **Settings JSON is byte-compatible with macOS** (camelCase keys, `"cmd"/"alt"/"ctrl"/"shift"`
   modifier names, `hotkeySchema` migration). A `settings.json` copied from a Mac loads unchanged.

8. **No layout re-entrancy.** Assigning `Bounds` raises `SizeChanged`/`LocationChanged`, which can
   walk back into the layout pass. `LayoutChrome`/`LayoutPropBar` guard with a flag and only
   assign when the rectangle actually changed. Combined with the reused property bar this fixed a
   `0xC00000FD` stack overflow triggered by switching tools repeatedly.
9. **`Region` owns a GDI handle.** Painting the dim mask with a new `Region` per frame leaked one
   handle per frame (measured 14 -> 126 GDI objects over 20 captures). Now four rectangles.
10. **Reuse `ToolTip`s.** Building one per `MouseMove` leaked a native window each time.
11. **Force foreground for the overlay.** A background process cannot take the foreground, so the
    overlay missed Enter/Esc/arrows. `Foreground.Force` attaches to the foreground thread's input
    queue via `AttachThreadInput` before switching.
12. **Exactly one tray icon.** A second launch signals the running instance through a named
    `EventWaitHandle` (works across different install paths) and opens Settings instead of
    silently exiting; `CreateTray` also has a one-shot guard.

## Diagnostics

```powershell
# OCR probe: renders a bilingual sample and prints raw + tidied recognition
dotnet run --project windows\tools\OcrProbe -- sample.png
```

## Logs / data

- Log: `%LOCALAPPDATA%\GGCopy\ggcopy.log`
- Settings: `%APPDATA%\GGCopy\settings.json`
- History: `%APPDATA%\GGCopy\History\*.png` + `history.json`

## License

MIT — same as the parent project.
