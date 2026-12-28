using System.Drawing;
using System.Drawing.Imaging;
using GGCopy.Core;

namespace GGCopy;

/// <summary>
/// Application orchestrator (Windows counterpart of AppDelegate.swift): tray icon, global hotkeys,
/// capture/pin/history/OCR workflows, Snipaste-style pin history browsing, launch-at-login, single instance.
/// </summary>
internal sealed class GGCopyContext : ApplicationContext
{
    private AppSettings _settings;
    private readonly HistoryStore _history;
    private readonly GlobalHotkeys _hotkeys;
    private NotifyIcon? _tray;
    private static int _trayCreated;   // hard guard: only one tray icon per process, ever
    private OverlayForm? _overlay;
    private readonly List<PinnedImageForm> _pins = new();
    private readonly List<OcrTextForm> _ocrForms = new();
    private SettingsForm? _settingsForm;
    private HistoryForm? _historyForm;
    private Bitmap? _lastCapture;
    private bool _capturing;
    private readonly Dictionary<HotkeyAction, DateTime> _lastFire = new();
    private DateTime _lastHotkeyAt = DateTime.MinValue;

    /// <summary>Pin history entries remember the ORIGINAL frame so browsing restores the exact geometry.</summary>
    private sealed record PinHistoryEntry(Bitmap Image, Rectangle Frame);
    private readonly List<PinHistoryEntry> _pinHistory = new();
    private int _pinHistoryIndex = -1;
    private PinnedImageForm? _browsePin;

    public GGCopyContext()
    {
        Ui.Install();
        _settings = AppSettings.Load();
        _history = new HistoryStore();
        _history.SetLimit(_settings.HistoryLimit);

        _hotkeys = new GlobalHotkeys();
        _hotkeys.Start(_settings.Hotkeys, HandleHotkey);

        _tray = CreateTray();
        Application.ApplicationExit += (_, _) =>
        {
            _hotkeys.Dispose();
            _tray!.Visible = false;
            _tray.Dispose();
        };

        // A second launch asks us to come forward instead of spawning a duplicate tray icon.
        InstanceSignaler.Activated += () => Ui.Post(() =>
        {
            try
            {
                GGLog.Write("activated by a second instance");
                if (_settingsForm == null) ShowSettings(); else _settingsForm.Activate();
            }
            catch (Exception ex) { GGLog.Write("activate failed: " + ex.Message); }
        });

        GGLog.Write($"launched ocr={OcrEngine.IsAvailable} langs={OcrEngine.DescribeLanguages()}");
        if (!_settings.FirstRunDone)
        {
            _settings.FirstRunDone = true;
            _settings.Save();
            Toast("GGCopy 已启动",
                $"按 {_settings.Hotkeys.GetValueOrDefault(HotkeyAction.StartCapture)?.Display} 开始截图，" +
                $"{_settings.Hotkeys.GetValueOrDefault(HotkeyAction.PasteImage)?.Display} 贴图。");
        }
        if (_settings.LaunchAtLogin) LaunchAtLogin.Enable();
    }

    // ----- Tray -------------------------------------------------------------------

    private NotifyIcon CreateTray()
    {
        // If this ever fires twice we would get two identical icons in the tray — exactly the
        // "more than one icon" bug. Fail loudly in the log and reuse the existing one.
        if (Interlocked.Exchange(ref _trayCreated, 1) == 1 && _tray != null)
        {
            GGLog.Write("tray: CreateTray called twice; reusing existing icon");
            return _tray;
        }
        var icon = new NotifyIcon
        {
            Icon = TrayIconFactory.Create(),
            Text = "GGCopy",
            Visible = true
        };
        _tray = icon;
        RebuildMenu();
        icon.DoubleClick += (_, _) => StartCapture();
        return icon;
    }

    private void RebuildMenu()
    {
        if (_tray == null) return;
        var capture = _settings.Hotkeys.GetValueOrDefault(HotkeyAction.StartCapture)?.Display ?? "F1";
        var pin = _settings.Hotkeys.GetValueOrDefault(HotkeyAction.PasteImage)?.Display ?? "F3";
        var save = _settings.Hotkeys.GetValueOrDefault(HotkeyAction.QuickSave)?.Display ?? "Ctrl+Shift+S";
        var menu = new ContextMenuStrip();
        menu.Items.Add($"截图  {capture}", null, (_, _) => StartCapture());
        menu.Items.Add($"贴图（剪贴板/上次截图）  {pin}", null, (_, _) => PastePin());
        menu.Items.Add($"快速保存  {save}", null, (_, _) => QuickSave());
        menu.Items.Add("历史记录", null, (_, _) => ShowHistory());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("设置…", null, (_, _) => ShowSettings());
        var login = new ToolStripMenuItem("开机启动") { Checked = _settings.LaunchAtLogin };
        login.Click += (_, _) =>
        {
            _settings.LaunchAtLogin = !_settings.LaunchAtLogin;
            _settings.Save();
            if (_settings.LaunchAtLogin) LaunchAtLogin.Enable(); else LaunchAtLogin.Disable();
            RebuildMenu();
        };
        menu.Items.Add(login);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出 GGCopy", null, (_, _) => Application.Exit());
        _tray.ContextMenuStrip = menu;
    }

