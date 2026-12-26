using System.Globalization;

namespace Cloudwall.Shared.Net;

public static class PlayerName
{
    public const string Rule = "Use letters, numbers, single spaces and - _ ' . in your name.";

    /// <summary>Rules out invisible characters, which would let someone look exactly like another player.</summary>
    public static bool IsValid(string name)
    {
        if (name.Length is 0 or > SimConfig.MaxNameLength || name != name.Trim() || name.Contains("  ") || !name.Any(char.IsLetterOrDigit))
            return false;
        return name.All(c => char.IsLetterOrDigit(c) || " -_'.".Contains(c)
            || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark);
    }
}
