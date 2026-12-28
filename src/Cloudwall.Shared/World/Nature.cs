using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>How much there is on an island where nobody ever built: from a meadow with one chest and nothing else to a place where everything grows at once.</summary>
public enum Fullness : byte { Bare, Sparse, Usual, Rich, Teeming }

/// <summary>What the crown of a tree is like. Within each, <see cref="TreeSort"/> varies nearly everything.</summary>
public enum TreeForm : byte { Round, Umbrella, Clouds, Column, Cone, Palm, Weeping, Tiers, Twigs, Mushroom, Crystal }

/// <summary>How the trees stand.</summary>
public enum Spread : byte
{
    None,
    Even,
    /// <summary>In a few groups, each of one kind.</summary>
    Groves,
    /// <summary>Around an open middle.</summary>
    Ring,
    /// <summary>In lines, as if someone had planted them.</summary>
    Rows,
    /// <summary>A single one, larger than any on land.</summary>
    Giant,
}

/// <summary>Which animals live there.</summary>
public enum WildLife : byte { None, Few, Herds, Hunters, Both }

/// <summary>What drifts through the air.</summary>
public enum Drift : byte { None, Petals, Seeds, Leaves, Motes }

/// <summary>One kind of tree that grows on one island and nowhere else.</summary>
/// <param name="Wide">How wide its crown is, in meters from the stem, for a tree of the usual size.</param>
/// <param name="High">How tall the crown is.</param>
/// <param name="Rise">How far the middle of the crown is above the part of the stem that people bump into.</param>
/// <param name="Full">How thick its leaves are, from 0.6 to 1.4.</param>
/// <param name="Leaf">The color of its leaves.</param>
/// <param name="Dyed">How much of the picture's own green is lost: 0 for plain leaves, 1 for any other color.</param>
/// <param name="Glow">Whether it shines a little by itself.</param>
public sealed record TreeSort(TreeForm Form, float Wide, float High, float Rise, float Full, Vector3 Leaf, float Dyed, Vector3 Bark, bool Glow, uint Seed);

/// <summary>Something small that grows between the grass.</summary>
/// <param name="What">Which picture: 1 flowers, 2 ferns, 3 heather, 4 dry stalks, 5 sedge, 6 broad leaves.</param>
public readonly record struct Undergrowth(byte What, float Size, float Share);

/// <summary>
/// All that an island without buildings is about, drawn from its seed. Each part is drawn on its own, so that any ground can have any
/// trees, colors, animals and air: that is where the endless kinds of land come from.
/// </summary>
public sealed class Nature
{
    public Fullness Full { get; }
    /// <summary>The region it is most like. That decides its climate, its weather and what could live there.</summary>
    public Biome Ground { get; }
    /// <summary>What lies between that in large patches, if anything.</summary>
    public Biome? Among { get; }
    public IslandStyle Style { get; }
    /// <summary>How high its hills are, as a part of the usual.</summary>
    public float Relief { get; }
    /// <summary>The color of its grass, as light. <see cref="Shade"/> says it in a word.</summary>
    public Vector3 Grass { get; }
    /// <summary>Whether no grass on land has such a color.</summary>
    public bool Strange { get; }
    public string Shade { get; }
    /// <summary>How thickly the grass grows, how tall it is, and which part of it is straw.</summary>
    public (float Grows, float Tall, float Dry) Blades { get; }
    /// <summary>The color that the bare ground takes on, and how much.</summary>
    public Vector4 Soil { get; }
    public Vector3 Rock { get; }
    public Spread Spread { get; }
    public IReadOnlyList<TreeSort> Trees { get; }
    /// <summary>How many trees and boulders there are on an island of 70 m.</summary>
    public (int Trees, int Rocks) Many { get; }
    /// <summary>How much grows between the grass, and what.</summary>
    public (float Grows, IReadOnlyList<Undergrowth> Kinds) Below { get; }
    public Vector3 Petals { get; }
    public WildLife Life { get; }
    /// <summary>What can be picked there wherever one looks.</summary>
    public PropKind? Plenty { get; }
    public Drift Drift { get; }
    public int Chests { get; }

