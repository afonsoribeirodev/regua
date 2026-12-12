using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Regua.Ui;

/// <summary>Atalhos que funcionam em todo o Windows.</summary>
public sealed class Hotkeys : IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);

    readonly HwndSource _window = new(new HwndSourceParameters("ReguaAtalhos") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
    readonly List<string> _names = new();
    public HashSet<string> Failed { get; } = new();
    public event Action<string>? Pressed;

    public Hotkeys() => _window.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
    {
        if (msg == 0x0312 && (int)w < _names.Count) { Pressed?.Invoke(_names[(int)w]); handled = true; }
        return IntPtr.Zero;
    });

    public void Register(IReadOnlyDictionary<string, string> keys)
    {
        Clear();
        foreach (var (name, text) in keys)
        {
            int id = _names.Count;
            _names.Add(name);
            if (string.IsNullOrEmpty(text)) continue;
            const uint noRepeat = 0x4000;
            if (Parse(text) is not { } k || !RegisterHotKey(_window.Handle, id, (uint)k.Mods | noRepeat, (uint)KeyInterop.VirtualKeyFromKey(k.Key)))
                Failed.Add(name);
        }
    }

    public void Clear()
    {
        for (int i = 0; i < _names.Count; i++) UnregisterHotKey(_window.Handle, i);
        _names.Clear();
        Failed.Clear();
    }

    public static string Format(ModifierKeys m, Key k)
    {
        var parts = new List<string>();
        if (m.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (m.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (m.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (m.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(k.ToString());
        return string.Join("+", parts);
    }

    public static (ModifierKeys Mods, Key Key)? Parse(string text)
    {
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !Enum.TryParse<Key>(parts[^1], true, out var key)) return null;
        var m = ModifierKeys.None;
        foreach (var p in parts.SkipLast(1))
            m |= p switch { "Ctrl" => ModifierKeys.Control, "Alt" => ModifierKeys.Alt, "Shift" => ModifierKeys.Shift, "Win" => ModifierKeys.Windows, _ => 0 };
        return (m, key);
    }

    public void Dispose() { Clear(); _window.Dispose(); }
}
