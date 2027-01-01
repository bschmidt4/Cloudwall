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

    private const string Act = @"(?:(?:Right|Left) click|Click|Hold the click|Hold the left button|(?:Tab|Shift|Space|Ctrl|[A-Z])(?: and (?:Tab|Shift|Space|Ctrl|[A-Z]))?): ";

    /// <summary>Where an instruction begins: at the start of some words or after a sentence.</summary>
    [GeneratedRegex($"(?:^|(?<=[.!?] )){Act}")]
    private static partial Regex Instruction();

    [GeneratedRegex(@"^(?:buy|sell|hand over) (.+) for (\d.*)$")]
    private static partial Regex Price();

    /// <summary>How full an engine is, which nothing else shows.</summary>
    [GeneratedRegex(@"\((\d+%)\)")]
    private static partial Regex Measure();

    /// <summary>Sentences that only say what to do, or what can be seen anyway.</summary>
    [GeneratedRegex(@"^(?:Look at|Press|Click|Hold|Walk|Stand at|Take|Fly beside|Get close|Branches and planks keep|The fire (?:is out|burns for)|It can't hold more wood|Your bed\.|You can wake up here|You wake up here|An empty cart|A wild horse|It would eat|A young (?:pine|tree)|[^.]+, ripe in |(?:"".+"": )?\d+ of \d+ pieces)")]
    private static partial Regex Guide();

    /// <summary>What someone only has to know once they try.</summary>
    [GeneratedRegex("^(?:You need an? \\w+ in hand|Only an? )")]
    private static partial Regex Lack();

    [GeneratedRegex("(?<=[.!?]) (?=[A-Z])")]
    private static partial Regex Sentences();

    /// <summary>
    /// What a hint tells besides what keys do: that a chest is locked, what something costs or how long a fire still burns. Nobody is told on screen
    /// which key to press, as the sheet of keys does that.
    /// </summary>
    /// <param name="tries">Whether they are clicking. Only then are they told which tool is missing.</param>
    public static string Facts(string text, bool tries = false) => string.Join("\n", text.Split('\n').Where(l => tries || !Lack().IsMatch(l)).Select(line => string.Join("   ", line.Split("   ").Select(Fact).Where(f => f != ""))).Where(l => l != ""));

    private static string Fact(string part)
    {
        part = part.Trim();
        // What someone wrote on a note is theirs.
        if (part.StartsWith('“'))
            return part;
        var (said, does) = Instruction().Match(part) is { Success: true } at ? (part[..at.Index], part[(at.Index + at.Length)..]) : (part, "");
        var facts = Sentences().Split(said.Trim()).ToList();
        if (Price().Match(does) is { Success: true } price)
            facts.Add($"{char.ToUpperInvariant(price.Groups[1].Value[0])}{price.Groups[1].Value[1..]}, {price.Groups[2].Value}");
        else if (does != "")
        {
            var after = Sentences().Split(does);
            if (Measure().Match(after[0]) is { Success: true } measure)
                facts.Add(measure.Groups[1].Value);
            facts.AddRange(after.Skip(1).Select(Fact));
        }
        return string.Join(" ", facts.Where(f => f != "" && !Guide().IsMatch(f)));
    }

    /// <param name="nameOf">What the key is called now that had some name at first.</param>
    public static string Say(string text, Func<string, string> nameOf) => Names().Replace(text, m => string.Join(" and ", m.Value.Split(" and ").Select(nameOf)));
}