    private static readonly string[] Hues = ["crimson", "orange", "golden", "lime", "green", "emerald", "turquoise", "azure", "deep blue", "violet", "purple", "pink"];

    /// <summary>Grass as it is on land: the color of each region, as light.</summary>
    private static Vector3 Usual(Biome ground) => ground switch
    {
        Biome.Forest => new(0.060f, 0.125f, 0.030f), Biome.Highlands => new(0.110f, 0.160f, 0.040f), Biome.Mountains => new(0.080f, 0.150f, 0.050f), Biome.Canyon => new(0.130f, 0.150f, 0.035f),
        Biome.Swamp => new(0.075f, 0.115f, 0.026f), Biome.Jungle => new(0.060f, 0.170f, 0.028f), Biome.Volcanic => new(0.085f, 0.075f, 0.035f), _ => new(0.085f, 0.165f, 0.029f),
    };

    /// <summary>A color from its place on the wheel, as light.</summary>
    private static Vector3 Light(float hue, float strong, float bright) => Towns.Style.Hue(hue - MathF.Floor(hue), strong, 1f) is var c ? new Vector3(c.X * c.X, c.Y * c.Y, c.Z * c.Z) * bright : default;

    private static T Pick<T>(ref Dice dice, params (T What, int Share)[] from)
    {
        int roll = dice.Next(from.Sum(f => f.Share));
        foreach (var (what, share) in from)
            if ((roll -= share) < 0)
                return what;
        return from[0].What;
    }

    public static Fullness FullnessOf(uint seed) => new Dice(seed ^ 0xBA2E15u) is var dice ? Pick(ref dice, (Fullness.Bare, 16), (Fullness.Sparse, 20), (Fullness.Usual, 26), (Fullness.Rich, 22), (Fullness.Teeming, 16)) : default;

