using GGCopy.Core;

namespace GGCopy;

/// <summary>
/// Editable popup showing OCR text. Text is copied to the clipboard when created; the user can edit
/// and re-copy. Esc closes. Windows counterpart of OCRTextWindow.swift.
/// </summary>
internal sealed class OcrTextForm : Form
{
    private readonly TextBox _text;
    private readonly Label _title;
    private readonly Button _copy;

    public OcrTextForm(string ocrText, Point? near = null)
    {
        var size = new Size(360, 280);
        Text = "OCR 文字（已复制到剪贴板）";
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(280, 180);
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.White;

        var origin = CenterOnScreen(size);
        if (near != null)
        {
            origin = new Point(near.Value.X, near.Value.Y);
            var wa = Screen.FromPoint(origin).WorkingArea;
            if (origin.X + size.Width > wa.Right) origin.X = wa.Right - size.Width - 16;
            if (origin.Y + size.Height > wa.Bottom) origin.Y = wa.Bottom - size.Height - 16;
            origin.X = Math.Max(wa.Left, origin.X);
            origin.Y = Math.Max(wa.Top, origin.Y);
        }
        Bounds = new Rectangle(origin, size);

        _title = new Label
        {
            Text = "可编辑 · 点「复制」重新复制 · Esc 关闭",
            AutoSize = true,
            ForeColor = Color.DimGray,
            Location = new Point(12, 12)
        };
        _text = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Font = new Font("Microsoft YaHei UI", 10f),
            Text = ocrText,
            Bounds = new Rectangle(12, 36, size.Width - 24, size.Height - 92),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        _copy = new Button
        {
            Text = "复制",
            Bounds = new Rectangle(size.Width - 88, size.Height - 44, 76, 28),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        _copy.Click += (_, _) =>
        {
            ClipboardService.CopyText(_text.Text);
            Text = "OCR 文字（已复制 ✓）";
            var t = new System.Windows.Forms.Timer { Interval = 1200 };
            t.Tick += (_, _) => { Text = "OCR 文字（已复制到剪贴板）"; t.Stop(); t.Dispose(); };
            t.Start();
        };

        Controls.Add(_title);
        Controls.Add(_text);
        Controls.Add(_copy);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Shown += (_, _) => _text.Focus();
    }

    private static Point CenterOnScreen(Size size)
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        return new Point(wa.X + (wa.Width - size.Width) / 2, wa.Y + (wa.Height - size.Height) / 2);
    }
}