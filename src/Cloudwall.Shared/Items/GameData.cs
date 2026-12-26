using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Cloudwall.Shared.Items;

/// <param name="Index">Its place in the list. Used on the network, but never in saves.</param>
/// <param name="Id">Never changes. Used in saves.</param>
/// <param name="Uses">How often it can be used before it breaks. 0 if it doesn't wear out.</param>
/// <param name="Color">0xRRGGBB, until there are real pictures.</param>
public sealed record ItemKind(ushort Index, string Id, string Name, int Grams, int Stack, int Uses, uint Color);

/// <param name="SlowestPercent">How much slower a player is when carrying the most they can.</param>
public sealed record PackRules(int Slots, int ComfortGrams, int MaxGrams, int SlowestPercent);

/// <summary>Items and rules from the files in game/data. The server reads them and sends them to everyone who joins.</summary>
public sealed partial class GameData
{
    public const int MaxStack = 999, MaxSlots = 64, MaxItems = 4096;
    /// <summary>Limit for each file, so a hostile server can't send something enormous.</summary>
    public const int MaxText = 256 * 1024;

    private readonly Dictionary<string, ItemKind> _byId = [];

    public IReadOnlyList<ItemKind> Items { get; }
    public PackRules Pack { get; }
    public int DropMinutes { get; }
    /// <summary>The files as written, for sending on.</summary>
    public string ItemsText { get; }
    public string RulesText { get; }

    private sealed record ItemLine(
        [property: JsonRequired] string Id, [property: JsonRequired] string Name, [property: JsonRequired] decimal Kg,
        int Stack = 1, int Uses = 0, string Color = "ffffff");
    private sealed record PackLine(
        [property: JsonRequired] int Slots, [property: JsonRequired] decimal ComfortKg,
        [property: JsonRequired] decimal MaxKg, [property: JsonRequired] int SlowestPercent);
    private sealed record RulesFile([property: JsonRequired] PackLine Pack, [property: JsonRequired] int DropMinutes);

    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // A misspelled setting must not be ignored silently.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>No items at all, with ordinary rules. Must come after <see cref="Format"/>, which it needs.</summary>
    public static GameData Empty { get; } = Parse("[]",
        """{ "pack": { "slots": 24, "comfortKg": 40, "maxKg": 60, "slowestPercent": 50 }, "dropMinutes": 60 }""");

    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}$")]
    private static partial Regex IdPattern();

    /// <summary>Throws <see cref="InvalidDataException"/> with a readable reason if anything is wrong.</summary>
    public static GameData Parse(string items, string rules)
    {
        try
        {
            return new GameData(items, rules);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"The game data can't be read: {e.Message}", e);
        }
    }

    private GameData(string items, string rules)
    {
        (ItemsText, RulesText) = (items, rules);
        var file = JsonSerializer.Deserialize<RulesFile>(rules, Format) ?? throw new InvalidDataException("The rules are empty.");
        if (file.Pack == null)
            throw new InvalidDataException("rules.json: pack is empty.");
        Pack = new PackRules(file.Pack.Slots, Grams(file.Pack.ComfortKg), Grams(file.Pack.MaxKg), file.Pack.SlowestPercent);
        DropMinutes = file.DropMinutes;
        Check(Pack.Slots is >= 1 and <= MaxSlots, $"rules.json: slots must be 1 to {MaxSlots}.");
        Check(Pack.ComfortGrams < Pack.MaxGrams, "rules.json: maxKg must be more than comfortKg.");
        Check(Pack.SlowestPercent is >= 0 and <= 90, "rules.json: slowestPercent must be 0 to 90.");
        Check(DropMinutes is >= 1 and <= 100_000, "rules.json: dropMinutes must be 1 to 100000.");

        var lines = JsonSerializer.Deserialize<ItemLine[]>(items, Format) ?? throw new InvalidDataException("The item list is empty.");
        Check(lines.Length <= MaxItems, $"items.json: there can be at most {MaxItems} items.");
        var kinds = new List<ItemKind>();
        foreach (var line in lines)
        {
            Check(line is { Id: not null, Name: not null, Color: not null }, "items.json: something is empty.");
            Check(IdPattern().IsMatch(line.Id), $"items.json: \"{line.Id}\" is not a usable id. Use small letters, numbers and _.");
            Check(line.Name.Length is >= 1 and <= 40, $"items.json: {line.Id} needs a name of up to 40 letters.");
            Check(line.Stack is >= 1 and <= MaxStack, $"items.json: the stack of {line.Id} must be 1 to {MaxStack}.");
            Check(line.Uses is >= 0 and <= ushort.MaxValue, $"items.json: the uses of {line.Id} must be 0 to {ushort.MaxValue}.");
            Check(line.Uses == 0 || line.Stack == 1, $"items.json: {line.Id} wears out, so its stack must be 1.");
            Check(uint.TryParse(line.Color, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint color) && line.Color.Length == 6,
                $"items.json: the color of {line.Id} must look like 8a6240.");
            var kind = new ItemKind((ushort)kinds.Count, line.Id, line.Name, Grams(line.Kg), line.Stack, line.Uses, color);
            Check(_byId.TryAdd(kind.Id, kind), $"items.json: {line.Id} is listed twice.");
            kinds.Add(kind);
        }
        Items = kinds;
    }

    /// <summary>Weights are whole grams, so adding and removing things can never leave a rounding error behind.</summary>
    private static int Grams(decimal kg)
    {
        Check(kg is >= 0 and <= 1000 && decimal.IsInteger(kg * 1000), "Weights must be 0 to 1000 kg, in whole grams.");
        return (int)(kg * 1000);
    }

    private static void Check([DoesNotReturnIf(false)] bool ok, string problem)
    {
        if (!ok)
            throw new InvalidDataException(problem);
    }

    public ItemKind? Find(string id) => _byId.GetValueOrDefault(id);
}
