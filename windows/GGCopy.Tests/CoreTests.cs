using GGCopy.Core;
using Xunit;

namespace GGCopy.Tests;

// ----- Selection (mirrors SelectionTests.swift) ---------------------------------

public class SelectionTests
{
    [Fact]
    public void NormalizeNegativeDrag()
    {
        var r = new SelectionRect(100, 100, -50, -30).Normalized;
        Assert.Equal(new SelectionRect(50, 70, 50, 30), r);
    }

    [Fact]
    public void FromAnchorCurrent()
    {
        var r = SelectionRect.FromAnchor(200, 300, 50, 100);
        Assert.Equal(50, r.X); Assert.Equal(100, r.Y);
        Assert.Equal(150, r.Width); Assert.Equal(200, r.Height);
    }

    [Fact]
    public void HandleDetection()
    {
        var r = new SelectionRect(10, 10, 100, 100);
        Assert.Equal(SelectionHandle.TopLeft, SelectionMath.HitTest(10, 10, r));
        Assert.Equal(SelectionHandle.TopRight, SelectionMath.HitTest(110, 10, r));
        Assert.Equal(SelectionHandle.Top, SelectionMath.HitTest(60, 10, r));
        Assert.Equal(SelectionHandle.Body, SelectionMath.HitTest(60, 60, r));
        Assert.Null(SelectionMath.HitTest(200, 200, r));
    }

    [Fact]
    public void ResizeKeepsNormalized()
    {
        var r = new SelectionRect(10, 10, 100, 100);
        var moved = SelectionMath.Resize(r, SelectionHandle.TopLeft, 150, 150);
        Assert.Equal(110, moved.X); Assert.Equal(110, moved.Y);
        Assert.Equal(40, moved.Width); Assert.Equal(40, moved.Height);
    }

    [Fact]
    public void MoveClampsToBounds()
    {
        var r = new SelectionRect(10, 10, 50, 50);
        var m = SelectionMath.Move(r, -100, 1000, new SelectionRect(0, 0, 500, 500));
        Assert.Equal(0, m.X); Assert.Equal(450, m.Y);
    }
}

// ----- Hotkeys (mirrors HotkeyTests.swift) ---------------------------------------

public class HotkeyTests
{
    [Fact]
    public void ParseSimple()
    {
        Assert.Equal(new Hotkey(null, "f1"), Hotkey.Parse("F1"));
        Assert.Equal(new Hotkey(new[] { HotkeyModifier.Command, HotkeyModifier.Shift }, "a"), Hotkey.Parse("cmd+shift+a"));
        Assert.Equal(new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Option }, "t"), Hotkey.Parse("Ctrl+Alt+T"));
        Assert.Null(Hotkey.Parse("cmd"));
        Assert.Null(Hotkey.Parse(""));
    }

    [Fact]
    public void Display()
    {
        Assert.Equal("Shift+Win+A", new Hotkey(new[] { HotkeyModifier.Command, HotkeyModifier.Shift }, "a").Display);
        Assert.Equal("F1", new Hotkey(null, "f1").Display);
    }

    [Fact]
    public void FunctionKey()
    {
        Assert.True(new Hotkey(null, "f12").IsFunctionKey);
        Assert.False(new Hotkey(null, "a").IsFunctionKey);
    }

    [Fact]
    public void DefaultHotkeysFollowSnipasteConvention()
    {
        // Windows defaults: F1 = capture, F3 = pin (Snipaste-style).
        Assert.Equal(new Hotkey(null, "f1"), HotkeyAction.StartCapture.DefaultHotkey());
        Assert.Equal(new Hotkey(null, "f3"), HotkeyAction.PasteImage.DefaultHotkey());
        Assert.Equal(new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "h"), HotkeyAction.ToggleColors.DefaultHotkey());
        Assert.Equal(new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "s"), HotkeyAction.QuickSave.DefaultHotkey());
        // F1/F3 are bare function keys (no modifiers) on purpose.
        Assert.True(HotkeyAction.StartCapture.DefaultHotkey().IsFunctionKey);
        Assert.True(HotkeyAction.PasteImage.DefaultHotkey().IsFunctionKey);
    }
}

