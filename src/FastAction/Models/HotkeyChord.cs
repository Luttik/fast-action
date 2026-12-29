namespace FastAction.Models;

/// <summary>Parsing, validation and display of key chords. No Windows dependencies.</summary>
public static class HotkeyChord
{
    public const uint ModAlt = 0x0001;
    public const uint ModCtrl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;

    public static bool TryParse(HotkeyConfig? config, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;

        if (config is null || string.IsNullOrWhiteSpace(config.Key))
        {
            return false;
        }

        foreach (var modifier in config.Modifiers ?? [])
        {
            modifiers |= NormalizeModifierName(modifier) switch
            {
                "Alt" => ModAlt,
                "Ctrl" => ModCtrl,
                "Shift" => ModShift,
                "Win" => ModWin,
                _ => 0u,
            };
        }

        var key = config.Key.Trim();
        if (key.Length == 1)
        {
            var c = char.ToUpperInvariant(key[0]);
            if (c is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
            {
                virtualKey = c;
                return true;
            }
        }

        virtualKey = key.ToLowerInvariant() switch
        {
            "space" => 0x20,
            "tab" => 0x09,
            "enter" or "return" => 0x0D,
            "escape" or "esc" => 0x1B,
            "f1" => 0x70,
            "f2" => 0x71,
            "f3" => 0x72,
            "f4" => 0x73,
            "f5" => 0x74,
            "f6" => 0x75,
            "f7" => 0x76,
            "f8" => 0x77,
            "f9" => 0x78,
            "f10" => 0x79,
            "f11" => 0x7A,
            "f12" => 0x7B,
            _ => 0u,
        };

        return virtualKey != 0;
    }

    /// <summary>
    /// A global hotkey is swallowed system-wide, so a plain "A" or "Shift+A" would make
    /// that key unusable for typing. Require Ctrl, Alt or Win unless it is a function key.
    /// </summary>
    public static bool IsSafeGlobalHotkey(HotkeyConfig? config) =>
        TryParse(config, out var modifiers, out var virtualKey)
        && ((modifiers & (ModAlt | ModCtrl | ModWin)) != 0 || virtualKey is >= 0x70 and <= 0x7B);

    public static string Format(HotkeyConfig? config)
    {
        if (config is null || string.IsNullOrWhiteSpace(config.Key))
        {
            return string.Empty;
        }

        var parts = (config.Modifiers ?? [])
            .Select(NormalizeModifierName)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Append(config.Key.Trim());
        return string.Join(" + ", parts);
    }

    private static string? NormalizeModifierName(string? modifier) =>
        modifier?.Trim().ToLowerInvariant() switch
        {
            "alt" => "Alt",
            "ctrl" or "control" => "Ctrl",
            "shift" => "Shift",
            "win" or "windows" or "cmd" => "Win",
            _ => null,
        };
}
