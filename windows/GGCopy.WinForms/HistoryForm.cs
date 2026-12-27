using System.Drawing;
using GGCopy.Core;

namespace GGCopy;

/// <summary>Grid of recent screenshots. Double-click to pin, Enter to copy, Delete to remove.</summary>
internal sealed class HistoryForm : Form
{
    private readonly HistoryStore _store;
    private readonly AppSettings _settings;
    private readonly Action<HistoryEntry> _onPin;
    private readonly Action<HistoryEntry> _onCopy;
    private readonly FlowLayoutPanel _grid;
    private readonly List<HistoryCard> _cards = new();
    private HistoryCard? _selected;

    public HistoryForm(HistoryStore store, AppSettings settings, Action<HistoryEntry> onPin, Action<HistoryEntry> onCopy)
    {
        _store = store;
        _settings = settings;
        _onPin = onPin;
        _onCopy = onCopy;

        Text = "GGCopy 历史记录（双击贴图 · Enter 复制 · Delete 删除）";
        ClientSize = new Size(680, 460);
        MinimumSize = new Size(480, 320);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(12, 8, 12, 4),
            FlowDirection = FlowDirection.LeftToRight
        };
        var hint = new Label { Text = "双击 = 贴图    Enter = 复制    Delete = 删除", AutoSize = true, ForeColor = Color.DimGray };
        hint.Location = new Point(12, 12);
        var clear = new Button { Text = "清空历史", AutoSize = true, Location = new Point(560, 6) };
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "确定清空全部历史记录？", "GGCopy", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _store.Clear();
                Reload();
            }
        };
        top.Controls.Add(hint);
        top.Controls.Add(clear);

        _grid = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(12),
            BackColor = Color.White
        };
        Controls.Add(_grid);
        Controls.Add(top);

        KeyDown += (_, e) =>
        {
            if (_selected == null) return;
            if (e.KeyCode == Keys.Enter) { _onCopy(_selected.Entry); Close(); }
            if (e.KeyCode == Keys.Delete)
            {
                _store.Remove(_selected.Entry);
                Reload();
            }
        };

        Reload();
    }

    public void Reload()
    {
        _grid.SuspendLayout();
        foreach (var c in _cards) c.Dispose();
        _cards.Clear();
        _selected = null;
        foreach (var entry in _store.Entries)
        {
            var card = new HistoryCard(entry);
            card.Selected += c =>
            {
                foreach (var other in _cards) other.IsSelected = ReferenceEquals(other, c);
                _selected = c;
            };
            card.DoubleClickPin += () => { _onPin(entry); Close(); };
            _cards.Add(card);
            _grid.Controls.Add(card);
        }
        if (_cards.Count == 0)
        {
            _grid.Controls.Add(new Label
            {
                Text = "还没有截图历史。按 " + _settings.Hotkeys.GetValueOrDefault(HotkeyAction.StartCapture)?.Display + " 截图。",
                AutoSize = true,
                ForeColor = Color.Gray,
                Location = new Point(20, 20)
            });
        }
        _grid.ResumeLayout();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Reload();
    }
}

/// <summary>A single thumbnail card in the history grid.</summary>
internal sealed class HistoryCard : Control
{
    private readonly HistoryEntry _entry;
    private Bitmap? _thumb;
    private bool _selected;
    private Image? _full;

    public HistoryEntry Entry => _entry;
    public event Action<HistoryCard>? Selected;
    public event Action? DoubleClickPin;

    public bool IsSelected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    public HistoryCard(HistoryEntry entry)
    {
        _entry = entry;
        Size = new Size(140, 128);
        Margin = new Padding(4);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Color.White;
        try
        {
            using var fs = new FileStream(entry.FilePath, FileMode.Open, FileAccess.Read);
            _full = Image.FromStream(fs);
            _thumb = new Bitmap(_full, 132, Math.Max(1, 132 * _full.Height / Math.Max(1, _full.Width)));
        }
        catch { /* file may have been deleted externally */ }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Selected?.Invoke(this);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        DoubleClickPin?.Invoke();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = new Rectangle(3, 3, Width - 7, Height - 7);
        using var bg = new SolidBrush(_selected ? Color.FromArgb(230, 240, 255) : Color.White);
        using var border = new Pen(_selected ? Color.FromArgb(0, 122, 255) : Color.FromArgb(220, 220, 220), _selected ? 2f : 1f);
        g.FillRectangle(bg, r);
        g.DrawRectangle(border, r);
        if (_thumb != null)
        {
            var maxW = Width - 12; var maxH = Height - 30;
            var scale = Math.Min(maxW / (float)_thumb.Width, maxH / (float)_thumb.Height);
            var w = _thumb.Width * scale; var h = _thumb.Height * scale;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(_thumb, new RectangleF(r.X + (r.Width - w) / 2, r.Y + 6, w, h));
        }
        else
        {
            using var gray = new SolidBrush(Color.Gainsboro);
            g.FillRectangle(gray, r.X + 4, r.Y + 6, r.Width - 8, r.Height - 30);
        }
        using var font = new Font("Segoe UI", 8f);
        using var tb = new SolidBrush(Color.Gray);
        var text = $"{_entry.Width}×{_entry.Height}  {_entry.Date:MM-dd HH:mm}";
        g.DrawString(text, font, tb, r.X + 4, r.Bottom - 18);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _thumb?.Dispose(); _full?.Dispose(); }
        base.Dispose(disposing);
    }
}