using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>What stands on an island where nobody ever built. See <see cref="World.Nature"/>.</summary>
public sealed partial class IslandShape
{
    /// <summary>Which kind of tree each spot has.</summary>
    private readonly byte[] _sorts = new byte[256];

    /// <summary>What a tree here is like, or null if it is one of those that grow on land.</summary>
    public TreeSort? SortOf(in Prop p) => p.IsTree && Nature is { Trees.Count: > 0 } nature && Rooted.Count > 0 ? nature.Trees[_sorts[p.Index]] : null;

    /// <summary>Where a large bird would sit on something that stands here.</summary>
    public Vector3 PerchOf(in Prop p) => SortOf(p) is not { } sort ? p.Perch(Biome) : p.Position + new Vector3(0f, p.Scale * sort.Form switch
    {
        TreeForm.Cone or TreeForm.Crystal => MathF.Max(Prop.TrunkHeight, sort.High), TreeForm.Twigs => Prop.TrunkHeight,
        TreeForm.Tiers or TreeForm.Weeping or TreeForm.Palm => Prop.TrunkHeight + sort.Rise, _ => Prop.TrunkHeight + sort.Rise + sort.High * 0.85f,
    }, 0f);

    /// <summary>The rising wind, and a level place for each chest. If there is only one it is about in the middle.</summary>
    private IslandSite[] PlaceWild()
    {
        var sites = PlaceWind().ToList();
        for (int i = 0; i < Nature!.Chests; i++)
        {
            var dice = DiceFor(12, i);
            // A cave needs level ground all around it.
            bool hollow = i == 0 && Landform is Landform.Cave or Landform.Spores;
            for (int tries = 0; tries < 200; tries++)
            {
                float far = Radius * (Landform is Landform.Volcano or Landform.Shaft ? dice.Between(0.6f, 0.76f) : i == 0 ? dice.Between(0f, 0.25f) : dice.Between(0.3f, 0.72f));
                (float sin, float cos) = MathF.SinCos(dice.Between(0f, MathF.Tau));
                if (_shaped)
                    far = MathF.Min(far, EdgeAt(sin, cos) - 8f);
                Vector2 at = new(MathF.Round(sin * far * 4f) / 4f, MathF.Round(cos * far * 4f) / 4f);
                if (!sites.TrueForAll(s => Vector2.Distance(at, Flat(s.At)) > s.Radius + (hollow ? 7f : 1.5f) + 2f * SiteRoom + 2f) || _shaped && !OnLand(at, hollow ? 13f : 5f))
                    continue;
                sites.Add(new IslandSite(SiteKind.Chest, new Vector3(at.X, MathF.Round(Wild(at.X, at.Y) * 256f) / 256f, at.Y), hollow ? 7f : 1.5f));
                break;
            }
        }
        return [.. sites];
    }

