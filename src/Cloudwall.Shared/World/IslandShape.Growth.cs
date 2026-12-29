using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World;

/// <summary>A place inside a ruin where a chest stands.</summary>
public readonly record struct ChestSpot(Vector3 At, float Yaw);

/// <summary>
/// What stands and grows on an island. All of it comes from the seed, like the ground. Trees and boulders can't be worked, and finds and
/// plants grow there only once.
/// </summary>
public sealed partial class IslandShape
{
    /// <summary>The top of an island chest is this far above its place.</summary>
    public static readonly Vector3 ChestSize = new(1f, 0.7f, 0.6f);
    /// <summary>How much more grows here than on the mainland.</summary>
    private const float Lush = 1.5f;

    private readonly Lazy<Prop[]> _rooted;
    private readonly Lazy<(SolidBox[] Walls, ChestSpot[] Chests, float[] Yaws)> _ruins;
    private readonly Lazy<SolidBox[]> _walls;
    private (WildRules? Rules, Prop[] Props)? _small;

    /// <summary>Every tree and boulder. They stand for as long as the island does.</summary>
    public IReadOnlyList<Prop> Rooted => _rooted.Value;
    /// <summary>What is left of the ruins, all buildings, the vault, everything that belongs to its puzzle, and the chests. Not the door of the vault. Solid, and nobody can see or strike through.</summary>
    public IReadOnlyList<SolidBox> Walls => _walls.Value;
    /// <summary>One in each ruin, and some in buildings. That in the vault is not among them.</summary>
    public IReadOnlyList<ChestSpot> Chests => Town?.Chests ?? (Landform >= Landform.Hanging && Relic is { Chests.Count: > 0 } relic ? [.. _ruins.Value.Chests, .. relic.Chests] : _ruins.Value.Chests);

    /// <summary>Branches, stones and plants to pick, picked or not.</summary>
    public IReadOnlyList<Prop> Small(WildRules? wild)
    {
        if (_small is not { } known || !ReferenceEquals(known.Rules, wild))
            _small = known = (wild, GrowSmall(wild));
        return known.Props;
    }

    /// <summary>A find or plant by its spot, picked or not.</summary>
    public Prop? SmallAt(byte index, WildRules? wild)
    {
        foreach (var p in Small(wild))
            if (p.Index == index)
                return p;
        return null;
    }

    /// <summary>The top of the leafy tree above someone, or null.</summary>
    public float? CrownOver(Vector3 feet)
    {
        foreach (var p in Rooted)
            if (p.Kind is PropKind.Broadleaf or PropKind.Pine && p.Position.Y + Prop.TrunkHeight * p.Scale is var top && feet.Y < top
                && Vector2.Distance(Flat(p.Position), Flat(feet)) < Flora.CrownRadius * p.Scale)
                return top;
        return null;
    }

    /// <summary>Whether something solid is this close to a place on the ground.</summary>
    public bool Covers(Vector2 at, float reach)
    {
        if (RootedNear(at, reach))
            return true;
        foreach (int i in _nearWalls.Value.At(at, reach))
            if (_nearWalls.Value.All[i] is var wall && (Vector3.Distance(wall.Center, new Vector3(at.X, wall.Center.Y, at.Y)) < wall.Size.Length() / 2f + reach && wall.DistanceTo(new Vector3(at.X, wall.Center.Y, at.Y)) < reach))
                return true;
        return false;
    }

    /// <summary>Whether something could grow there: nothing was built, no water runs, and neither fire nor lava is close.</summary>
    public bool Fertile(Vector2 at, float away) => (Landform != Landform.Volcano || at.Length() > Radius * 0.33f) && (Landform != Landform.Shaft || at.Length() > PitWide * 1.12f) && Unbuilt(at, away) && !ByCove(at, away - 0.4f) && (_stream.Length == 0 || (Wonders.Stream == StreamKind.Lava ? !ByStream(at, 2.5f) : float.IsNaN(StreamAt(at.X, at.Y, out _)))) && Embers?.Squares.ContainsKey(Wildfire.SquareAt(at.X, at.Y)) != true;