    /// <param name="snowed">Whether snow falls there all the time, so that it lies on everything.</param>
    public Nature(uint seed, bool snowed = false)
    {
        Full = FullnessOf(seed);
        var dice = new Dice(seed ^ 0x2A7112Eu);
        bool bare = Full == Fullness.Bare;
        // Where there is nothing else, there should at least be ground that is good to walk on.
        Ground = bare ? Pick(ref dice, (Biome.Meadow, 6), (Biome.Highlands, 2), (Biome.Canyon, 1), (Biome.Mountains, 1)) : (Biome)(1 + dice.Next(8));
        var other = (Biome)(1 + dice.Next(8));
        bool patched = dice.Next(100) < Full switch { Fullness.Teeming => 85, Fullness.Rich => 50, Fullness.Usual => 20, _ => 0 };
        if (snowed)
            (Ground, patched) = (Biome.Mountains, false);
        Among = patched && other != Ground ? other : null;
        Style = bare ? Pick(ref dice, (IslandStyle.Level, 4), (IslandStyle.Rolling, 3), (IslandStyle.Dunes, 1), (IslandStyle.Bowl, 1), (IslandStyle.Peak, 1)) : (IslandStyle)dice.Next(Enum.GetValues<IslandStyle>().Length);
        Relief = bare ? dice.Between(0.4f, 0.9f) : dice.Between(0.65f, 1.15f);

        // --- Colors
        float hue = dice.Between(0f, 1f);
        Strange = dice.Next(100) < 55 && !snowed;
        var usual = Usual(Ground);
        Grass = Strange ? Light(hue, dice.Between(0.72f, 0.95f), dice.Between(0.17f, 0.26f)) + new Vector3(0.012f) : usual * new Vector3(dice.Between(0.75f, 1.45f), dice.Between(0.85f, 1.2f), dice.Between(0.7f, 1.6f));
        Shade = Strange ? Hues[(int)(hue * 12f + 0.5f) % 12] : "";
        float thick = Ground switch { Biome.Canyon => 0.1f, Biome.Volcanic => 0.06f, Biome.Mountains => 0.5f, Biome.Swamp or Biome.Forest => 0.65f, _ => 0.95f };
        // Even a desert or ash can be a sea of grass.
        if (Ground is Biome.Canyon or Biome.Volcanic && dice.Next(3) == 0 || bare)
            thick = 1f;
        Blades = (Math.Clamp(thick * dice.Between(0.85f, 1.1f), 0f, 1f), dice.Next(4) == 0 ? dice.Between(0.6f, 0.95f) : dice.Between(0.22f, 0.55f), dice.Next(3) == 0 ? dice.Between(0.2f, 0.7f) : dice.Between(0f, 0.12f));
        float earth = Strange && dice.Next(3) != 0 ? hue + dice.Between(-0.15f, 0.15f) : dice.Between(0f, 1f);
        Soil = new Vector4(Light(earth, dice.Between(0.35f, 0.75f), 1f), Strange || dice.Next(3) == 0 ? dice.Between(0.45f, 0.85f) : 0f);
        // Seen from far away, ground under thick grass has to have its color.
        if (Strange && Blades.Grows > 0.45f)
            Soil = new Vector4(Grass / MathF.Max(Grass.X, MathF.Max(Grass.Y, Grass.Z)), 0.85f);
        Rock = dice.Next(3) == 0 ? Vector3.One * 0.6f + Light(dice.Between(0f, 1f), 0.6f, 0.9f) : Ground switch { Biome.Canyon => new(1.8f, 0.95f, 0.6f), Biome.Volcanic => new(0.4f, 0.38f, 0.4f), _ => new(1.05f, 1f, 0.95f) };

        // --- Trees
        Spread = Full switch
        {
            Fullness.Bare => Spread.None,
            Fullness.Sparse => Pick(ref dice, (Spread.None, 3), (Spread.Even, 3), (Spread.Giant, 4), (Spread.Groves, 1)),
            _ => Pick(ref dice, (Spread.Even, 7), (Spread.Groves, 6), (Spread.Ring, 3), (Spread.Rows, 2), (Spread.Giant, 2), (Spread.None, Full == Fullness.Usual ? 2 : 0)),
        };
        int sorts = Spread is Spread.None ? 0 : Full switch { Fullness.Teeming => 3 + dice.Next(3), Fullness.Rich => 2 + dice.Next(2), Fullness.Usual => 1 + dice.Next(2), _ => 1 };
        // Either all leaves are of about one color, or each kind has its own.
        float leaves = dice.Between(0f, 1f);
        bool bright = dice.Next(100) < (Strange ? 75 : 45), alike = dice.Next(2) == 0;
        var trees = new TreeSort[sorts];
        for (int i = 0; i < sorts; i++)
            trees[i] = Draw(ref dice, alike ? leaves + dice.Between(-0.05f, 0.05f) : dice.Between(0f, 1f), bright);
        Trees = trees;
        int stand = Spread == Spread.None ? 0 : Full switch { Fullness.Sparse => 3 + dice.Next(5), Fullness.Usual => 14 + dice.Next(14), Fullness.Rich => 26 + dice.Next(16), _ => 40 + dice.Next(18) };
        int stones = bare ? 0 : Pick(ref dice, (0, 2), (4, 4), (9, 3), (22, 1));
        Many = (stand, stones);

        // --- What is small
        var kinds = new List<Undergrowth>();
        int below = bare ? (dice.Next(3) == 0 ? 1 : 0) : Full switch { Fullness.Sparse => dice.Next(2), Fullness.Usual => 1 + dice.Next(2), _ => 2 + dice.Next(2) };
        for (int i = 0; i < below; i++)
        {
            byte what = (byte)(i == 0 && dice.Next(2) == 0 ? 1 : 1 + dice.Next(6));
            // Flowers only look right among grass.
            if (what == 1 && (Ground == Biome.Mountains || Blades.Grows < 0.5f))
                what = 3;
            kinds.Add(new Undergrowth(what, dice.Between(0.7f, Full >= Fullness.Rich ? 1.7f : 1.2f), dice.Between(0.4f, 1f)));
        }
        float all = MathF.Max(0.01f, kinds.Sum(k => k.Share));
        Below = (below == 0 ? 0f : Full switch { Fullness.Bare => 0.5f, Fullness.Sparse => 0.6f, Fullness.Usual => 0.9f, _ => 1f } * dice.Between(0.7f, 1f), [.. kinds.Select(k => k with { Share = k.Share / all })]);
        Petals = Light(dice.Between(0f, 1f), dice.Between(0.5f, 0.9f), 1f);

        // --- What lives and lies there
        Life = Full switch
        {
            Fullness.Bare => WildLife.None,
            Fullness.Sparse => Pick(ref dice, (WildLife.None, 2), (WildLife.Few, 3), (WildLife.Herds, 1), (WildLife.Hunters, 2)),
            Fullness.Teeming => Pick(ref dice, (WildLife.Herds, 2), (WildLife.Hunters, 2), (WildLife.Both, 4)),
            _ => Pick(ref dice, (WildLife.None, 1), (WildLife.Few, 3), (WildLife.Herds, 3), (WildLife.Hunters, 4), (WildLife.Both, 1)),
        };
        PropKind[] picked = [PropKind.Berries, PropKind.Mushroom, PropKind.Root, PropKind.Herb, PropKind.Grain, PropKind.Reed, PropKind.Fruit];
        Plenty = dice.Next(100) < Full switch { Fullness.Bare => 0, Fullness.Sparse => 25, Fullness.Usual => 50, _ => 80 } ? picked[dice.Next(picked.Length)] : null;
        Drift = bare ? Pick(ref dice, (Drift.None, 3), (Drift.Seeds, 1)) : Pick(ref dice, (Drift.None, 4), (sorts > 0 ? Drift.Petals : Drift.Seeds, 2), (Drift.Seeds, 2), (sorts > 0 ? Drift.Leaves : Drift.None, 2), (Drift.Motes, 3));
        Chests = Full switch { Fullness.Bare => 1, Fullness.Sparse => dice.Next(2), Fullness.Usual => dice.Next(2), Fullness.Rich => 1 + dice.Next(2), _ => 1 + dice.Next(3) };
    }

