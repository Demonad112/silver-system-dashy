namespace Board.Collectors.Calls;

/// <summary>Win32 <c>RegisterHotKey</c> modifier flags.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>
/// A global hotkey such as <c>ctrl+alt+c</c>: at least one of ctrl/alt/win plus one key (A-Z, 0-9, F1-F24).
/// Parsing is platform-neutral; <c>Board.Shell.GlobalHotkey</c> registers it on Windows.
/// </summary>
public sealed record HotkeySpec(HotkeyModifiers Modifiers, int VirtualKey, string Text)
{
    public static HotkeySpec Default { get; } = Parse("ctrl+alt+c")!;

    /// <summary>Parses a spec; returns null for <c>off</c>. Throws <see cref="FormatException"/> when invalid.</summary>
    public static HotkeySpec? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("hotkey is empty");
        }

        var t = text.Trim().ToLowerInvariant();
        if (t == "off")
        {
            return null;
        }

        var parts = t.Split('+', StringSplitOptions.TrimEntries);
        var mods = HotkeyModifiers.None;
        foreach (var p in parts[..^1])
        {
            var m = p switch
            {
                "ctrl" or "control" => HotkeyModifiers.Control,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "win" => HotkeyModifiers.Win,
                _ => throw new FormatException($"unknown modifier '{p}' (use ctrl, alt, shift, win)"),
            };
            if (mods.HasFlag(m))
            {
                throw new FormatException($"modifier '{p}' appears twice");
            }

            mods |= m;
        }

        if ((mods & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) == 0)
        {
            throw new FormatException("hotkey needs ctrl, alt or win so it does not fire while typing");
        }

        var key = parts[^1];
        int vk;
        if (key.Length == 1 && char.IsAsciiLetterLower(key[0]))
        {
            vk = char.ToUpperInvariant(key[0]);
        }
        else if (key.Length == 1 && char.IsAsciiDigit(key[0]))
        {
            vk = key[0];
        }
        else if (key.Length is 2 or 3 && key[0] == 'f' && int.TryParse(key[1..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var f) && f is >= 1 and <= 24)
        {
            vk = 0x70 + f - 1;
        }
        else
        {
            throw new FormatException($"unknown key '{key}' (use a-z, 0-9 or f1-f24)");
        }

        return new HotkeySpec(mods, vk, t);
    }
}
