using System.Text.Json.Serialization;
namespace GGCopy.Core;

public enum HotkeyModifier
{
    Command,
    Option,
    Control,
    Shift,
}

/// <summary>
/// A keyboard hotkey: modifiers + key, e.g. "F1", "ctrl+shift+A".
/// JSON shape ({key, modifiers:[...]}) matches the macOS implementation so a settings file can be shared.
/// </summary>
public sealed class Hotkey : IEquatable<Hotkey>
{
    public string Key { get; set; } = "";
    public HashSet<HotkeyModifier> Modifiers { get; set; } = new();

    public Hotkey() { }

    public Hotkey(IEnumerable<HotkeyModifier>? modifiers, string key)
    {
        Modifiers = modifiers != null ? new HashSet<HotkeyModifier>(modifiers) : new HashSet<HotkeyModifier>();
        Key = (key ?? "").Trim().ToLowerInvariant();
    }

    /// <summary>Parse "cmd+shift+a", "F1", "Ctrl+Alt+T". Unknown tokens are ignored.</summary>
    public static Hotkey? Parse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var parts = raw.Split('+').Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).ToList();
        if (parts.Count == 0) return null;
        var key = parts[^1];
        var mods = new HashSet<HotkeyModifier>();
        foreach (var token in parts.Take(parts.Count - 1))
        {
            switch (token)
            {
                case "cmd": case "command": case "win": case "⌘": mods.Add(HotkeyModifier.Command); break;
                case "alt": case "option": case "opt": case "⌥": mods.Add(HotkeyModifier.Option); break;
                case "ctrl": case "control": case "⌃": mods.Add(HotkeyModifier.Control); break;
                case "shift": case "⇧": mods.Add(HotkeyModifier.Shift); break;
            }
        }
        if (parts.Count == 1 && new[] { "cmd", "command", "win", "alt", "option", "ctrl", "control", "shift" }.Contains(key)) return null;
        return new Hotkey(mods, key);
    }

    /// <summary>Display string in Windows style: Ctrl, Alt, Shift, Win, then key.</summary>
    [JsonIgnore]
    public string Display
    {
        get
        {
            var parts = new List<string>();
            if (Modifiers.Contains(HotkeyModifier.Control)) parts.Add("Ctrl");
            if (Modifiers.Contains(HotkeyModifier.Option)) parts.Add("Alt");
            if (Modifiers.Contains(HotkeyModifier.Shift)) parts.Add("Shift");
            if (Modifiers.Contains(HotkeyModifier.Command)) parts.Add("Win");
            parts.Add(DisplayKey(Key));
            return string.Join("+", parts);
        }
    }

    public static string DisplayKey(string key) => key.ToLowerInvariant() switch
    {
        "space" => "Space",
        "return" or "enter" => "Enter",
        "escape" or "esc" => "Esc",
        "tab" => "Tab",
        "delete" or "backspace" => "Backspace",
        "up" => "↑",
        "down" => "↓",
        "left" => "←",
        "right" => "→",
        _ => key.ToUpperInvariant()
    };

    [JsonIgnore]
    public bool IsFunctionKey =>
        Key.Length > 1 && Key[0] == 'f' && int.TryParse(Key.AsSpan(1), out var n) && n >= 1 && n <= 24;

    public bool Equals(Hotkey? other) =>
        other != null && Key == other.Key && Modifiers.SetEquals(other.Modifiers);

    public override bool Equals(object? obj) => obj is Hotkey h && Equals(h);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Key);
        foreach (var m in Modifiers.OrderBy(x => x)) hash.Add(m);
        return hash.ToHashCode();
    }

    /// <summary>Stable storage string (e.g. "ctrl+shift+a"), used in logs and diagnostics.</summary>
    [JsonIgnore]
    public string Canonical => string.Join("+",
        new[]
        {
            Modifiers.Contains(HotkeyModifier.Control) ? "ctrl" : null,
            Modifiers.Contains(HotkeyModifier.Option) ? "alt" : null,
            Modifiers.Contains(HotkeyModifier.Shift) ? "shift" : null,
            Modifiers.Contains(HotkeyModifier.Command) ? "cmd" : null,
            Key
        }.Where(s => s != null)!);
}

/// <summary>Action identifiers persisted in settings.</summary>
public enum HotkeyAction
{
    StartCapture,
    PasteImage,
    ToggleColors,
    QuickSave,
}

public static class HotkeyActionExtensions
{
    /// <summary>
    /// Defaults avoid bare function keys. Windows users expect Ctrl-based combos, so the Win-key
    /// combos from macOS are mapped to Ctrl here (Alt+Shift+X is also a safe fallback).
    /// </summary>
    public static Hotkey DefaultHotkey(this HotkeyAction action) => action switch
    {
        HotkeyAction.StartCapture => new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "a"),
        HotkeyAction.PasteImage => new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "p"),
        HotkeyAction.ToggleColors => new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "h"),
        HotkeyAction.QuickSave => new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "s"),
        _ => new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "a"),
    };

    public static string Label(this HotkeyAction action) => action switch
    {
        HotkeyAction.StartCapture => "截图",
        HotkeyAction.PasteImage => "贴图",
        HotkeyAction.ToggleColors => "显示/隐藏贴图",
        HotkeyAction.QuickSave => "快速保存",
        _ => action.ToString()!
    };
}
