using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace EveOPreview.UI;

/// <summary>Maps localized EVE window separators to the existing full-title profile key.</summary>
public static class EveClientTitle
{
    public const string Prefix = "EVE - ";

    [return: NotNullIfNotNull(nameof(title))]
    public static string? Normalize(string? title)
    {
        if (title is null || title.StartsWith(Prefix, StringComparison.Ordinal)) return title;
        return CharacterName(title) is { } name ? Prefix + name : title;
    }

    public static string? CharacterName(string? title)
    {
        int start = NameStart(title);
        return start >= 0 && !title.AsSpan(start).IsWhiteSpace() ? title![start..] : null;
    }

    public static bool IsCharacter(string? title)
    {
        int start = NameStart(title);
        return start >= 0 && !title.AsSpan(start).IsWhiteSpace();
    }

    public static bool IsEmptyCharacterTitle(string? title)
    {
        int start = NameStart(title);
        return start >= 0 && title.AsSpan(start).IsWhiteSpace();
    }

    // Require the EVE prefix and a spaced separator. Never replace punctuation
    // inside a pilot's name, an application label or the native window title.
    private static int NameStart(string? title)
    {
        if (title is not { Length: >= 5 } || !title.StartsWith("EVE", StringComparison.OrdinalIgnoreCase)
            || char.GetUnicodeCategory(title[3]) != UnicodeCategory.SpaceSeparator
            || !Rune.TryGetRuneAt(title, 4, out var dash)
            || (dash.Value != '\u2212' && Rune.GetUnicodeCategory(dash) != UnicodeCategory.DashPunctuation))
            return -1;
        int end = 4 + dash.Utf16SequenceLength;
        if (title.Length == end) return end;
        return char.GetUnicodeCategory(title[end]) == UnicodeCategory.SpaceSeparator ? end + 1 : -1;
    }
}