    private bool RootedNear(Vector2 at, float reach)
    {
        foreach (var p in Rooted)
            if (Vector2.Distance(Flat(p.Position), at) < p.Radius + reach)
                return true;
        return false;
    }

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);

    /// <summary>Random numbers for one spot only. If a computer ever rounds one of them differently, nothing but that spot changes.</summary>
    private Dice DiceFor(uint what, int spot) => new(_seed ^ (what * 0x9E3779B9u + (uint)spot * 0x85EBCA77u));

    /// <summary>A place in fairly level ground away from the edge and from everything that was built, or null.</summary>
    private Vector3? Place(ref Dice dice, float slope, float clear)
    {
        return Stand(dice.InDisc(Radius * 0.88f), slope, clear);
    }

    /// <summary>Somewhere, but more often than not close to another one of its kind: rocks lie in heaps with a large one among them, and trees stand together.</summary>
    private Vector2 Beside(ref Dice dice, List<Prop> all, bool rock, out bool beside)
    {
        var at = dice.InDisc(Radius * 0.88f);
        int which = dice.Next(Math.Max(1, all.Count));
        float angle = dice.Between(0f, MathF.Tau), away = rock ? dice.Between(0.8f, 1.7f) : dice.Between(4.2f, 7.5f);
        beside = dice.Next(100) < 62 && all.Count > 0 && all[which].Kind == PropKind.Rock == rock;
        return beside ? Flat(all[which].Position) + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (away + (rock ? all[which].Radius : 0f)) : at;
    }

    /// <summary>The same for about this place.</summary>
    private Vector3? Stand(Vector2 at, float slope, float clear)
    {
        at = new Vector2(MathF.Round(at.X * 4f) / 4f, MathF.Round(at.Y * 4f) / 4f);
        float y = GroundAt(at.X, at.Y);
        foreach (var (dx, dz) in (ReadOnlySpan<(float, float)>)[(2f, 0f), (-2f, 0f), (0f, 2f), (0f, -2f)])
            if (!(MathF.Abs(GroundAt(at.X + dx, at.Y + dz) - y) < slope))
                return null;
        if (!Unbuilt(at, clear) || ByStream(at, clear))
            return null;
        foreach (var site in Sites)
            if (site.Kind != SiteKind.Town && Vector2.Distance(at, Flat(site.At)) < (site.Kind == SiteKind.Vault ? GridHalf * GridStep * 1.42f : site.Radius) + clear)
                return null;
        return new Vector3(at.X, MathF.Round(y * 256f) / 256f, at.Y);
    }

    private Prop[] GrowRooted()
    {
        if (Nature is { } nature)
            return GrowWild(nature);
        // How many trees and boulders there are on an island of 70 m.
        var (kind, trees, rocks) = Biome switch
        {
            Biome.Meadow => (PropKind.Broadleaf, 14, 5), Biome.Forest => (PropKind.Broadleaf, 44, 5), Biome.Highlands => (PropKind.Pine, 20, 12),
            Biome.Mountains => (PropKind.Pine, 12, 14), _ => (PropKind.DeadTree, 9, 12),
        };
        float larger = Radius * Radius / (70f * 70f);
        (trees, rocks) = ((int)(trees * larger), (int)(rocks * larger));
        // Whatever was planted there grows, and some more in between that nobody planted.
        if (_shaped && Town is { Trees.Count: > 0 } planted)
            (trees, rocks) = (Math.Max(trees, planted.Trees.Count + trees / 3), Far ? rocks : Math.Min(rocks, 10));
        if (Far)
            (trees, rocks) = (Math.Min(trees, 170), Math.Min(rocks, 70));
        else if (trees + rocks > Prop.FirstFind)
            (trees, rocks) = (Prop.FirstFind - Math.Min(rocks, 16), Math.Min(rocks, 16));
        var all = new List<Prop>();
        // Those that people planted between their houses
        foreach (var at in (Town?.Trees ?? []).Take(trees))
            all.Add(new Prop(kind, new Vector3(at.X, Lay == null ? Heart.Y : GroundAt(at.X, at.Y), at.Y), Prop.SmallestTree + 0.3f, at.X, (byte)all.Count));
        for (int i = all.Count; i < trees + rocks; i++)
        {
            var dice = DiceFor(1, i);
            for (int tries = 0; tries < 8; tries++)
            {
                // Nothing may stand in the wind, or gliders would hit it.
                bool beside = false;
                var spot = _shaped ? Beside(ref dice, all, i >= trees, out beside) : dice.InDisc(Radius * 0.88f);
                if (Stand(spot, 1.6f, 4f) is not { } at || !Fertile(Flat(at), 0f) || all.Any(p => Vector2.Distance(Flat(p.Position), Flat(at)) < (beside && p.Kind == PropKind.Rock ? p.Radius + 0.7f : 4f)))
                    continue;
                float size = dice.Between(0f, beside && i >= trees ? 0.45f : 1f), yaw = dice.Between(0f, MathF.Tau);
                all.Add(i < trees ? new Prop(Biome == Biome.Forest && dice.Next(3) == 0 ? PropKind.Pine : kind, at, Prop.SmallestTree + size * 0.6f, yaw, (byte)i)
                    : new Prop(PropKind.Rock, at, Prop.SmallestRock + size * size * 1.6f, yaw, (byte)i));
                break;
            }
        }
        return [.. all];
    }

    private Prop[] GrowSmall(WildRules? wild)
    {
        // One of these for each 8 m square of the mainland has its chance.
        float squares = MathF.PI * Radius * Radius * 0.7f / 64f * Lush;
        var all = new List<Prop>();
        void Grow(uint what, PropKind kind, float chance, ref int spot, int end)
        {
            for (int left = (int)MathF.Round(chance * squares); left > 0 && spot < end; left--)
            {
                var dice = DiceFor(what, spot);
                for (int tries = 0; tries < 4; tries++)
                    if (Place(ref dice, 1.8f, 0.5f) is { } at && Fertile(Flat(at), 0f) && !Covers(Flat(at), 0.5f) && all.TrueForAll(p => Vector2.Distance(Flat(p.Position), Flat(at)) > 1f))
                    {
                        all.Add(new Prop(kind, at, 0.85f + dice.Between(0f, 0.35f), dice.Between(0f, MathF.Tau), (byte)spot));
                        break;
                    }
                spot++;
            }
        }
        int find = Prop.FirstFind, plant = Prop.FirstPlant;
        // There is only room for so many. On the largest islands there are fewer of all kinds, rather than none of the last ones.
        float Room(float chances, int spots) => Far || Nature != null ? MathF.Min(1f, spots / MathF.Max(chances * squares + 4f, 1f)) : 1f;
        var (branches, stones) = Biome switch { Biome.Forest => (0.09f, 0.02f), Biome.Canyon => (0.04f, 0.05f), Biome.Mountains => (0.03f, 0.05f), _ => (0.04f, 0.03f) };
        if (Nature is { } nature)
            (branches, stones) = nature.Full switch { Fullness.Bare => (0f, 0f), Fullness.Sparse => (nature.Trees.Count > 0 ? 0.015f : 0f, 0.01f), _ => (nature.Trees.Count > 0 ? branches : 0f, stones) };
        float finds = Room(branches + stones, Prop.FirstPlant - Prop.FirstFind), plants = Room(wild?.Plants.Sum(ChanceOf) ?? 0f, Prop.Spots - Prop.FirstPlant);
        Grow(2, PropKind.Branch, branches * finds, ref find, Prop.FirstPlant);
        Grow(2, PropKind.Stone, stones * finds, ref find, Prop.FirstPlant);
        foreach (var kind in wild?.Plants ?? [])
            Grow(3, kind.Kind, ChanceOf(kind) * plants, ref plant, Prop.Spots);
        return [.. all];
    }

    // --- Ruins ----------------------------------------------------------------------------------

    private (SolidBox[], ChestSpot[], float[]) Build()
    {
        var walls = new List<SolidBox>();
        var chests = new List<ChestSpot>();
        var yaws = new List<float>();
        int number = 0;
        foreach (var site in Sites)
        {
            if (site.Kind == SiteKind.Chest)
            {
                float facing = DiceFor(14, number++).Between(0f, MathF.Tau);
                chests.Add(new ChestSpot(site.At, facing));
                walls.Add(new SolidBox(site.At + new Vector3(0f, ChestSize.Y / 2f, 0f), ChestSize, Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing)));
                continue;
            }
            if (site.Kind != SiteKind.Ruin)
                continue;
            var dice = DiceFor(4, number++);
            float yaw = dice.Between(0f, MathF.Tau);
            yaws.Add(yaw);
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            // Walls go a little way into the ground.
            const float deep = 0.6f;
            void Wall(float x, float z, float wide, float tall, float thick, float around = 0f) =>
                walls.Add(new SolidBox(Snap(site.At + Vector3.Transform(new Vector3(x, (tall - deep) / 2f, z), turn)), new Vector3(wide, tall + deep, thick),
                    Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw + around)));
            void Chest(float x, float up, float z, float around = 0f)
            {
                var at = Snap(site.At + Vector3.Transform(new Vector3(x, up, z), turn));
                chests.Add(new ChestSpot(at, yaw + around));
                walls.Add(new SolidBox(at + new Vector3(0f, ChestSize.Y / 2f, 0f), ChestSize, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw + around)));
            }
            const float thick = 0.5f;
            switch (dice.Next(3))
            {
                case 0:
                {
                    // A hall whose walls have crumbled to different heights, with a way in at the front.
                    const float half = 3.9f, deepHalf = 2.7f;
                    for (int i = 0; i < 4; i++)
                    {
                        float x = -half + (i + 0.5f) * half / 2f, tall = dice.Between(1.4f, 3.6f);
                        Wall(x, -deepHalf, half / 2f, tall, thick);
                        if (i is 0 or 3)
                            Wall(x, deepHalf, half / 2f, dice.Between(0.9f, 2.8f), thick);
                    }
                    for (int side = -1; side <= 1; side += 2)
                        for (int i = 0; i < 2; i++)
                            Wall(side * half, (i - 0.5f) * deepHalf, thick, dice.Between(0.9f, 3.2f), deepHalf);
                    Chest((dice.Next(2) * 2 - 1) * 2.6f, 0f, -1.9f);
                    break;
                }
                case 1:
                {
                    // The stump of a round tower.
                    const int sides = 9;
                    const float far = 3.4f;
                    float wide = 2f * far * MathF.Tan(MathF.PI / sides) + 0.25f, tall = dice.Between(3f, 6f);
                    for (int i = 1; i < sides; i++)
                    {
                        float a = MathF.Tau * i / sides;
                        Wall(MathF.Sin(a) * far, MathF.Cos(a) * far, wide, MathF.Max(1f, tall - dice.Between(0f, 2.5f)), thick, a);
                    }
                    Chest(0f, 0f, -1.7f);
                    break;
                }
                default:
                {
                    // Two rows of pillars that lead to an altar.
                    for (int side = -1; side <= 1; side += 2)
                        for (int i = 0; i < 4; i++)
                            Wall(side * 2.4f, 3.6f - i * 2.2f, 0.8f, dice.Next(4) == 0 ? 0.7f : dice.Between(1.8f, 4.2f), 0.8f);
                    Wall(0f, -3.2f, 2.4f, 0.4f, 1.6f);
                    Chest(0f, 0.4f, -3.2f);
                    break;
                }
            }
        }
        return ([.. walls], [.. chests], [.. yaws]);
    }
}