    private void Toast(string title, string body)
    {
        if (_tray == null) return;
        try
        {
            _tray.BalloonTipTitle = title;
            _tray.BalloonTipText = body;
            _tray.BalloonTipIcon = ToolTipIcon.Info;
            _tray.ShowBalloonTip(3500);
        }
        catch { }
    }

    // ----- Hotkey dispatch ----------------------------------------------------------

    private void HandleHotkey(HotkeyAction action)
    {
        // Debounce: key repeat / double-press must not stack captures.
        var now = DateTime.UtcNow;
        if (_lastFire.TryGetValue(action, out var last) && (now - last).TotalMilliseconds < 350) return;
        _lastFire[action] = now;
        GGLog.Write($"hotkey fired: {action}");
        switch (action)
        {
            case HotkeyAction.StartCapture: StartCapture(); break;
            case HotkeyAction.PasteImage: PastePin(); break;
            case HotkeyAction.ToggleColors:
                foreach (var p in _pins) p.SetOpacity(p.Opacity < 0.95 ? 1.0 : 0.3);
                break;
            case HotkeyAction.QuickSave: QuickSave(); break;
        }
    }

    // ----- Capture ------------------------------------------------------------------

    public void StartCapture()
    {
        if (_capturing) return;
        _capturing = true;
        try
        {
            if (_overlay != null)
            {
                var old = _overlay;
                _overlay = null;
                try { old.Close(); } catch { }
            }

            ScreenCaptureResult cap;
            try
            {
                cap = ScreenCapturer.CaptureAll();
            }
            catch (Exception ex)
            {
                GGLog.Write($"capture error: {ex.Message}");
                Toast("截图失败", ex.Message);
                return;
            }
            GGLog.Write($"captured {cap.PixelWidth}x{cap.PixelHeight}");
            ShowOverlay(cap);
        }
        finally
        {
            _capturing = false;
        }
    }

