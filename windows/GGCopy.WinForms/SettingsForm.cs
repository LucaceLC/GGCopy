using GGCopy.Core;

namespace GGCopy;

/// <summary>Settings dialog built in code (mirrors SettingsViewController.swift). Edits apply and save immediately.</summary>
internal sealed class SettingsForm : Form
{
    private readonly AppSettings _settings;
    private readonly Action<AppSettings> _onChange;
    private readonly Dictionary<HotkeyAction, Button> _hotkeyButtons = new();
    private HotkeyAction? _recording;
    private readonly ToolTip _tips = new();

    public SettingsForm(AppSettings settings, Action<AppSettings> onChange)
    {
        _settings = settings;
        _onChange = onChange;

        Text = "GGCopy 设置";
        ClientSize = new Size(560, 620);
        MinimumSize = new Size(520, 400);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Microsoft YaHei UI", 9f);
        KeyPreview = true;
        ShowInTaskbar = false;

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(16, 12, 16, 12) };
        Controls.Add(scroll);

        var y = 8;
        void Section(string title)
        {
            var l = new Label { Text = title, Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold), Location = new Point(4, y), AutoSize = true };
            scroll.Controls.Add(l);
            y += 32;
        }
        Control AddRow(string label, Control c, int width = 240, string? hint = null)
        {
            var l = new Label { Text = label, Location = new Point(4, y + 4), AutoSize = true };
            scroll.Controls.Add(l);
            c.Location = new Point(170, y);
            c.Width = width;
            scroll.Controls.Add(c);
            if (hint != null)
            {
                var h = new Label { Text = hint, ForeColor = Color.Gray, Location = new Point(170, y + c.Height + 2), AutoSize = true };
                scroll.Controls.Add(h);
                y += c.Height + 22;
            }
            else y += Math.Max(c.Height, 26) + 10;
            return c;
        }

        Section("快捷键");
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var b = new Button { Text = _settings.Hotkeys.GetValueOrDefault(action)?.Display ?? "—", Height = 28, TextAlign = ContentAlignment.MiddleCenter };
            b.Click += (_, _) => BeginRecord(action, b);
            _hotkeyButtons[action] = (Button)AddRow(action.Label(), b, 200, "点击后按下新的组合键");
        }
        y += 6;

        Section("截图");
        var copy = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Height = 24 };
        copy.Items.AddRange(Enum.GetValues<CopyBehavior>().Select(b => (object)b.Label()).ToArray());
        copy.SelectedIndex = (int)_settings.CopyToClipboard;
        copy.SelectedIndexChanged += (_, _) => { _settings.CopyToClipboard = (CopyBehavior)copy.SelectedIndex; Commit(); };
        AddRow("完成后", copy, 240);
        var fmt = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Height = 24 };
        fmt.Items.AddRange(Enum.GetValues<ImageFormat>().Select(f => (object)f.Label()).ToArray());
        fmt.SelectedIndex = (int)_settings.ImageFormat;
        fmt.SelectedIndexChanged += (_, _) => { _settings.ImageFormat = (ImageFormat)fmt.SelectedIndex; Commit(); };
        AddRow("图片格式", fmt, 240, "Windows 无 HEIC 编码器，选 HEIC 将回退为 JPEG");
        var quality = new TrackBar { Minimum = 30, Maximum = 100, Value = (int)(_settings.JpegQuality * 100), TickStyle = TickStyle.None, Height = 28 };
        quality.ValueChanged += (_, _) => { _settings.JpegQuality = quality.Value / 100.0; Commit(); };
        AddRow("JPEG 质量", quality, 240, "仅 JPEG 生效");
        var folder = new Button { Text = _settings.SaveFolder, Height = 28, TextAlign = ContentAlignment.MiddleLeft };
        folder.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "选择截图保存目录", UseDescriptionForTitle = true, SelectedPath = _settings.ResolvedSaveFolder() };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _settings.SaveFolder = dlg.SelectedPath;
                folder.Text = dlg.SelectedPath;
                Commit();
            }
        };
        AddRow("保存目录", folder, 320);
        var pattern = new TextBox { Text = _settings.FileNamePattern, Height = 24 };
        pattern.Leave += (_, _) => { _settings.FileNamePattern = pattern.Text; Commit(); };
        AddRow("文件名", pattern, 240, "支持 yyyyMMdd HHmmss 等日期占位");
        var mag = new CheckBox { Text = "显示放大镜（取色）", Checked = _settings.ShowMagnifier, AutoSize = true };
        mag.CheckedChanged += (_, _) => { _settings.ShowMagnifier = mag.Checked; Commit(); };
        AddRow("", mag);
        var win = new CheckBox { Text = "自动检测窗口边界", Checked = _settings.DetectWindows, AutoSize = true };
        win.CheckedChanged += (_, _) => { _settings.DetectWindows = win.Checked; Commit(); };
        AddRow("", win);
        var snap = new CheckBox { Text = "选区边缘吸附", Checked = _settings.SnapToEdges, AutoSize = true };
        snap.CheckedChanged += (_, _) => { _settings.SnapToEdges = snap.Checked; Commit(); };
        AddRow("", snap);
        y += 6;

        Section("贴图");
        var pinTop = new CheckBox { Text = "贴图始终置顶", Checked = _settings.PinAlwaysOnTop, AutoSize = true };
        pinTop.CheckedChanged += (_, _) => { _settings.PinAlwaysOnTop = pinTop.Checked; Commit(); };
        AddRow("", pinTop);
        var pinShadow = new CheckBox { Text = "贴图显示阴影边框", Checked = _settings.PinShadow, AutoSize = true };
        pinShadow.CheckedChanged += (_, _) => { _settings.PinShadow = pinShadow.Checked; Commit(); };
        AddRow("", pinShadow);
        var pinOpacity = new TrackBar { Minimum = 20, Maximum = 100, Value = (int)(_settings.PinOpacity * 100), TickStyle = TickStyle.None, Height = 28 };
        pinOpacity.ValueChanged += (_, _) => { _settings.PinOpacity = pinOpacity.Value / 100.0; Commit(); };
        AddRow("默认透明度", pinOpacity);
        var hist = new NumericUpDown { Minimum = 0, Maximum = 200, Value = _settings.HistoryLimit, Height = 24 };
        hist.ValueChanged += (_, _) => { _settings.HistoryLimit = (int)hist.Value; Commit(); };
        AddRow("历史记录上限", hist, 120, "0 = 不保留");
        y += 6;

        Section("通用");
        var login = new CheckBox { Text = "开机自动启动", Checked = _settings.LaunchAtLogin, AutoSize = true };
        login.CheckedChanged += (_, _) => { _settings.LaunchAtLogin = login.Checked; Commit(); };
        AddRow("", login);
        var reset = new Button { Text = "恢复默认设置", Height = 28 };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "恢复全部默认设置？", "GGCopy", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var fresh = new AppSettings();
            fresh.Save();
            _onChange(fresh);
            Close();
        };
        AddRow("", reset);

        KeyDown += SettingsKeyDown;
        FormClosed += (_, _) => _tips.Dispose();
    }

    private void Commit()
    {
        _settings.Save();
        _onChange(_settings);
    }

    private void BeginRecord(HotkeyAction action, Button button)
    {
        if (_recording.HasValue) _hotkeyButtons[_recording.Value].Text = _settings.Hotkeys.GetValueOrDefault(_recording.Value)?.Display ?? "—";
        _recording = action;
        button.Text = "请按下新快捷键…";
        ActiveControl = null;
    }

    private void SettingsKeyDown(object? sender, KeyEventArgs e)
    {
        if (!_recording.HasValue) return;
        e.Handled = true;
        e.SuppressKeyPress = true;
        if (e.KeyCode == Keys.Escape)
        {
            _hotkeyButtons[_recording.Value].Text = _settings.Hotkeys.GetValueOrDefault(_recording.Value)?.Display ?? "—";
            _recording = null;
            return;
        }
        // Ignore lone modifier presses.
        if (e.KeyCode is Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LWin or Keys.RWin) return;

        var mods = new HashSet<HotkeyModifier>();
        if (e.Control) mods.Add(HotkeyModifier.Control);
        if (e.Alt) mods.Add(HotkeyModifier.Option);
        if (e.Shift) mods.Add(HotkeyModifier.Shift);
        // Win key state is not exposed via KeyEventArgs; record it via.GetAsyncKeyState.
        if ((Native.GetAsyncKeyState(0x5B) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x5C) & 0x8000) != 0) mods.Add(HotkeyModifier.Command);

        var keyName = GlobalHotkeys.KeyNameFromVirtualKey((uint)e.KeyCode);
        if (string.IsNullOrEmpty(keyName)) return;
        if (keyName is "shift" or "control" or "alt" or "cmd" or "lwin" or "rwin") return;
        var hk = new Hotkey(mods, keyName);
        _settings.Hotkeys[_recording.Value] = hk;
        _hotkeyButtons[_recording.Value].Text = hk.Display;
        _recording = null;
        Commit();
    }
}