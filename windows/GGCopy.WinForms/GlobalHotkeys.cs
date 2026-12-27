using GGCopy.Core;


namespace GGCopy;

/// <summary>
/// Global hotkeys via RegisterHotKey (Windows counterpart of Carbon RegisterEventHotKey on macOS).
/// Each action gets a stable integer id; WM_HOTKEY is received on a hidden message-only window.
/// </summary>
internal sealed class GlobalHotkeys : IDisposable
{
    private MessageWindow? _window;
    private readonly Dictionary<int, HotkeyAction> _byId = new();
    private readonly List<int> _registered = new();
    private Action<HotkeyAction>? _handler;

    public GlobalHotkeys()
    {
        _window = new MessageWindow(WndProc);
    }

    public void Start(IReadOnlyDictionary<HotkeyAction, Hotkey> bindings, Action<HotkeyAction> handler)
    {
        _handler = handler;
        Update(bindings);
    }

    public void Update(IReadOnlyDictionary<HotkeyAction, Hotkey> bindings)
    {
        UnregisterAll();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            if (bindings == null || !bindings.TryGetValue(action, out var hk) || hk == null) continue;
            var (mods, vk) = ToWin(hk);
            if (vk == 0)
            {
                GGLog.Write($"hotkey unsupported: {action} {hk.Canonical}");
                continue;
            }
            var id = (int)action + 1;
            if (Native.RegisterHotKey(_window!.Handle, id, mods | Native.MOD_NOREPEAT, vk))
            {
                _byId[id] = action;
                _registered.Add(id);
            }
            else
            {
                GGLog.Write($"hotkey register failed: {action} {hk.Display} err={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");
            }
        }
        GGLog.Write("hotkeys installed: " + string.Join(" ", _byId.Values.Select(a => $"{a}:{bindings![a].Display}")));
    }

    public void UnregisterAll()
    {
        foreach (var id in _registered) Native.UnregisterHotKey(_window!.Handle, id);
        _registered.Clear();
        _byId.Clear();
    }

    private IntPtr WndProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Native.WM_HOTKEY)
        {
            var id = (int)wParam;
            if (_byId.TryGetValue(id, out var action))
            {
                var handler = _handler;
                if (handler != null)
                {
                    // Defer: closing the overlay synchronously inside the hotkey callback can re-enter.
                    // The caller (ApplicationContext) marshals to the UI thread; invoke directly here
                    // would run on the hotkey thread, so post to the main UI sync context instead.
                    Ui.Post(_ => handler(action), null);
                }
                return IntPtr.Zero;
            }
        }
        return Native.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    /// <summary>Map a Hotkey to Win32 (modifiers, virtual-key). Returns vk=0 when unsupported.</summary>
    public static (uint Mods, uint Vk) ToWin(Hotkey hk)
    {
        uint mods = 0;
        if (hk.Modifiers.Contains(HotkeyModifier.Control)) mods |= Native.MOD_CONTROL;
        if (hk.Modifiers.Contains(HotkeyModifier.Option)) mods |= Native.MOD_ALT;
        if (hk.Modifiers.Contains(HotkeyModifier.Shift)) mods |= Native.MOD_SHIFT;
        if (hk.Modifiers.Contains(HotkeyModifier.Command)) mods |= Native.MOD_WIN;
        return (mods, VirtualKeyFromName(hk.Key));
    }

    public static uint VirtualKeyFromName(string key)
    {
        key = key.Trim().ToLowerInvariant();
        if (key.Length == 1)
        {
            var c = char.ToUpperInvariant(key[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') return (uint)c;
        }
        return key switch
        {
            "f1" => 0x70, "f2" => 0x71, "f3" => 0x72, "f4" => 0x73, "f5" => 0x74, "f6" => 0x75,
            "f7" => 0x76, "f8" => 0x77, "f9" => 0x78, "f10" => 0x79, "f11" => 0x7A, "f12" => 0x7B,
            "f13" => 0x7C, "f14" => 0x7D, "f15" => 0x7E, "f16" => 0x7F, "f17" => 0x80, "f18" => 0x81,
            "f19" => 0x82, "f20" => 0x83, "f21" => 0x84, "f22" => 0x85, "f23" => 0x86, "f24" => 0x87,
            "space" => 0x20, "return" or "enter" => 0x0D, "escape" or "esc" => 0x1B, "tab" => 0x09,
            "delete" or "backspace" => 0x08, "up" => 0x26, "down" => 0x28, "left" => 0x25, "right" => 0x27,
            "printscreen" or "prtsc" or "snapshot" => 0x2C, "insert" => 0x2D, "home" => 0x24, "end" => 0x23,
            "pageup" => 0x21, "pagedown" => 0x22, "pause" => 0x13, "numlock" => 0x90,
            "," => 0xBC, "." => 0xBE, "/" => 0xBF, ";" => 0xBA, "=" => 0xBB, "-" => 0xBD, "`" => 0xC0,
            "[" => 0xDB, "]" => 0xDD, "\\" => 0xDC, "'" => 0xDE,
            _ => 0
        };
    }

    /// <summary>Human-readable key name from a virtual-key code (for hotkey recording in Settings).</summary>
    public static string KeyNameFromVirtualKey(uint vk)
    {
        if (vk is >= 0x70 and <= 0x87) return $"f{vk - 0x6F}";
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        return vk switch
        {
            0x20 => "space", 0x0D => "return", 0x1B => "escape", 0x09 => "tab", 0x08 => "backspace",
            0x26 => "up", 0x28 => "down", 0x25 => "left", 0x27 => "right",
            0x2C => "printscreen", 0x2D => "insert", 0x24 => "home", 0x23 => "end",
            0x21 => "pageup", 0x22 => "pagedown", 0x90 => "numlock", 0x13 => "pause",
            0xBC => ",", 0xBE => ".", 0xBF => "/", 0xBA => ";", 0xBB => "=", 0xBD => "-", 0xC0 => "`",
            0xDB => "[", 0xDD => "]", 0xDC => "\\", 0xDE => "'",
            _ => ""
        };
    }

    public void Dispose()
    {
        UnregisterAll();
        _window?.Dispose();
        _window = null;
    }

}