    private void ShowOverlay(ScreenCaptureResult cap)
    {
        var overlay = new OverlayForm(cap, _settings, FinishCapture, () => { _overlay = null; EndPinBrowse(commit: false); })
        {
            BrowseHistoryRequested = BrowsePinHistory
        };
        overlay.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_overlay, overlay)) _overlay = null;
            try { overlay.Dispose(); } catch { }
            WindowDetector.InvalidateCache();
        };
        _overlay = overlay;
        overlay.Show();
        Foreground.Force(overlay);
        GGLog.Write("overlay shown");
    }

    /// <summary>
    /// Reclaim the large bitmaps released when an overlay/pin closes. Bitmaps carry finalizers,
    /// so without an explicit collect each capture ratchets working set up by several MB.
    /// </summary>
    private static void CollectCaptureGarbage()
    {
        // Run on a background thread: GC.Collect blocks, and this is called from UI paths.
        Task.Run(() =>
        {
            try { GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false); }
            catch { /* never let cleanup crash the app */ }
        });
    }

    private void DismissOverlay()
    {
        var o = _overlay;
        _overlay = null;
        if (o != null)
        {
            try { o.Close(); } catch { }
            try { o.Dispose(); } catch { }
        }
        CollectCaptureGarbage();
    }

    private void FinishCapture(CaptureResult result)
    {
        _overlay = null;
        try
        {
            // Keep the capture for quick-save / history.
            _lastCapture?.Dispose();
            _lastCapture = result.Image;

            // Save to history (PNG on disk).
            var tmp = Path.Combine(_history.Folder, $"shot-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid().ToString("N")[..6]}.png");
            result.Image.Save(tmp, System.Drawing.Imaging.ImageFormat.Png);
            _history.Add(tmp, result.Image.Width, result.Image.Height, _settings.HistoryLimit);

            switch (result.Mode)
            {
                case FinishMode.Save:
                {
                    var path = ClipboardService.AskSavePath(_settings);
                    if (path != null)
                    {
                        File.WriteAllBytes(path, ClipboardService.Encode(result.Image, _settings.ImageFormat, _settings.JpegQuality));
                        Toast("已保存", Path.GetFileName(path));
                    }
                    break;
                }
                case FinishMode.Pin:
                    if (_settings.CopyToClipboard == CopyBehavior.Always) ClipboardService.CopyImage(result.Image);
                    var sr = result.ScreenRect;
                    Pin(result.Image, new Rectangle((int)sr.X, (int)sr.Y, (int)sr.Width, (int)sr.Height));
                    break;
                case FinishMode.Copy:
                    if (_settings.CopyToClipboard != CopyBehavior.Never)
                    {
                        ClipboardService.CopyImage(result.Image);
                        Toast("已复制到剪贴板", $"按 {_settings.Hotkeys.GetValueOrDefault(HotkeyAction.PasteImage)?.Display} 可贴图到桌面");
                    }
                    break;
                case FinishMode.Ocr:
                    RecognizeAndShow(result.Image);
                    break;
            }
        }
        catch (Exception ex)
        {
            GGLog.Write($"finish error: {ex}");
            Toast("操作失败", ex.Message);
        }
        finally
        {
            foreach (var p in _pins) p.BringToFrontAndActivate();
            CollectCaptureGarbage();
        }
    }

    // ----- Pins -----------------------------------------------------------------------

    public void PastePin()
    {
        var img = ClipboardService.ReadImage() ?? _lastCapture;
        if (img == null)
        {
            Toast("剪贴板没有图片", "先截图或复制一张图片");
            return;
        }
        Pin(img);
    }

    public void Pin(Bitmap image, Rectangle? screenRect = null)
    {
        var pin = new PinnedImageForm(new Bitmap(image), _settings, screenRect);
        pin.PinClosed += p =>
        {
            _pins.Remove(p);
            if (ReferenceEquals(_browsePin, p)) _browsePin = null;
        };
        pin.RequestOcr = p => RecognizeAndShow(p.Image, p.Bounds.Right + 20, p.Bounds.Top);
        pin.RequestSaveAs = p =>
        {
            var path = ClipboardService.AskSavePath(_settings, "GGCopy-pin.png", pngOnly: true);
            if (path != null) File.WriteAllBytes(path, ClipboardService.Encode(p.Image, GGCopy.Core.ImageFormat.Png));
        };
        pin.RequestCopy = img => ClipboardService.CopyImage(img);
        _pins.Add(pin);
        // Snapshot the frame AT CREATION — the user may drag/resize afterwards.
        if (_pinHistory.Count == 0 || !ReferenceEquals(_pinHistory[^1].Image, image))
        {
            _pinHistory.Add(new PinHistoryEntry(new Bitmap(image), pin.Bounds));
            if (_pinHistory.Count > 30) _pinHistory.RemoveAt(0);
        }
        _pinHistoryIndex = _pinHistory.Count - 1;
        pin.Show();
        pin.BringToFrontAndActivate();
        GGLog.Write($"pin created at {pin.Bounds}");
    }

    /// <summary>Snipaste-style browse from the capture overlay (no selection): ← previous, → next, anchored at the mouse.</summary>
    private void BrowsePinHistory(bool backward)
    {
        if (_browsePin == null)
        {
            var mouse = System.Windows.Forms.Cursor.Position;
            if (_pinHistory.Count == 0)
            {
                Toast("还没有贴图历史", "先贴几张图再试");
                return;
            }
            var first = _pinHistory[^1];
            var pin = new PinnedImageForm(first.Image, _settings, null);
            var f = first.Frame;
            pin.Bounds = new Rectangle(mouse.X - f.Width / 2, mouse.Y - f.Height / 2, f.Width, f.Height);
            pin.PinClosed += p => { if (ReferenceEquals(_browsePin, p)) _browsePin = null; };
            _browsePin = pin;
            _pinHistoryIndex = _pinHistory.Count - 1;
            pin.Show();
            pin.BringToFrontAndActivate();
            GGLog.Write($"browse start idx={_pinHistoryIndex} total={_pinHistory.Count}");
            return;
        }
        var next = backward ? _pinHistoryIndex - 1 : _pinHistoryIndex + 1;
        if (next < 0 || next >= _pinHistory.Count) { GGLog.Write("browse at end"); return; }
        _pinHistoryIndex = next;
        var entry = _pinHistory[next];
        _browsePin.SwapImageKeepFrame(entry.Image);
        _browsePin.Bounds = entry.Frame;
        GGLog.Write($"browse {(backward ? "back" : "fwd")} idx={next} total={_pinHistory.Count}");
    }

    private void EndPinBrowse(bool commit)
    {
        var pin = _browsePin;
        if (pin == null) return;
        _browsePin = null;
        if (commit)
        {
            pin.PinClosed += p => _pins.Remove(p);
            pin.RequestOcr = p => RecognizeAndShow(p.Image, p.Bounds.Right + 20, p.Bounds.Top);
            pin.RequestSaveAs = p =>
            {
                var path = ClipboardService.AskSavePath(_settings, "GGCopy-pin.png", pngOnly: true);
                if (path != null) File.WriteAllBytes(path, ClipboardService.Encode(p.Image, GGCopy.Core.ImageFormat.Png));
            };
            pin.RequestCopy = img => ClipboardService.CopyImage(img);
            _pins.Add(pin);
            _pinHistoryIndex = _pinHistory.Count - 1;
            pin.BringToFrontAndActivate();
            GGLog.Write("browse committed");
        }
        else
        {
            try { pin.Close(); } catch { }
            GGLog.Write("browse cancelled");
        }
    }

    // ----- OCR ------------------------------------------------------------------------

    private void RecognizeAndShow(Bitmap image, int? nearX = null, int? nearY = null)
    {
        if (!OcrEngine.IsAvailable)
        {
            Toast("OCR 不可用", "系统缺少 OCR 组件（Windows 10 1809+ 自带）");
            return;
        }
        var snapshot = new Bitmap(image);
        _ = Task.Run(async () =>
        {
            try
            {
                var text = await OcrEngine.RecognizeAsync(snapshot);
                Ui.Post(() =>
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(text))
                        {
                            Toast("OCR 未识别到文字", "请确认选区内有清晰文字");
                            return;
                        }
                        ClipboardService.CopyText(text);
                        GGLog.Write($"ocr ok chars={text.Length}");
                        var form = new OcrTextForm(text, nearX.HasValue && nearY.HasValue ? new Point(nearX.Value, nearY.Value) : null);
                        _ocrForms.Add(form);
                        form.FormClosed += (_, _) => _ocrForms.Remove(form);
                        form.Show();
                        form.Activate();
                    }
                    catch (Exception ex)
                    {
                        GGLog.Write($"ocr error: {ex.Message}");
                        Toast("OCR 失败", ex.Message);
                    }
                });
            }
            catch (Exception ex)
            {
                Ui.Post(() => Toast("OCR 失败", ex.Message));
            }
            finally
            {
                snapshot.Dispose();
            }
        });
    }

    // ----- Quick save / history / settings -------------------------------------------

    private void QuickSave()
    {
        if (_lastCapture == null)
        {
            Toast("没有截图", $"先按 {_settings.Hotkeys.GetValueOrDefault(HotkeyAction.StartCapture)?.Display} 截图");
            return;
        }
        var path = ClipboardService.AskSavePath(_settings, pngOnly: true);
        if (path != null) File.WriteAllBytes(path, ClipboardService.Encode(_lastCapture, GGCopy.Core.ImageFormat.Png));
    }

    private void ShowHistory()
    {
        if (_historyForm != null) { _historyForm.Activate(); return; }
        _historyForm = new HistoryForm(_history, _settings,
            entry =>
            {
                try
                {
                    using var fs = new FileStream(entry.FilePath, FileMode.Open, FileAccess.Read);
                    var img = new Bitmap(Image.FromStream(fs));
                    Pin(img);
                }
                catch (Exception ex) { Toast("无法打开图片", ex.Message); }
            },
            entry =>
            {
                try
                {
                    using var fs = new FileStream(entry.FilePath, FileMode.Open, FileAccess.Read);
                    using var img = Image.FromStream(fs);
                    ClipboardService.CopyImage(img);
                }
                catch { }
            });
        _historyForm.FormClosed += (_, _) => _historyForm = null;
        _historyForm.Show();
    }

    private void ShowSettings()
    {
        if (_settingsForm != null) { _settingsForm.Activate(); return; }
        _settingsForm = new SettingsForm(_settings, s =>
        {
            _settings = s;
            _hotkeys.Update(s.Hotkeys);
            _history.SetLimit(s.HistoryLimit);
            RebuildMenu();
            if (s.LaunchAtLogin) LaunchAtLogin.Enable(); else LaunchAtLogin.Disable();
        });
        _settingsForm.FormClosed += (_, _) => _settingsForm = null;
        _settingsForm.Show();
    }
}

/// <summary>Loads the embedded multi-size .ico (ggcopy.ico) for the tray and the main window.</summary>
internal static class TrayIconFactory
{
    private static Icon? _cached;

    public static Icon Create()
    {
        if (_cached != null) return _cached;
        var asm = typeof(TrayIconFactory).Assembly;
        using var stream = asm.GetManifestResourceStream("ggcopy.ico")
            ?? throw new InvalidOperationException("embedded ggcopy.ico not found");
        _cached = new Icon(stream);
        return _cached;
    }
}

/// <summary>Launch at login via HKCU\...\Run (no admin needed).</summary>
internal static class LaunchAtLogin
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "GGCopy";

    public static void Enable()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.SetValue(Name, $@"""{Environment.ProcessPath}"" --autostart");
        }
        catch (Exception ex) { GGLog.Write($"launchAtLogin enable failed: {ex.Message}"); }
    }

    public static void Disable()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(Name, throwOnMissingValue: false);
        }
        catch (Exception ex) { GGLog.Write($"launchAtLogin disable failed: {ex.Message}"); }
    }
}