// ----- AnnotationHistory (mirrors HistoryTests.swift) ------------------------------

public class HistoryTests
{
    [Fact]
    public void UndoRedo()
    {
        var h = new AnnotationHistory();
        h.Record(new List<Annotation> { new(ToolKind.Rect, 0, 0, 1, 1) });
        h.Record(new List<Annotation> { new(ToolKind.Pen, 0, 0, 0, 0) });
        Assert.Single(h.Current);
        Assert.True(h.Undo()); Assert.Single(h.Current);
        Assert.True(h.Undo()); Assert.Empty(h.Current);
        Assert.False(h.Undo());
        Assert.True(h.Redo()); Assert.Single(h.Current);
        Assert.True(h.Undo()); Assert.Empty(h.Current);
        Assert.True(h.Redo()); Assert.True(h.Redo()); Assert.Single(h.Current);
        Assert.False(h.Redo());
    }

    [Fact]
    public void NextNumber()
    {
        var a = new List<Annotation>
        {
            new(ToolKind.Number, 0, 0, 0, 0, text: "1"),
            new(ToolKind.Number, 0, 0, 0, 0, text: "3")
        };
        Assert.Equal(4, AnnotationMath.NextNumber(a));
        Assert.Equal(1, AnnotationMath.NextNumber(new List<Annotation>()));
    }
}

// ----- Settings (mirrors SettingsTests.swift) -------------------------------------

public class SettingsTests
{
    [Fact]
    public void FileNamePattern()
    {
        var s = new AppSettings { FileNamePattern = "GGCopy-yyyyMMdd-HHmmss" };
        var name = s.FileName();
        Assert.StartsWith("GGCopy-", name);
        Assert.EndsWith(".png", name);
        Assert.DoesNotContain("yyyy", name);
    }