    private static TreeSort Draw(ref Dice dice, float hue, bool bright)
    {
        var form = Pick(ref dice, (TreeForm.Round, 5), (TreeForm.Umbrella, 4), (TreeForm.Clouds, 4), (TreeForm.Column, 3), (TreeForm.Cone, 4), (TreeForm.Palm, 3), (TreeForm.Weeping, 3), (TreeForm.Tiers, 4), (TreeForm.Twigs, 2), (TreeForm.Mushroom, 4), (TreeForm.Crystal, 2));
        var (wide, high, rise) = form switch
        {
            TreeForm.Round => (dice.Between(1.7f, 2.7f), dice.Between(1.1f, 2.2f), dice.Between(0.9f, 1.8f)),
            TreeForm.Umbrella => (dice.Between(2.6f, 4.2f), dice.Between(0.4f, 0.8f), dice.Between(1f, 2.6f)),
            TreeForm.Clouds => (dice.Between(1.5f, 2.6f), dice.Between(0.5f, 1f), dice.Between(1f, 3f)),
            TreeForm.Column => (dice.Between(0.7f, 1.2f), dice.Between(2.6f, 4.4f), dice.Between(1.6f, 2.6f)),
            TreeForm.Cone => (dice.Between(1.6f, 3.2f), dice.Between(5f, 9f), 0f),
            TreeForm.Palm => (dice.Between(2.3f, 4f), dice.Between(0.4f, 1.1f), dice.Between(1f, 4f)),
            TreeForm.Weeping => (dice.Between(1.8f, 2.9f), dice.Between(2.8f, 4.2f), dice.Between(1.8f, 3f)),
            TreeForm.Tiers => (dice.Between(1.8f, 3.2f), dice.Between(3f, 5.5f), dice.Between(0f, 0.8f)),
            TreeForm.Twigs => (dice.Between(1.8f, 3f), dice.Between(2f, 3.4f), 0f),
            TreeForm.Mushroom => (dice.Between(1.8f, 3.8f), dice.Between(0.7f, 2.2f), dice.Between(0f, 1.6f)),
            _ => (dice.Between(0.9f, 1.8f), dice.Between(3f, 5.5f), 0f),
        };
        bool made = form is TreeForm.Mushroom or TreeForm.Crystal;
        // Plain leaves are a little different on every island too.
        var plain = new Vector3(dice.Between(0.8f, 1.4f), dice.Between(0.9f, 1.15f), dice.Between(0.6f, 1.1f));
        var bark = dice.Next(3) switch { 0 => new Vector3(1.9f, 1.85f, 1.75f), 1 => new Vector3(0.75f, 0.65f, 0.6f), _ => new Vector3(1.5f, 1.25f, 1.05f) } * dice.Between(0.85f, 1.15f);
        bool dyed = bright || made;
        return new TreeSort(form, wide, high, rise, dice.Between(0.7f, 1.3f), dyed ? Light(hue, dice.Between(0.55f, 0.9f), 1f) : plain, dyed ? 1f : 0f, bark, form == TreeForm.Crystal || made && dice.Next(2) == 0, dice.Roll());
    }

