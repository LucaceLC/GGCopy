using System.Text.Json;

namespace GGCopy.Core;

/// <summary>Screenshot history entry metadata (images are stored on disk as PNG).</summary>
public sealed class HistoryEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset Date { get; set; } = DateTimeOffset.Now;
    public string FilePath { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Pinned { get; set; }
}

/// <summary>
/// Keeps recent captures on disk plus a JSON index, pruned to the configured limit.
/// Pure file/JSON logic — the UI layer converts to images lazily.
/// </summary>
public sealed class HistoryStore
{
    private readonly object _gate = new();
    private List<HistoryEntry> _entries = new();

    public string Folder { get; }
    public string IndexPath { get; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public HistoryStore(string? folder = null)
    {
        Folder = folder ?? Path.Combine(AppSettings.DefaultDirectory, "History");
        IndexPath = Path.Combine(Path.GetDirectoryName(Folder)!, "history.json");
        Directory.CreateDirectory(Folder);
        Load();
    }

    public IReadOnlyList<HistoryEntry> Entries
    {
        get { lock (_gate) return _entries.ToList(); }
    }

    public HistoryEntry? Last => Entries.FirstOrDefault();

    /// <summary>Add a PNG file to the index (newest first).</summary>
    public HistoryEntry Add(string pngPath, int pixelWidth, int pixelHeight, int limit)
    {
        var entry = new HistoryEntry
        {
            FilePath = pngPath,
            Width = pixelWidth,
            Height = pixelHeight
        };
        lock (_gate)
        {
            _entries.Insert(0, entry);
            Prune(limit);
            Save();
        }
        return entry;
    }

    public void Remove(HistoryEntry entry)
    {
        lock (_gate)
        {
            try { File.Delete(entry.FilePath); } catch { }
            _entries.RemoveAll(e => e.Id == entry.Id);
            Save();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            foreach (var e in _entries)
                try { File.Delete(e.FilePath); } catch { }
            _entries.Clear();
            Save();
        }
    }

    public void Prune(int limit)
    {
        if (limit <= 0 || _entries.Count <= limit) return;
        foreach (var e in _entries.Skip(limit))
            try { File.Delete(e.FilePath); } catch { }
        _entries = _entries.Take(limit).ToList();
    }

    public void SetLimit(int limit)
    {
        lock (_gate) { Prune(limit); Save(); }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(IndexPath)) return;
            var list = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(IndexPath), JsonOptions);
            _entries = (list ?? new List<HistoryEntry>()).Where(e => File.Exists(e.FilePath)).ToList();
        }
        catch
        {
            _entries = new List<HistoryEntry>();
        }
    }

    private void Save()
    {
        try { File.WriteAllText(IndexPath, JsonSerializer.Serialize(_entries, JsonOptions)); }
        catch { /* best effort */ }
    }
}