    [Fact]
    public void JsonRoundTrip()
    {
        var s = new AppSettings { ImageFormat = ImageFormat.Jpeg };
        s.Hotkeys[HotkeyAction.StartCapture] = new Hotkey(new[] { HotkeyModifier.Command, HotkeyModifier.Shift }, "x");
        var path = Path.Combine(Path.GetTempPath(), $"ggcopy-test-{Guid.NewGuid():N}.json");
        try
        {
            s.Save(path);
            var back = AppSettings.Load(path);
            Assert.Equal(ImageFormat.Jpeg, back.ImageFormat);
            Assert.Equal("Shift+Win+X", back.Hotkeys[HotkeyAction.StartCapture].Display);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}

// ----- Settings migration (mirrors SettingsMigrationTests.swift) --------------------

public class SettingsMigrationTests
{
    [Fact]
    public void LegacyBareFunctionKeysMigrateToModifierCombo()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ggcopy-migration-{Guid.NewGuid():N}.json");
        var legacyJson = """
        {"hotkeys":{"toggleColors":{"key":"f3","modifiers":["shift"]},"quickSave":{"key":"s","modifiers":["cmd","ctrl"]},"pasteImage":{"modifiers":[],"key":"f3"},"startCapture":{"modifiers":[],"key":"f1"}},"copyToClipboard":"always","imageFormat":"png","jpegQuality":0.9,"saveFolder":"~/Pictures/GGCopy","fileNamePattern":"GGCopy-yyyyMMdd-HHmmss","launchAtLogin":false,"showMagnifier":true,"magnifierSize":120,"detectWindows":true,"snapToEdges":true,"defaultColor":{"r":1.0,"g":0.2,"b":0.2,"a":1.0},"defaultStrokeWidth":3.0,"historyLimit":30,"pinOpacity":1.0,"pinAlwaysOnTop":true,"pinShadow":true,"language":"zh-Hans","firstRunDone":true}
        """;
        try
        {
            File.WriteAllText(path, legacyJson);
            var settings = AppSettings.Load(path);
            Assert.Equal(HotkeyAction.StartCapture.DefaultHotkey(), settings.Hotkeys[HotkeyAction.StartCapture]);
            Assert.Equal(HotkeyAction.PasteImage.DefaultHotkey(), settings.Hotkeys[HotkeyAction.PasteImage]);
            Assert.Equal(3, settings.HotkeySchema);
            // user-customised bindings must be left alone
            Assert.Equal(new Hotkey(new[] { HotkeyModifier.Command, HotkeyModifier.Control }, "s"), settings.Hotkeys[HotkeyAction.QuickSave]);
            // and the file must be rewritten so the migration is persistent
            var rewritten = AppSettings.Load(path);
            Assert.Equal("f1", rewritten.Hotkeys[HotkeyAction.StartCapture].Key);
            Assert.Equal(3, rewritten.HotkeySchema);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}

// ----- HistoryStore ----------------------------------------------------------------

public class HistoryStoreTests
{
    [Fact]
    public void AddPruneRemove()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"ggcopy-hist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var store = new HistoryStore(dir);
            var files = new List<string>();
            for (var i = 0; i < 5; i++)
            {
                var f = Path.Combine(dir, $"shot-{i}.png");
                File.WriteAllBytes(f, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
                files.Add(f);
                store.Add(f, 100 + i, 50 + i, 3);
            }
            Assert.Equal(3, store.Entries.Count);
            // Oldest two must be deleted from disk by pruning.
            Assert.False(File.Exists(files[0]));
            Assert.False(File.Exists(files[1]));
            Assert.True(File.Exists(files[4]));
            store.Remove(store.Entries[0]);
            Assert.Equal(2, store.Entries.Count);
            store.Clear();
            Assert.Empty(store.Entries);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

// ----- AnnotationColor / palette ----------------------------------------------------

public class PaletteTests
{
    [Fact]
    public void PaletteHas16Colors()
    {
        Assert.Equal(16, AnnotationColor.Palette.Length);
        Assert.Contains(AnnotationColor.Palette, c => c.R == 1 && c.G == 1 && c.B == 1); // white
        Assert.Contains(AnnotationColor.Palette, c => c.R == 0 && c.G == 0 && c.B == 0); // black
    }

    [Fact]
    public void FromHexMatchesRgb()
    {
        var c = AnnotationColor.FromHex(0xFF3B30);
        Assert.Equal(1.0, c.R, 6);
        Assert.Equal(0x3B / 255.0, c.G, 6);
        Assert.Equal(0x30 / 255.0, c.B, 6);
    }

    [Fact]
    public void Schema2CtrlShiftDefaultsMigrateToF1F3()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ggcopy-schema2-{Guid.NewGuid():N}.json");
        var schema2 = """
        {"hotkeys":{"startCapture":{"key":"a","modifiers":["ctrl","shift"]},"pasteImage":{"key":"p","modifiers":["ctrl","shift"]},"toggleColors":{"key":"h","modifiers":["ctrl","shift"]},"quickSave":{"key":"x","modifiers":["ctrl","alt"]}},"hotkeySchema":2}
        """;
        try
        {
            File.WriteAllText(path, schema2);
            var s = AppSettings.Load(path);
            // Old Ctrl+Shift defaults migrate to F1/F3
            Assert.Equal(new Hotkey(null, "f1"), s.Hotkeys[HotkeyAction.StartCapture]);
            Assert.Equal(new Hotkey(null, "f3"), s.Hotkeys[HotkeyAction.PasteImage]);
            // toggleColors was also an old default (Ctrl+Shift+H) and stays Ctrl+Shift+H
            Assert.Equal(new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "h"), s.Hotkeys[HotkeyAction.ToggleColors]);
            // user-customised quickSave (Ctrl+Alt+X) must be untouched
            Assert.Equal(new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Option }, "x"), s.Hotkeys[HotkeyAction.QuickSave]);
            Assert.Equal(3, s.HotkeySchema);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }}