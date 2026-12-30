using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Which color an animal has. There are only such as its kind, or the closest there is to it, has in nature, the common ones more often than the rare ones.
/// Horses have more to them, see <see cref="HorseCoat"/>.
/// </summary>
public sealed class BeastCoat
{
    /// <summary>What each of these looks like is written in hide.gdshader.</summary>
    private enum Mark { None, Patches, Spots, Stripes, Grizzled, Belt, Tipped, Barred, Cross, Lines }

    /// <param name="Share">How often there is one like that.</param>
    /// <param name="Dark">Its darkest parts, such as its back or its feet, then most of it, then its belly</param>
    /// <param name="Second">Its spots, its mane, its spines or its tail feathers. Without that they look like the rest of it.</param>
    /// <param name="Often">How often the pattern comes back, or where it is.</param>
    /// <param name="Own">How much is left of how its kind was painted first.</param>
    private sealed record Kind(string Name, int Share, string Dark, string Mid, string Light, string? Second = null, Mark Mark = Mark.None, string Patch = "d8d0c4", float Much = 1f, float Often = 6f, float Own = 0f, float Vivid = 0.8f);

    private static readonly Dictionary<CreatureKind, Kind[]> Kinds = new()
    {
        [CreatureKind.Wolf] =
        [
            new("grey", 6, "3a393c", "77736e", "c4bbae", Own: 0.6f),
            new("tawny", 4, "46382e", "8f7658", "cdb898"),
            new("red", 3, "4a2f24", "96603c", "cfae88"),
            new("brown", 3, "2f2621", "68523f", "a8927a"),
            new("black", 3, "161517", "2a282a", "4a4644", Mark: Mark.Grizzled, Patch: "77726d", Much: 0.35f, Often: 30f),
            new("cream", 2, "9c8a70", "c8b698", "e6dcc8"),
            new("white", 2, "bcb6ac", "dcd8d0", "f0ede6"),
            new("dark saddle", 3, "57504a", "8d8070", "c8b9a2", Mark: Mark.Tipped, Patch: "2a2829", Much: 0.85f, Often: 8f),
        ],
        [CreatureKind.Rabbit] =
        [
            new("sandy", 5, "4a3524", "a87a48", "ece2d0", Own: 0.6f),
            new("agouti", 6, "3a2e26", "7c6650", "d8ccb8", Mark: Mark.Grizzled, Patch: "2e2620", Much: 0.4f, Often: 40f),
            new("chestnut", 3, "3c2418", "7e4a2c", "d6b898"),
            new("grey", 4, "3c3b3e", "78777a", "d2cec8"),
            new("blue", 2, "35383f", "5c626c", "8f949c"),
            new("black", 3, "151416", "262426", "3c3836"),
            new("winter white", 2, "c4bcb2", "e4e0d8", "f4f2ec"),
            new("black and white", 2, "1c1a1c", "2a282a", "dcd6cc", Mark: Mark.Belt, Patch: "ece8e0", Much: 0.13f, Often: 0.60f),
            new("spotted", 2, "7a4c2c", "8c5a34", "e8e0d2", Mark: Mark.Patches, Patch: "ece8e0", Much: 0.55f, Often: 5f),
        ],
        [CreatureKind.Boar] =
        [
            new("black", 5, "1a191b", "39373a", "605c5a", "6a4a30", Own: 0.6f),
            new("brown", 5, "2a1f19", "57402f", "8a7058", "3a281e"),
            new("grizzled", 4, "2c2a2a", "565250", "8c857c", "2a2624", Mark.Grizzled, "a89e90", 0.5f, 34f),
            new("red", 3, "40241a", "73422c", "a87654", "5c301e"),
            new("blond", 2, "7a6248", "b0946c", "d8c4a0", "8c6c48"),
            new("belted", 2, "1c1a1c", "302d2f", "565250", "242123", Mark.Belt, "d8ccc0", 0.055f, 0.64f),
            new("spotted", 3, "a08c7c", "c4ae9c", "dccabc", "4a3a30", Mark.Patches, "2a2627", 0.48f, 5f),
            new("grey", 2, "3c3c40", "6c6b6e", "9c9894", "4c4a4c"),
        ],
        [CreatureKind.Bear] =
        [
            new("brown", 6, "2a1a12", "5a3a24", "b89468", Own: 0.6f),
            new("black", 5, "121113", "232022", "a07c54"),
            new("cinnamon", 3, "4e2a1a", "7c4a30", "c09a72"),
            new("blond", 2, "7c5c38", "b08c5c", "dcc8a0"),
            new("grizzly", 4, "2c1e16", "5c4230", "a88c6c", Mark: Mark.Tipped, Patch: "b8a284", Much: 0.75f, Often: 9f),
            new("blue glacier", 2, "2c2f36", "545a64", "a4a4a4", Mark: Mark.Tipped, Patch: "9aa0a8", Much: 0.5f, Often: 9f),
            new("chocolate", 3, "20130e", "3e271b", "8c6848"),
            new("spirit", 1, "c0aa88", "dfd2b8", "f0e8d6"),
        ],
        [CreatureKind.Cat] =
        [
            new("leopard", 6, "6c4420", "bc8440", "e8e0d0", "1c1614", Own: 0.5f),
            new("pale leopard", 3, "8a6c44", "cdaa74", "efe8da", "2a211c"),
            new("red leopard", 2, "6a3418", "a85c2c", "dcc4a4", "2a1812"),
            new("black panther", 3, "0e0d10", "1c1a1e", "2a272b", "0a090b"),
            new("snow leopard", 2, "7c7c80", "aeacaa", "e8e6e0", "35343a"),
            new("puma", 4, "7c583a", "b08860", "e2d2b8"),
            new("grey puma", 2, "6c625a", "978a7c", "d6ccbe"),
            new("tiger", 2, "8c4818", "c4702c", "f0e8da", null, Mark.Stripes, "17120f", 1f, 84f),
            new("white tiger", 1, "c0b8ac", "dcd8d0", "f2f0ea", null, Mark.Stripes, "2c2826", 0.9f, 84f),
        ],
        [CreatureKind.Mule] =
        [
            new("brown", 5, "40302a", "7a5a40", "c8b090", Own: 0.6f),
            new("bay", 4, "1f1917", "74432a", "b08058"),
            new("sorrel", 3, "5a2c1a", "98582f", "d0a478"),
            new("black", 4, "161416", "2a2628", "8c7860"),
            new("grey", 4, "4c4a4c", "8a8884", "d2ccc2", Mark: Mark.Cross, Patch: "2e2a2a", Much: 0.9f, Often: 0.66f),
            new("dun", 3, "3a2c22", "a88a64", "dcc8a4", Mark: Mark.Cross, Patch: "3c2a20", Much: 0.95f, Often: 0.66f),
            new("white", 2, "9c948c", "d0cac0", "ece8e0"),
            new("spotted", 2, "4a3226", "7c5238", "d8c8b0", Mark: Mark.Patches, Patch: "e4ddd0", Much: 0.52f, Often: 4.5f),
        ],
        [CreatureKind.Lizard] =
        [
            new("salamander", 4, "0c0c10", "17171c", "2c2a30", "b83a20", Own: 0.5f),
            new("fire salamander", 3, "0c0b0c", "18161a", "2c282a", "c89824", Mark.Patches, "d0a02c", 0.36f, 8f),
            new("monitor", 4, "2a2620", "5a5040", "8c7e64", "a08c60", Mark.Spots, "b8a474", 0.8f, 22f),
            new("dragon of Komodo", 4, "35302c", "655c52", "8f8272", "7c6a56"),
            new("iguana", 4, "2e4222", "5c7a38", "94a45c", "a8743a", Mark.Barred, "38482a", 0.55f, 46f),
            new("sea iguana", 2, "1e1e20", "38383a", "545250", "8c4438", Mark.Patches, "5c7c6c", 0.36f, 6f),
            new("desert", 3, "6c5034", "a5824f", "d2b886", "7a4428", Mark.Barred, "6c4a2e", 0.6f, 40f),
            new("blue-tongued", 2, "4a4640", "8c8272", "b8ac98", "48403a", Mark.Barred, "3c3630", 0.7f, 34f),
        ],
        [CreatureKind.Scorpion] =
        [
            new("red", 3, "2a1410", "8c3c22", "b87848", Own: 0.45f),
            new("emperor", 5, "0a0b0e", "1c2028", "3c444c"),
            new("yellow", 4, "6c5428", "b8964c", "dcc684"),
            new("bark", 4, "4c3826", "8c6c48", "bca070"),
            new("brown", 4, "1e1512", "4c3424", "7c5a3c"),
            new("olive", 2, "22241a", "4c5034", "7a7c54"),
            new("blue-black", 2, "0c121c", "223244", "46607a"),
        ],
        [CreatureKind.Crawler] =
        [
            new("cobalt", 2, "17161c", "2c4860", "6c94ac", "c8c8b4", Own: 0.6f),
            new("black", 4, "0e0d0f", "1f1c1e", "3c3638", "b03024"),
            new("wolf spider", 5, "2c2620", "645644", "a08f74", "d0c4a4"),
            new("brown", 4, "20150f", "50341f", "8c6640", "b89868"),
            new("red-kneed", 3, "161213", "2c2423", "c0602c", "c8a47c"),
            new("rose", 2, "35282a", "6e5450", "b08c80", "c8a898"),
            new("golden", 2, "4a3010", "a07428", "d8b858", "2c2018"),
            new("pale", 2, "7c6c58", "b0a084", "dcd2b8", "6c5a44"),
        ],
        [CreatureKind.Toad] =
        [
            new("green", 5, "35401e", "5e6a30", "d0c08c", Own: 0.6f),
            new("brown", 5, "3a2a1e", "6c4e34", "cbb490"),
            new("grey", 3, "3c3b38", "6e6a62", "c6beac"),
            new("red", 3, "57261a", "94482c", "dcac7c"),
            new("golden", 1, "9c6c14", "cc9a28", "e8cc6c"),
            new("natterjack", 3, "3c4020", "707040", "d4c89c", Mark: Mark.Lines, Patch: "d0c050", Much: 0.95f, Often: 0f),
            new("spotted", 3, "4a5a34", "7c8a50", "dcd4b0", Mark: Mark.Spots, Patch: "2c2c1c", Much: 0.9f, Often: 9f),
            new("bright green", 2, "3c6a1c", "6c9c30", "e0dca8"),
            new("blue tree frog", 3, "1450b0", "1f86e0", "9fd8f0", Vivid: 1.15f),
            new("blue poison dart frog", 3, "0e48b4", "1a74e4", "3c9cf0", Mark: Mark.Spots, Patch: "0c1024", Much: 1f, Often: 11f, Vivid: 1.2f),
            new("dark with yellow", 1, "121214", "1e1d20", "3a3836", Mark: Mark.Patches, Patch: "d4b030", Much: 0.42f, Often: 6f),
        ],
        [CreatureKind.Fowl] =
        [
            new("red", 5, "4a2010", "a05424", "d0905c", "17333c", Own: 0.6f),
            new("white", 4, "c4bcb0", "e2ddd2", "f4f1ea", "e8e4da"),
            new("black", 3, "101214", "1e2022", "34383a", "10201e"),
            new("buff", 4, "8a5424", "c08840", "e0b878", "6c4420"),
            new("brown", 4, "2e1c12", "684226", "a07850", "2a1c16"),
            new("barred", 3, "242428", "3a3a3e", "58585a", "2c2c30", Mark.Barred, "c8c6c0", 0.85f, 95f),
            new("grey", 2, "3e434c", "6c727c", "a0a4a8", "3a404a"),
            new("speckled", 3, "3a1c12", "74381f", "a05c38", "1c2422", Mark.Spots, "e8e0d2", 0.9f, 30f),
            new("silver", 2, "2a2a2c", "b8b4ac", "e6e2da", "181c1c"),
        ],
    };

