using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World;

/// <summary>
/// What opens the vault of an island. Glow: touching a rune also changes others, and all must glow. Order: runes that must be touched in
/// an order that tablets in the ruins tell. Wind: pillars that turn the wind, which must reach the vault. Balls: they roll until something
/// stops them, and must end on plates. Voices: only people who stand on plates in the ruins see which rune comes next, and must tell those
/// at the vault. Elements: bowls that need fire or water, which someone must carry there. Beams: mirrors that lead light through crystals. None: there is no vault.
/// </summary>
public enum PuzzleKind : byte { Glow, Order, Wind, Balls, Voices, Elements, Beams, None }

public enum Rune : byte { Sun, Moon, Star, Wave, Flame, Leaf, Bird, Peak }

/// <summary>A stone that belongs to a puzzle and stands on the ground at <paramref name="At"/>.</summary>
/// <param name="Cell">For a wind pillar: its place in the grid around the vault, 4 m apart.</param>
public readonly record struct PuzzleStone(Vector3 At, float Yaw, Rune Rune = default, (int X, int Z) Cell = default);

/// <summary>
/// The vault in the middle of an island, and the puzzle that opens it. Where everything stands comes from the seed, but nothing that a
/// player would have to find out does: only the server knows that.
/// </summary>
public sealed partial class IslandShape
{
    /// <summary>How many runes must be touched in order.</summary>
    public const int OrderLength = 5;
    /// <summary>The wind pillars stand in a square of cells from minus this to this. The vault is in the middle.</summary>
    public const int GridHalf = 2;
    public const float GridStep = 4f;
    public static readonly Vector3 StoneSize = new(0.8f, 1.3f, 0.35f), PillarSize = new(0.5f, 0.9f, 0.5f), TabletSize = new(1.1f, 1.2f, 0.25f), MouthSize = new(0.9f, 1.1f, 0.9f);
    private const float VaultHalf = 1.9f, VaultHeight = 2.6f, VaultThick = 0.4f, DoorWide = 1.5f, DoorTall = 2.1f, Deep = 0.6f;

    private readonly Lazy<VaultPlan> _vault;
    private sealed record VaultPlan(PuzzleKind Kind, float Yaw, SolidBox[] Walls, SolidBox Door, ChestSpot Chest, PuzzleStone[] Stones, PuzzleStone[] Tablets, PuzzleStone? Mouth, int Blows, PuzzleStone[] Marks, PuzzleStone[] Plates);

    public PuzzleKind Puzzle => _vault.Value.Kind;
    /// <summary>How the vault and the grid of pillars are turned.</summary>
    public float VaultYaw => _vault.Value.Yaw;
    /// <summary>What closes the vault until the puzzle is solved.</summary>
    public SolidBox Door => _vault.Value.Door;
    public ChestSpot VaultChest => _vault.Value.Chest;
    /// <summary>What can be touched.</summary>
    public IReadOnlyList<PuzzleStone> Stones => _vault.Value.Stones;
    /// <summary>One at each ruin if the runes have an order, and otherwise none.</summary>
    public IReadOnlyList<PuzzleStone> Tablets => _vault.Value.Tablets;
    /// <summary>Where the wind of the puzzle comes from, or null.</summary>
    public PuzzleStone? Mouth => _vault.Value.Mouth;

    /// <summary>One of the four directions of the grid, as steps from cell to cell.</summary>
    public static (int X, int Z) Way(int direction) => (direction & 3) switch { 0 => (0, 1), 1 => (1, 0), 2 => (0, -1), _ => (-1, 0) };

    /// <summary>The middle of a cell of the grid.</summary>
    public Vector3 CellAt((int X, int Z) cell) => InVault(new Vector3(cell.X * GridStep, 0f, cell.Z * GridStep), VaultYaw);

    /// <summary>A free spot outside of the vault, right before its door. Without one, beside the rising wind.</summary>
    public Vector3 Doorstep => !HasVault ? Landing : InVault(new Vector3(0f, 0.05f, VaultHalf + 1f), VaultYaw) is var at && GroundAt(at.X, at.Z) is var soil && soil > at.Y ? at with { Y = soil + 0.05f } : at;

