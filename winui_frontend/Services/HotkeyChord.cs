using System;
using System.Collections.Generic;
using System.Linq;

namespace SuzuEmojy.WinUI.Services;

/// <summary>
/// A global hotkey chord shared by config parsing, on-screen labels and the
/// keyboard-listening recorder. Modifier bits match Win32 MOD_ALT / MOD_CONTROL /
/// MOD_SHIFT / MOD_WIN so they can be handed straight to RegisterHotKey.
/// </summary>
internal readonly record struct HotkeyChord(uint Modifiers, uint VirtualKey)
{
    internal const uint ModAlt = 1;
    internal const uint ModControl = 2;
    internal const uint ModShift = 4;
    internal const uint ModWin = 8;

    private static readonly Dictionary<string, uint> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["backspace"] = 0x08, ["tab"] = 0x09, ["enter"] = 0x0D, ["return"] = 0x0D,
        ["esc"] = 0x1B, ["escape"] = 0x1B, ["space"] = 0x20, ["pgup"] = 0x21, ["pgdown"] = 0x22,
        ["end"] = 0x23, ["home"] = 0x24, ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27,
        ["down"] = 0x28, ["ins"] = 0x2D, ["insert"] = 0x2D, ["del"] = 0x2E, ["delete"] = 0x2E,
        [";"] = 0xBA, ["="] = 0xBB, [","] = 0xBC, ["comma"] = 0xBC, ["-"] = 0xBD, ["."] = 0xBE,
        ["/"] = 0xBF, ["`"] = 0xC0, ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE
    };

    internal static bool TryParse(string? text, out HotkeyChord chord)
    {
        uint modifiers = 0, key = 0;
        chord = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().ToLowerInvariant().Split('+');
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i].Trim();
            uint flag = part switch { "alt" => ModAlt, "ctrl" or "control" => ModControl, "shift" => ModShift, "win" or "windows" => ModWin, _ => 0 };
            if (flag != 0)
            {
                if ((modifiers & flag) != 0 || i == parts.Length - 1) return false;
                modifiers |= flag;
                continue;
            }
            if (i != parts.Length - 1) return false;
            if (part.Length == 1 && part[0] is >= 'a' and <= 'z') key = (uint)char.ToUpperInvariant(part[0]);
            else if (part.Length == 1 && part[0] is >= '0' and <= '9') key = part[0];
            else if (part.Length is 2 or 3 && part[0] == 'f' && int.TryParse(part.Substring(1), out int f) &&
                     f is >= 1 and <= 24 and not 12)
                key = (uint)(0x6F + f); // F12 is reserved by the debugger.
            else key = NamedKeys.GetValueOrDefault(part);
        }
        // RegisterHotKey consumes the key. Do not install global unmodified keys
        // or Shift-only typing chords.
        bool hasNonShiftModifier = (modifiers & (ModAlt | ModControl | ModWin)) != 0;
        bool isShiftFunctionKey = modifiers == ModShift && key is >= 0x70 and <= 0x87;
        if (key == 0 || (!hasNonShiftModifier && !isShiftFunctionKey)) return false;
        chord = new HotkeyChord(modifiers, key);
        return true;
    }

    internal static bool TryFormat(uint modifiers, uint key, out string text)
    {
        text = "";
        string? button = key switch
        {
            >= 'A' and <= 'Z' => ((char)(key + 32)).ToString(),
            >= '0' and <= '9' => ((char)key).ToString(),
            >= 0x70 and <= 0x87 => $"f{key - 0x6F}",
            _ => null,
        };
        if (button is null)
        {
            foreach (var (name, code) in NamedKeys)
                if (code == key) { button = name; break; }
        }
        if (button is null) return false;
        var parts = new List<string>(5);
        if ((modifiers & ModControl) != 0) parts.Add("ctrl");
        if ((modifiers & ModAlt) != 0) parts.Add("alt");
        if ((modifiers & ModShift) != 0) parts.Add("shift");
        if ((modifiers & ModWin) != 0) parts.Add("win");
        parts.Add(button);
        var formatted = string.Join("+", parts);
        if (!TryParse(formatted, out _)) return false;
        text = formatted;
        return true;
    }

    internal static bool TryFormat(uint modifiers, uint key, out HotkeyChord chord, out string text)
    {
        chord = default;
        text = "";
        if (!TryFormat(modifiers, key, out text)) return false;
        if (!TryParse(text, out chord)) return false;
        return true;
    }

    /// <summary>Returns "Ctrl + Shift + E" for UI labels; empty input yields an empty label.</summary>
    internal static string FormatDisplay(string? text)
    {
        var raw = (text ?? "").Trim();
        if (raw.Length == 0) return "";
        if (!TryParse(raw, out _)) return raw;
        return string.Join(" + ", raw.ToLowerInvariant()
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => part switch
            {
                "ctrl" or "control" => "Ctrl",
                "alt" => "Alt",
                "shift" => "Shift",
                "win" or "windows" => "Win",
                "pgup" => "PgUp",
                "pgdown" => "PgDn",
                "esc" or "escape" => "Esc",
                "return" => "Enter",
                "ins" => "Ins",
                "del" => "Del",
                "comma" => "Comma",
                _ => part.Length == 1 ? part.ToUpperInvariant() : char.ToUpperInvariant(part[0]) + part[1..],
            }));
    }

    /// <summary>Returns "Ctrl + Shift + …" while the user is still holding modifiers.</summary>
    internal static string FormatModifierPreview(uint modifiers)
    {
        var parts = new List<string>(4);
        if ((modifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & ModShift) != 0) parts.Add("Shift");
        if ((modifiers & ModWin) != 0) parts.Add("Win");
        return string.Join(" + ", parts);
    }
}