using System.Diagnostics.CodeAnalysis;

namespace DuckOut.Config;

[Flags]
internal enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>A global hotkey such as "Pause" or "Ctrl+Alt+Shift+F13".</summary>
internal readonly record struct Hotkey(HotkeyModifiers Modifiers, Keys Key)
{
    private static readonly Dictionary<string, Keys> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Break"] = Keys.Pause,
        ["ScrollLock"] = Keys.Scroll,
        ["Esc"] = Keys.Escape,
        ["Del"] = Keys.Delete,
        ["Ins"] = Keys.Insert,
    };

    private static readonly HashSet<Keys> ModifierKeys =
    [
        Keys.ControlKey, Keys.LControlKey, Keys.RControlKey, Keys.Control,
        Keys.ShiftKey, Keys.LShiftKey, Keys.RShiftKey, Keys.Shift,
        Keys.Menu, Keys.LMenu, Keys.RMenu, Keys.Alt,
        Keys.LWin, Keys.RWin,
    ];

    public uint VirtualKey => (uint)(Key & Keys.KeyCode);

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) { parts.Add("Ctrl"); }
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) { parts.Add("Alt"); }
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) { parts.Add("Shift"); }
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) { parts.Add("Win"); }
        parts.Add(KeyName(Key));
        return string.Join("+", parts);
    }

    public static bool TryParse(string? text, out Hotkey hotkey, [NotNullWhen(false)] out string? error)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "no key given.";
            return false;
        }

        var tokens = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = HotkeyModifiers.None;
        for (int i = 0; i < tokens.Length - 1; i++)
        {
            var mod = tokens[i].ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyModifiers.Control,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "win" or "windows" => HotkeyModifiers.Win,
                _ => (HotkeyModifiers?)null,
            };
            if (mod is null)
            {
                error = $"'{tokens[i]}' isn't a modifier (use Ctrl, Alt, Shift or Win).";
                return false;
            }
            modifiers |= mod.Value;
        }

        string keyText = tokens[^1];
        if (!TryParseKey(keyText, out var key))
        {
            error = $"'{keyText}' isn't a key name (examples: Pause, F13, Space, H).";
            return false;
        }
        if (ModifierKeys.Contains(key))
        {
            error = "the hotkey needs a key as well as modifiers.";
            return false;
        }
        if (key == Keys.F12 && modifiers == HotkeyModifiers.None)
        {
            error = "F12 is reserved by Windows for the debugger and can't be a hotkey.";
            return false;
        }

        var candidate = new Hotkey(modifiers, key);
        if (TeamsConflict(candidate) is { } teamsAction)
        {
            error = $"{candidate} is Teams' own shortcut for \"{teamsAction}\". If DuckOut weren't running, it would do that instead.";
            return false;
        }

        hotkey = candidate;
        error = null;
        return true;
    }

    /// <summary>
    /// Teams meeting shortcuts a DuckOut hotkey must never collide with. Ctrl+Shift+M/O/H/K/E come from the
    /// AcceleratorKey values in the Phase 1 dumps; Ctrl+Space is Teams' hold-to-unmute.
    /// </summary>
    private static readonly Dictionary<Hotkey, string> TeamsShortcuts = new()
    {
        [new(HotkeyModifiers.Control, Keys.Space)] = "hold to unmute",
        [new(HotkeyModifiers.Control | HotkeyModifiers.Shift, Keys.M)] = "mute/unmute",
        [new(HotkeyModifiers.Control | HotkeyModifiers.Shift, Keys.O)] = "camera on/off",
        [new(HotkeyModifiers.Control | HotkeyModifiers.Shift, Keys.H)] = "leave the meeting",
        [new(HotkeyModifiers.Control | HotkeyModifiers.Shift, Keys.K)] = "raise hand",
        [new(HotkeyModifiers.Control | HotkeyModifiers.Shift, Keys.E)] = "share screen",
    };

    public static string? TeamsConflict(Hotkey hotkey) => TeamsShortcuts.GetValueOrDefault(hotkey);

    private static bool TryParseKey(string text, out Keys key)
    {
        if (Aliases.TryGetValue(text, out key))
        {
            return true;
        }
        if (text.Length == 1 && char.IsAsciiDigit(text[0]))
        {
            key = Keys.D0 + (text[0] - '0');
            return true;
        }
        if (text.Length == 1 && char.IsAsciiLetter(text[0]))
        {
            key = Keys.A + (char.ToUpperInvariant(text[0]) - 'A');
            return true;
        }
        return Enum.TryParse(text, ignoreCase: true, out key) && Enum.IsDefined(key) && key != Keys.None &&
               (key & ~Keys.KeyCode) == 0 && !int.TryParse(text, out _);
    }

    private static string KeyName(Keys key) => key switch
    {
        >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
        Keys.Scroll => "ScrollLock",
        _ => key.ToString(),
    };
}
