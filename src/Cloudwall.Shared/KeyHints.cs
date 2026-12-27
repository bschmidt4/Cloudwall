using System.Text.RegularExpressions;

namespace Cloudwall.Shared;

/// <summary>
/// Hints name keys as they are at first, such as "E: open the door" or "Press Tab". Whoever chose others has to read those. So that no hint needs
/// to know about it, the names are exchanged when it is shown. They are found by how hints are written: "E: ", "W and S: ", "Press E", "Hold T" and "(Y)".
/// </summary>
public static partial class KeyHints
{
    private const string Key = "(?:Tab|Shift|Space|Ctrl|[A-Z]|/)";

    [GeneratedRegex($@"(?<![\w'])(?:{Key} and {Key}|{Key})(?=: )|(?<=\b(?:[Pp]ress|[Hh]old|[Hh]olding) ){Key}(?!\w)|(?<=\(){Key}(?=\))|^/(?= shows )")]
    private static partial Regex Names();

    /// <param name="nameOf">What the key is called now that had some name at first.</param>
    public static string Say(string text, Func<string, string> nameOf) => Names().Replace(text, m => string.Join(" and ", m.Value.Split(" and ").Select(nameOf)));
}