    // --- In words -------------------------------------------------------------------------------

    private static string TreesNamed(TreeForm form) => form switch
    {
        TreeForm.Round => "round trees", TreeForm.Umbrella => "umbrella trees", TreeForm.Clouds => "cloud trees", TreeForm.Column => "slender trees", TreeForm.Cone => "firs", TreeForm.Palm => "palms",
        TreeForm.Weeping => "weeping trees", TreeForm.Tiers => "stacked trees", TreeForm.Twigs => "bare trees", TreeForm.Mushroom => "giant mushrooms", _ => "crystal trees",
    };

    private static string GroundNamed(Biome ground) => ground switch
    {
        Biome.Forest => "woodland", Biome.Highlands => "heath", Biome.Mountains => "snowfield", Biome.Canyon => "desert", Biome.Swamp => "marsh", Biome.Jungle => "jungle", Biome.Volcanic => "ash land", _ => "meadow",
    };

    /// <summary>What someone would say about it who just arrived.</summary>
    public string About
    {
        get
        {
            string how = Shade.Length > 0 ? Shade : Full switch { Fullness.Bare or Fullness.Sparse => "quiet", Fullness.Teeming => "teeming", _ => "wild" };
            // Nobody would call it a wood without any trees.
            string what = GroundNamed(Ground is Biome.Forest or Biome.Jungle && Trees.Count == 0 ? Biome.Meadow : Ground);
            string first = $"{("aeiou".Contains(how[0]) ? "An" : "A")} {how} {what}";
            if (Full == Fullness.Bare)
                return $"{first} with a single chest.";
            if (Among is { } other)
                first += $" and {GroundNamed(other)}";
            if (Spread == Spread.Giant)
                first += " around one giant " + Trees[0].Form switch { TreeForm.Mushroom => "mushroom", TreeForm.Crystal => "crystal", TreeForm.Palm => "palm", TreeForm.Cone => "fir", _ => "tree" };
            else if (Trees.Count > 0)
                first += $" with {string.Join(" and ", Trees.Select(t => TreesNamed(t.Form)).Distinct().Take(2))}";
            string life = Life switch { WildLife.None => " Nothing stirs.", WildLife.Herds => " Herds graze there.", WildLife.Hunters => " Something hunts there.", WildLife.Both => " Herds graze there, and something hunts them.", _ => "" };
            string plenty = Plenty switch
            {
                PropKind.Berries => " Berries grow everywhere.", PropKind.Mushroom => " Mushrooms grow everywhere.", PropKind.Root => " Roots grow everywhere.", PropKind.Herb => " Herbs grow everywhere.",
                PropKind.Grain => " Wild grain grows everywhere.", PropKind.Reed => " Reeds grow everywhere.", PropKind.Fruit => " Fruit grows everywhere.", _ => "",
            };
            return $"{first}.{life}{plenty}";
        }
    }
}
