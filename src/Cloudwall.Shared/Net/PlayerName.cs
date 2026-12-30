using System.Globalization;

namespace Cloudwall.Shared.Net;

public static class PlayerName
{
    public const string Rule = "Use letters, numbers, single spaces and - _ ' . in your name.";

    /// <summary>
    /// Rules out invisible characters, and accents that are written apart from their letter, as é can be one character or two. Either would let someone
    /// look exactly like another player. See <see cref="Tidy"/>.
    /// </summary>
    public static bool IsValid(string name)
    {
        if (name.Length is 0 or > SimConfig.MaxNameLength || name != name.Trim() || name.Contains("  ") || !name.Any(char.IsLetterOrDigit))
            return false;
        return name.All(c => !Unseen(c) && (char.IsLetterOrDigit(c) || " -_'.".Contains(c)
            || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark));
    }

    /// <summary>The same name with every accent on its letter, as some keyboards write them apart. The server can't do that, as it may run without any languages.</summary>
    public static string Tidy(string name) => name.Any(char.IsSurrogate) ? name.Trim() : name.Trim().Normalize();

    /// <summary>Accents that stand apart, letters that are only there to fill a gap, and what only chooses how the character before it looks.</summary>
    private static bool Unseen(char c) => c is (>= '\u0300' and <= '\u036F') or '\u115F' or '\u1160' or (>= '\u17B4' and <= '\u17B5') or (>= '\u180B' and <= '\u180F') or (>= '\u1AB0' and <= '\u1AFF')
        or (>= '\u1DC0' and <= '\u1DFF') or (>= '\u20D0' and <= '\u20FF') or '\u3164' or (>= '\uFE00' and <= '\uFE0F') or (>= '\uFE20' and <= '\uFE2F') or '\uFFA0';
}
