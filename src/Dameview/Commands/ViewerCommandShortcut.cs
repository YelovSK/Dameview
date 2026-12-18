using System.Text;
using Dameview.Win32.Input;

namespace Dameview.Commands;

internal readonly record struct ViewerCommandShortcut(
    WindowKey Key,
    bool Control = false,
    bool Shift = false)
{
    // Keys whose enum name would read badly in the UI and in settings. Anything absent
    // uses the enum name, which parses back through Enum.TryParse.
    private static readonly (WindowKey Key, string Label)[] KeyLabels =
    [
        (WindowKey.Number0, "0"),
        (WindowKey.Number1, "1"),
        (WindowKey.Number2, "2"),
        (WindowKey.Number3, "3"),
        (WindowKey.Number4, "4"),
        (WindowKey.Number5, "5"),
        (WindowKey.Number6, "6"),
        (WindowKey.Number7, "7"),
        (WindowKey.Number8, "8"),
        (WindowKey.Number9, "9"),
        (WindowKey.Semicolon, ";"),
        (WindowKey.Equals, "="),
        (WindowKey.Comma, ","),
        (WindowKey.Minus, "-"),
        (WindowKey.Period, "."),
        (WindowKey.Slash, "/"),
        (WindowKey.Grave, "`"),
        (WindowKey.BracketLeft, "["),
        (WindowKey.Backslash, "\\"),
        (WindowKey.BracketRight, "]"),
        (WindowKey.Quote, "'"),
    ];

    /// <summary>The form settings store, which has to survive their "+" and space separators.</summary>
    internal string Text => Modifiers + GetKeyLabel(Key);

    /// <summary>How the shortcut reads on screen.</summary>
    internal string Label => Modifiers + GetDisplayKeyLabel(Key);

    private string Modifiers => (Control ? "Ctrl+" : string.Empty) + (Shift ? "Shift+" : string.Empty);

    internal static bool TryParse(string text, out ViewerCommandShortcut shortcut)
    {
        shortcut = default;
        string[] parts = text.Split('+', StringSplitOptions.TrimEntries);
        bool control = false;
        bool shift = false;
        for (int index = 0; index < parts.Length - 1; index++)
        {
            if (string.Equals(parts[index], "Ctrl", StringComparison.OrdinalIgnoreCase))
            {
                control = true;
            }
            else if (string.Equals(parts[index], "Shift", StringComparison.OrdinalIgnoreCase))
            {
                shift = true;
            }
            else
            {
                return false;
            }
        }

        if (!TryParseKey(parts[^1], out WindowKey key))
        {
            return false;
        }

        shortcut = new ViewerCommandShortcut(key, control, shift);
        return true;
    }

    private static string GetKeyLabel(WindowKey key)
    {
        foreach ((WindowKey candidate, string label) in KeyLabels)
        {
            if (candidate == key)
            {
                return label;
            }
        }

        return key.ToString();
    }

    private static string GetDisplayKeyLabel(WindowKey key) => key switch
    {
        WindowKey.NumpadAdd => "Num +",
        WindowKey.NumpadSubtract => "Num −",
        WindowKey.NumpadMultiply => "Num *",
        WindowKey.NumpadDivide => "Num /",
        WindowKey.NumpadDecimal => "Num .",
        _ => SplitWords(GetKeyLabel(key)),
    };

    // A word starts where lowercase meets an uppercase letter or a digit, so F12 stays whole.
    private static string SplitWords(string name)
    {
        var words = new StringBuilder(name.Length + 4);
        for (int index = 0; index < name.Length; index++)
        {
            char current = name[index];
            if (index > 0 && char.IsLower(name[index - 1]) && (char.IsUpper(current) || char.IsDigit(current)))
            {
                words.Append(' ');
            }

            words.Append(current);
        }

        return words.ToString();
    }

    private static bool TryParseKey(string text, out WindowKey key)
    {
        foreach ((WindowKey candidate, string label) in KeyLabels)
        {
            if (string.Equals(label, text, StringComparison.OrdinalIgnoreCase))
            {
                key = candidate;
                return true;
            }
        }

        return Enum.TryParse(text, ignoreCase: true, out key) && Enum.IsDefined(key);
    }
}