    /// <summary>What everything has that there is only one of, such as someone who has turned into it</summary>
    public const uint Usual = 0;

    public string Name { get; private set; } = "";
    private Color _dark, _mid, _light, _second, _patch;
    private Vector4 _marks;
    private float _own, _vivid;

    /// <summary>How many kinds of coat there are.</summary>
    public static int CountOf(CreatureKind kind) => Kinds.TryGetValue(kind, out var all) ? all.Length : 0;

    /// <summary>The same for everyone who sees this animal</summary>
    public static BeastCoat Of(CreatureKind kind, uint number)
    {
        var all = Kinds[kind];
        if (number == Usual)
            return Make(all[0], number);
        var dice = new Dice(number * 7919 + (uint)kind * 104729 + 13);
        int left = dice.Next(all.Sum(k => k.Share));
        return Make(all.First(k => (left -= k.Share) < 0), number);
    }

    /// <summary>One that looks like this, for pictures of all of them</summary>
    public static BeastCoat Sort(CreatureKind kind, int sort, uint number) => Make(Kinds[kind][sort % Kinds[kind].Length], number);

    private static BeastCoat Make(Kind k, uint number)
    {
        var dice = new Dice(number * 6271 + 5);
        float Any(float from, float to) => dice.Between(from, to);
        // No two are quite alike. Some are lighter, some a little warmer.
        float light = number == Usual ? 1f : Any(0.88f, 1.12f), warm = number == Usual ? 0f : Any(-0.04f, 0.04f);
        Color Like(string hex, float apart = 1f) => new Color(hex) is var c ? new Color(Mathf.Clamp(c.R * light * apart * (1f + warm), 0f, 1f), Mathf.Clamp(c.G * light * apart, 0f, 1f), Mathf.Clamp(c.B * light * apart * (1f - warm), 0f, 1f)) : default;
        return new BeastCoat
        {
            Name = k.Name, _dark = Like(k.Dark, Any(0.94f, 1.06f)), _mid = Like(k.Mid), _light = Like(k.Light, Any(0.95f, 1.04f)), _second = k.Second is { } s ? Like(s) : default, _patch = Like(k.Patch),
            _marks = new((float)k.Mark, k.Mark is Mark.Patches ? k.Much + Any(-0.06f, 0.06f) : k.Much, k.Mark is Mark.Patches or Mark.Spots or Mark.Stripes ? k.Often * Any(0.9f, 1.12f) : k.Often, Any(0f, 90f)), _vivid = k.Vivid, _own = k.Own * (number == Usual ? 1f : Any(0.4f, 1f)),
        };
    }

    public void Put(Puppet body)
    {
        body.Shade("dark", _dark);
        body.Shade("mid", _mid);
        body.Shade("pale", _light);
        body.Shade("second", _second);
        body.Shade("patch", _patch);
        body.Shade("marks", _marks);
        body.Shade("own", _own);
        body.Shade("vivid", _vivid);
    }
}