    private Vector3 Landing
    {
        get
        {
            // On the side toward the middle, where a road begins if there is one
            Vector2 wind = Flat(Site(SiteKind.Wind).At), at = wind - Vector2.Normalize(wind) * (Locomotion.WindRadius + 1f);
            return new Vector3(at.X, GroundAt(at.X, at.Y) + 0.1f, at.Y);
        }
    }

    /// <summary>Whether nobody could have got to a place, because something stands there or the vault is shut around it.</summary>
    /// <param name="feet">Measured from the middle of the island.</param>
    public bool Blocked(Vector3 feet, bool open)
    {
        Vector3 chest = feet + new Vector3(0f, 0.9f, 0f), local = HasVault ? Vector3.Transform(chest - Site(SiteKind.Vault).At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -VaultYaw)) : new Vector3(float.MaxValue);
        return !open && MathF.Abs(local.X) < VaultHalf && MathF.Abs(local.Z) < VaultHalf && local.Y is > 0f and < VaultHeight
            || WallsNear(Flat(feet), 1f).Any(w => w.DistanceTo(chest) < 0.1f || w.DistanceTo(feet + new Vector3(0f, 0.4f, 0f)) < 0.1f);
    }

    private Vector3 InVault(Vector3 local, float yaw) => Snap(Site(SiteKind.Vault).At + Vector3.Transform(local, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)));

    /// <summary>Follows the wind from its mouth through every pillar it meets.</summary>
    /// <param name="turned">Which way each pillar points.</param>
    /// <param name="path">Where it changes direction, and where it ends.</param>
    /// <returns>Whether it reaches the vault.</returns>
    public bool Trace(ReadOnlySpan<byte> turned, List<(int X, int Z)>? path = null)
    {
        var plan = _vault.Value;
        if (plan.Mouth is not { } mouth)
            return false;
        var at = mouth.Cell;
        int way = plan.Blows;
        path?.Add(at);
        // Longer than that only if it goes round and round.
        for (int step = 0; step < 100; step++)
        {
            var (dx, dz) = Way(way);
            at = (at.X + dx, at.Z + dz);
            if (at == (0, 0) || Math.Abs(at.X) > GridHalf || Math.Abs(at.Z) > GridHalf || at == mouth.Cell)
            {
                path?.Add(at);
                return at == (0, 0);
            }
            for (int i = 0; i < plan.Stones.Length; i++)
                if (plan.Stones[i].Cell == at)
                {
                    path?.Add(at);
                    way = turned[i];
                    break;
                }
        }
        return false;
    }

    private VaultPlan PlanVault()
    {
        if (!HasVault)
            return new VaultPlan(PuzzleKind.None, 0f, [], default, default, [], [], null, 0, [], []);
        var dice = DiceFor(5, 0);
        var kind = (PuzzleKind)dice.Next(Newer ? 7 : 3);
        float yaw = dice.Between(0f, MathF.Tau);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        var walls = new List<SolidBox>();
        SolidBox Box(float x, float low, float z, float wide, float tall, float thick) => new(InVault(new Vector3(x, low + tall / 2f, z), yaw), new Vector3(wide, tall, thick), turn);
        const float side = VaultHalf - VaultThick / 2f, front = (VaultHalf * 2f - DoorWide) / 2f;
        walls.Add(Box(0f, -Deep, -side, VaultHalf * 2f, VaultHeight + Deep, VaultThick));
        walls.Add(Box(-side, -Deep, 0f, VaultThick, VaultHeight + Deep, VaultHalf * 2f));
        walls.Add(Box(side, -Deep, 0f, VaultThick, VaultHeight + Deep, VaultHalf * 2f));
        walls.Add(Box(-VaultHalf + front / 2f, -Deep, side, front, VaultHeight + Deep, VaultThick));
        walls.Add(Box(VaultHalf - front / 2f, -Deep, side, front, VaultHeight + Deep, VaultThick));
        walls.Add(Box(0f, DoorTall, side, DoorWide, VaultHeight - DoorTall, VaultThick));
        walls.Add(Box(0f, VaultHeight, 0f, VaultHalf * 2f + 0.3f, 0.4f, VaultHalf * 2f + 0.3f));
        var chest = new ChestSpot(InVault(new Vector3(0f, 0f, -VaultHalf + VaultThick + ChestSize.Z / 2f + 0.05f), yaw), yaw);
        walls.Add(new SolidBox(chest.At + new Vector3(0f, ChestSize.Y / 2f, 0f), ChestSize, turn));
        var door = Box(0f, -Deep, side, DoorWide, DoorTall + Deep, VaultThick * 0.8f);

        void Stand(PuzzleStone stone, Vector3 size) =>
            walls.Add(new SolidBox(Snap(stone.At + new Vector3(0f, (size.Y - Deep) / 2f, 0f)), size with { Y = size.Y + Deep }, Quaternion.CreateFromAxisAngle(Vector3.UnitY, stone.Yaw)));
        var stones = new List<PuzzleStone>();
        var tablets = new List<PuzzleStone>();
        PuzzleStone? mouth = null;
        int blows = 0;
        List<PuzzleStone> marks = [], plates = [];
        PuzzleStone InCell((int X, int Z) cell) => new(InVault(new Vector3(cell.X * GridStep, 0f, cell.Z * GridStep), yaw), yaw, default, cell);
        PuzzleStone Around(float part, float far, Rune rune) =>
            new(InVault(new Vector3(MathF.Sin(part * MathF.Tau) * far, 0f, MathF.Cos(part * MathF.Tau) * far), yaw), yaw + part * MathF.Tau, rune);
        // Beside the way into a ruin, facing whoever comes
        PuzzleStone Beside(IslandSite site, int number, float aside, ref Dice dice)
        {
            float facing = dice.Between(0f, MathF.Tau);
            if (_ruins.Value.Yaws is var yaws && number < yaws.Length)
                facing = yaws[number];
            return new PuzzleStone(Snap(site.At + Vector3.Transform(new Vector3(aside, 0f, 4.6f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing))), facing);
        }
        if (kind == PuzzleKind.Wind)
            (mouth, blows) = PlacePillars(ref dice, yaw, stones);
        else if (kind == PuzzleKind.Balls)
        {
            var (posts, balls, ends) = PlaceBalls(ref dice, Far ? 3 : 2);
            marks.AddRange(posts.Select(InCell));
            plates.AddRange(ends.Select(InCell));
            stones.AddRange(balls.Select(InCell));
            // Touching this one puts all of them back. It stands beside the door, where no ball ever rolls.
            stones.Add(new PuzzleStone(InVault(new Vector3(-2.4f, 0f, 2.6f), yaw), yaw));
        }
        else if (kind == PuzzleKind.Beams)
        {
            var (lens, way, mirrors, crystals) = PlaceMirrors(ref dice, Far ? 4 : 3);
            (mouth, blows) = (InCell(lens), way);
            stones.AddRange(mirrors.Select(InCell));
            marks.AddRange(crystals.Select(InCell));
        }
        else if (kind == PuzzleKind.Elements)
        {
            const int bowls = 5;
            // Some of both
            int fires = 2 + dice.Next(2), first = dice.Next(bowls);
            for (int i = 0; i < bowls; i++)
                stones.Add(Around((i + 0.5f) / bowls, 6f, (i + first) * 2 % bowls < fires ? Rune.Flame : Rune.Wave));
            stones.Add(Around(1f / bowls, 9.5f, Rune.Flame));
            stones.Add(Around(4f / bowls, 9.5f, Rune.Wave));
        }
        else
        {
            var runes = Enum.GetValues<Rune>();
            for (int i = runes.Length - 1; i > 0; i--)
                if (dice.Next(i + 1) is var j)
                    (runes[i], runes[j]) = (runes[j], runes[i]);
            int count = kind == PuzzleKind.Glow ? 5 + dice.Next(3) : runes.Length;
            for (int i = 0; i < count; i++)
            {
                // None right in front of the door
                float around = (i + 0.5f) / count * MathF.Tau;
                stones.Add(new PuzzleStone(InVault(new Vector3(MathF.Sin(around) * 6f, 0f, MathF.Cos(around) * 6f), yaw), yaw + around, runes[i]));
            }
            if (kind == PuzzleKind.Order)
                foreach (var site in Sites.Where(s => s.Kind == SiteKind.Ruin))
                    tablets.Add(Beside(site, tablets.Count, 3.4f, ref dice));
            if (kind == PuzzleKind.Voices)
                foreach (var site in Sites.Where(s => s.Kind == SiteKind.Ruin).Take(Far ? 2 : 1))
                    plates.Add(Beside(site, plates.Count, 3.4f, ref dice));
        }
        for (int i = 0; i < stones.Count; i++)
            // Balls roll about, so they are no walls.
            if (kind != PuzzleKind.Balls || i == stones.Count - 1)
                Stand(stones[i], kind is PuzzleKind.Wind or PuzzleKind.Beams ? PillarSize : kind == PuzzleKind.Elements ? i < stones.Count - 2 ? BowlSize : MouthSize : StoneSize);
        foreach (var mark in marks)
            Stand(mark, kind == PuzzleKind.Beams ? CrystalSize : PostSize);
        foreach (var tablet in tablets)
            Stand(tablet, TabletSize);
        if (mouth is { } from)
            Stand(from, MouthSize);
        return new VaultPlan(kind, yaw, [.. walls], door, chest, [.. stones], [.. tablets], mouth, blows, [.. marks], [.. plates]);
    }

    /// <summary>
    /// Goes backward from the vault to where the wind begins, and puts a pillar wherever it has to turn. So there is always a way.
    /// </summary>
    private (PuzzleStone Mouth, int Blows) PlacePillars(ref Dice dice, float yaw, List<PuzzleStone> stones)
    {
        PuzzleStone Pillar((int X, int Z) cell) => new(InVault(new Vector3(cell.X * GridStep, 0f, cell.Z * GridStep), yaw), yaw, default, cell);
        for (int attempt = 0; ; attempt++)
        {
            var path = new List<(int X, int Z)> { (0, 0) };
            int length = 6 + dice.Next(5), last = -1;
            var turns = new List<(int X, int Z)>();
            while (path.Count <= length)
            {
                int way = dice.Next(4);
                var (dx, dz) = Way(way);
                var next = (X: path[^1].X + dx, Z: path[^1].Z + dz);
                if (Math.Abs(next.X) > GridHalf || Math.Abs(next.Z) > GridHalf || path.Contains(next))
                {
                    // Stuck, or just unlucky
                    if (dice.Next(12) == 0)
                        break;
                    continue;
                }
                if (last >= 0 && last != way)
                    turns.Add(path[^1]);
                path.Add(next);
                last = way;
            }
            // Something that always works, though nobody has seen it come to that.
            if (attempt == 200)
                (path, turns, last) = ([(0, 0), (1, 0), (2, 0), (2, 1), (2, 2), (1, 2)], [(2, 0), (2, 2)], 3);
            else if (path.Count <= length || turns.Count is < 3 or > 5)
                continue;
            var pillars = turns.ToList();
            // A few more, on the way or beside it
            for (int more = 1 + dice.Next(Math.Min(3, 7 - pillars.Count)); more > 0 || pillars.Count < 4; more--)
                if ((X: dice.Next(2 * GridHalf + 1) - GridHalf, Z: dice.Next(2 * GridHalf + 1) - GridHalf) is var cell && cell != (0, 0) && cell != path[^1] && !pillars.Contains(cell))
                    pillars.Add(cell);
            // In an order that says nothing
            foreach (var cell in pillars.OrderBy(c => c.X).ThenBy(c => c.Z))
                stones.Add(Pillar(cell));
            return (Pillar(path[^1]), last + 2 & 3);
        }
    }
}
