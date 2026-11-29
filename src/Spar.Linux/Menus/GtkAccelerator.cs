using System.Collections.Frozen;

namespace Spar.Linux;

/// <summary>
/// A shortcut as the SDK shows it ("Ctrl+Shift+K", "F2", "Ctrl+Plus") in GTK's accelerator syntax
/// (<c>"&lt;Control&gt;&lt;Shift&gt;k"</c>), which a popover menu draws beside its item; GTK shows it in the
/// desktop's own way. Null for a shortcut GTK would not read, which the item then shows without.
/// </summary>
internal static class GtkAccelerator
{
    /// <summary>The SDK's names of keys that are not one character, and their GDK key names.</summary>
    private static readonly FrozenDictionary<string, string> NamedKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Space"] = "space",
        ["Enter"] = "Return",
        ["Escape"] = "Escape",
        ["Tab"] = "Tab",
        ["Backspace"] = "BackSpace",
        ["Delete"] = "Delete",
        ["Insert"] = "Insert",
        ["Home"] = "Home",
        ["End"] = "End",
        ["PageUp"] = "Page_Up",
        ["PageDown"] = "Page_Down",
        ["Up"] = "Up",
        ["Down"] = "Down",
        ["Left"] = "Left",
        ["Right"] = "Right",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The GDK key names of the punctuation keys a shortcut may name.</summary>
    private static readonly FrozenDictionary<char, string> Punctuation = new Dictionary<char, string>
    {
        ['+'] = "plus",
        ['-'] = "minus",
        ['='] = "equal",
        [','] = "comma",
        ['.'] = "period",
        ['/'] = "slash",
        ['\\'] = "backslash",
        [';'] = "semicolon",
        ['\''] = "apostrophe",
        ['['] = "bracketleft",
        [']'] = "bracketright",
        ['`'] = "grave",
    }.ToFrozenDictionary();

    public static string? From(string? shortcut)
    {
        if (string.IsNullOrEmpty(shortcut))
        {
            return null;
        }

        // "Ctrl++" names the plus key: the last part is empty after the split.
        var parts = new List<string>(shortcut.Split('+'));
        if (parts.Count > 1 && parts[^1].Length == 0 && parts[^2].Length == 0)
        {
            parts.RemoveRange(parts.Count - 2, 2);
            parts.Add("+");
        }

        var accelerator = new System.Text.StringBuilder();
        foreach (var modifier in parts.Take(parts.Count - 1))
        {
            var name = modifier switch
            {
                "Ctrl" => "<Control>",
                "Shift" => "<Shift>",
                "Alt" => "<Alt>",
                _ => null,
            };
            if (name is null)
            {
                return null;
            }

            accelerator.Append(name);
        }

        if (Key(parts[^1]) is not { } key)
        {
            return null;
        }

        return accelerator.Append(key).ToString();
    }

    private static string? Key(string key)
    {
        if (key.Length == 1)
        {
            var character = key[0];
            if (char.IsAsciiLetterOrDigit(character))
            {
                return char.ToLowerInvariant(character).ToString();
            }

            return Punctuation.GetValueOrDefault(character);
        }

        if (NamedKeys.TryGetValue(key, out var named))
        {
            return named;
        }

        var function = key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out var number) && number is >= 1 and <= 24;
        return function ? key : null;
    }
}