    private Prop[] GrowWild(Nature nature)
    {
        float larger = Radius * Radius / (70f * 70f);
        var (trees, rocks) = nature.Many;
        (trees, rocks) = ((int)MathF.Ceiling(trees * larger), (int)(rocks * larger));
        if (nature.Spread == Spread.Giant)
            trees = Math.Min(trees, nature.Full >= Fullness.Rich ? 1 + trees / 2 : 1);
        if (Far)
            (trees, rocks) = (Math.Min(trees, 170), Math.Min(rocks, 70));
        else if (trees + rocks > Prop.FirstFind)
            (trees, rocks) = (Prop.FirstFind - Math.Min(rocks, 16), Math.Min(rocks, 16));
        var all = new List<Prop>();
        var plan = DiceFor(13, 0);
        var groves = Enumerable.Range(0, 2 + plan.Next(Far ? 7 : 4)).Select(_ => plan.InDisc(Radius * 0.68f)).ToArray();
        float turn = plan.Between(0f, MathF.PI), apart = Math.Clamp(Radius * 1.5f / MathF.Sqrt(Math.Max(1, trees)), 5.5f, 16f);
        for (int i = 0; i < trees + rocks; i++)
        {
            var dice = DiceFor(1, i);
            bool tree = i < trees, giant = tree && i == 0 && nature.Spread == Spread.Giant;
            int grove = i % groves.Length, sort = 0;
            if (tree)
                sort = giant ? 0 : nature.Spread == Spread.Groves ? grove % nature.Trees.Count : dice.Next(nature.Trees.Count);
            for (int tries = 0; tries < (giant ? 80 : 10); tries++)
            {
                Vector2 at;
                bool beside = false;
                if (!tree && _shaped)
                    at = Beside(ref dice, all, true, out beside);
                else if (!tree)
                    at = dice.InDisc(Radius * 0.88f);
                else if (giant)
                    at = dice.InDisc(Radius * (0.1f + tries * 0.006f));
                else if (nature.Spread == Spread.Groves)
                    at = groves[grove] + dice.InDisc(Radius * 0.2f);
                else if (nature.Spread == Spread.Ring && dice.Between(0f, MathF.Tau) is var angle && Radius * dice.Between(0.5f, 0.74f) is var far)
                    at = new Vector2(MathF.Cos(angle) * far, MathF.Sin(angle) * far);
                else if (nature.Spread == Spread.Rows)
                {
                    // Every second one is left out here and there, or it would look like a plantation.
                    int row = (int)(Radius * 0.85f / apart);
                    Vector2 spot = new Vector2(dice.Next(row * 2 + 1) - row, dice.Next(row * 2 + 1) - row) * apart;
                    at = new Vector2(spot.X * MathF.Cos(turn) - spot.Y * MathF.Sin(turn), spot.X * MathF.Sin(turn) + spot.Y * MathF.Cos(turn));
                }
                else
                    at = dice.InDisc(Radius * 0.88f);
                float room = tree ? MathF.Max(4f, nature.Trees[sort].Wide * 1.6f) : 4f;
                if (Stand(at, giant ? 2.4f : 1.6f, giant ? 2.2f : 4f) is not { } place || !Fertile(Flat(place), 0f) || all.Any(p => Vector2.Distance(Flat(p.Position), Flat(place)) < (beside && p.Kind == PropKind.Rock ? p.Radius + 0.7f : MathF.Max(room, p.Scale > 2f ? 9f : 0f))))
                    continue;
                float size = dice.Between(0f, beside ? 0.45f : 1f), yaw = dice.Between(0f, MathF.Tau);
                if (tree)
                {
                    var its = nature.Trees[sort];
                    // On some islands all of one kind are tall.
                    float scale = giant ? 2.3f + size * 0.5f : (Prop.SmallestTree + size * 0.6f) * (its.Seed % 3 == 0 ? 1.45f : 1f);
                    _sorts[(byte)i] = (byte)sort;
                    all.Add(new Prop(its.Form switch { TreeForm.Cone => PropKind.Pine, TreeForm.Twigs or TreeForm.Crystal => PropKind.DeadTree, _ => PropKind.Broadleaf }, place, scale, yaw, (byte)i));
                }
                else
                    all.Add(new Prop(PropKind.Rock, place, Prop.SmallestRock + size * size * 1.9f, yaw, (byte)i));
                break;
            }
        }
        return [.. all];
    }

    /// <summary>How likely something to pick up is in each square of 8 m.</summary>
    private float ChanceOf(WildPlant plant)
    {
        if (Nature is not { } nature)
            return plant.Grows.GetValueOrDefault(Biome);
        // Those only grow in poison air.
        if (plant.Kind == PropKind.Lotus)
            return 0f;
        float much = nature.Full switch { Fullness.Bare => 0f, Fullness.Sparse => 0.4f, Fullness.Usual => 1f, Fullness.Rich => 1.5f, _ => 2f };
        return (plant.Grows.GetValueOrDefault(Biome) + (nature.Among is { } among ? plant.Grows.GetValueOrDefault(among) * 0.4f : 0f)) * much + (nature.Plenty == plant.Kind ? 0.22f : 0f);
    }
}
