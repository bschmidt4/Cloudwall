using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>What someone can carry in their hands from a flame or a spring to a bowl.</summary>
public enum Element : byte { None, Fire, Water }

/// <summary>What is in a bowl.</summary>
public enum Bowl : byte { Ice, Empty, Fire, Water }

/// <summary>What someone on a plate in the ruins is told: nothing, because they are not on one; that other plates need someone too; that it is another's turn; or which rune comes next.</summary>
public enum Whisper : byte { Nothing, Alone, Wait, Rune }

/// <summary>How a ball got to where it lies: from which cell, when, and from which tick on it lies still.</summary>
public readonly record struct BallMove(byte From, uint Start, uint Still);

/// <summary>Balls of stone that roll, voices, fire and water, and beams of light. Everything here can be seen by anyone, and nothing of it tells the answer.</summary>
public sealed partial class IslandShape
{
    /// <summary>How many runes must be touched in the order that those on the plates see.</summary>
    public const int VoicesLength = 6;
    /// <summary>This much of the circle around a plate counts as standing on it.</summary>
    public const float PlateRadius = 1.1f;
    public const float BallRadius = 0.8f, BallSpeed = 5f;
    public static readonly Vector3 PostSize = new(1.1f, 1.5f, 1.1f), CrystalSize = new(0.45f, 1.5f, 0.45f), BowlSize = new(0.9f, 0.8f, 0.9f);
    private const int Side = GridHalf * 2 + 1;
    /// <summary>With fewer pushes than this the balls would get there by accident. With many more nobody would find the way.</summary>
    private const int LeastPushes = 4, MostPushes = 9;

    /// <summary>Islands of the first kind only have runes and wind. Those in old worlds stay as they were, so newer ones are half a meter larger than a whole number.</summary>
    public bool Newer => Radius % 1f != 0f;

    /// <summary>What stands there and can't be touched: posts that stop balls, or crystals that light must reach.</summary>
    public IReadOnlyList<PuzzleStone> Marks => _vault.Value.Marks;
    /// <summary>Flat on the ground: where the balls must end, or where people must stand.</summary>
    public IReadOnlyList<PuzzleStone> Plates => _vault.Value.Plates;
    /// <summary>How many numbers say how the puzzle stands. The stones that come after these never change.</summary>
    public int StateCount => Puzzle switch { PuzzleKind.Balls => Stones.Count - 1, PuzzleKind.Elements => Stones.Count - 2, PuzzleKind.Voices => Stones.Count + Plates.Count, _ => Stones.Count };

    public static byte Number((int X, int Z) cell) => (byte)((cell.X + GridHalf) * Side + cell.Z + GridHalf);
    public static (int X, int Z) CellOf(byte number) => (number / Side - GridHalf, number % Side - GridHalf);
    private static bool InGrid((int X, int Z) cell) => Math.Abs(cell.X) <= GridHalf && Math.Abs(cell.Z) <= GridHalf;

    /// <summary>Where a stone stands now. Only balls move.</summary>
    public Vector3 PlaceOf(int stone, ReadOnlySpan<byte> state) => Puzzle == PuzzleKind.Balls && stone < state.Length ? CellAt(CellOf(state[stone])) : Stones[stone].At;

    public Vector3 SizeOf(int stone) => Puzzle switch
    {
        PuzzleKind.Wind or PuzzleKind.Beams => PillarSize,
        PuzzleKind.Balls when stone < StateCount => new Vector3(BallRadius * 2f),
        PuzzleKind.Elements => stone < StateCount ? BowlSize : MouthSize,
        _ => StoneSize,
    };

    // --- Balls ----------------------------------------------------------------------------------

    /// <summary>Where a ball stops that is pushed in one of the four directions.</summary>
    public byte RollsTo(ReadOnlySpan<byte> balls, int ball, int way) => Roll(balls, ball, way, _vault.Value.Marks);

    private static byte Roll(ReadOnlySpan<byte> balls, int ball, int way, IReadOnlyList<PuzzleStone> posts)
    {
        var (dx, dz) = Way(way);
        var at = CellOf(balls[ball]);
        while (true)
        {
            var next = (X: at.X + dx, Z: at.Z + dz);
            if (!InGrid(next) || next == (0, 0) || balls.Contains(Number(next)))
                return Number(at);
            foreach (var post in posts)
                if (post.Cell == next)
                    return Number(at);
            at = next;
        }
    }

    /// <summary>In which direction someone pushes a ball from where they stand.</summary>
    public int PushedFrom(Vector3 feet, Vector3 ball)
    {
        Vector3 way = Vector3.Transform(ball - feet, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -VaultYaw));
        return MathF.Abs(way.X) > MathF.Abs(way.Z) ? way.X > 0f ? 1 : 3 : way.Z > 0f ? 0 : 2;
    }

    public static uint RollTicks(byte from, byte to) =>
        CellOf(from) is var (x, z) && CellOf(to) is var (x2, z2) ? (uint)((Math.Abs(x - x2) + Math.Abs(z - z2)) * GridStep / BallSpeed * SimConfig.TickRate) : 0;

    /// <summary>Whether a ball lies on every plate.</summary>
    public bool AllOn(ReadOnlySpan<byte> balls)
    {
        foreach (var plate in Plates)
            if (!balls.Contains(Number(plate.Cell)))
                return false;
        return true;
    }

    /// <summary>The balls as solid things, from the moment on that they lie still.</summary>
    public (Vector3 At, uint From)[] BallsAt(byte[] state, BallMove[] moves) =>
        Puzzle != PuzzleKind.Balls || state.Length != StateCount || moves.Length != state.Length ? [] : [.. moves.Select((m, i) => (PlaceOf(i, state) + new Vector3(0f, BallRadius, 0f), m.Still))];

    /// <summary>Where the middle of a ball is at some moment, and how large it is then. One that is sent back shrinks and grows again.</summary>
    public (Vector3 At, float Size) BallAt(byte cell, BallMove move, double tick)
    {
        Vector3 up = new(0f, BallRadius, 0f), to = CellAt(CellOf(cell)) + up;
        if (tick >= move.Still || move.Still <= move.Start)
            return (to, 1f);
        Vector3 from = CellAt(CellOf(move.From)) + up;
        float part = Math.Clamp((float)((tick - move.Start) / (move.Still - move.Start)), 0f, 1f);
        return Rolls(cell, move) ? (Vector3.Lerp(from, to, part), 1f) : part < 0.5f ? (from, 1f - 2f * part) : (to, 2f * part - 1f);
    }

    /// <summary>Whether a ball rolled to where it is, and was not sent back.</summary>
    public static bool Rolls(byte cell, BallMove move) => move.Still > move.Start && move.Still - move.Start == RollTicks(move.From, cell);

    /// <summary>Puts posts and balls down, looks at every place they can get to, and picks one that takes a while as the place of the plates.</summary>
    private static ((int X, int Z)[] Posts, (int X, int Z)[] Balls, (int X, int Z)[] Plates) PlaceBalls(ref Dice dice, int count)
    {
        for (int attempt = 0; ; attempt++)
        {
            var taken = new List<(int X, int Z)> { (0, 0) };
            (int X, int Z)[] Some(ref Dice dice, int many)
            {
                var some = new (int X, int Z)[many];
                for (int i = 0; i < many; i++)
                {
                    do
                        some[i] = (dice.Next(Side) - GridHalf, dice.Next(Side) - GridHalf);
                    // Nothing right in front of the door
                    while (taken.Contains(some[i]) || some[i] == (0, 1));
                    taken.Add(some[i]);
                }
                return some;
            }
            var posts = Some(ref dice, 3 + dice.Next(3));
            var balls = Some(ref dice, count);
            var marks = posts.Select(c => new PuzzleStone(default, 0f, default, c)).ToArray();
            byte[] start = [.. balls.Select(Number).Order()];
            var far = new Dictionary<int, int> { [Key(start)] = 0 };
            var next = new Queue<byte[]>([start]);
            var ends = new List<byte[]>();
            while (next.TryDequeue(out var now))
            {
                int pushes = far[Key(now)];
                if (pushes >= LeastPushes && !now.Contains(Number((0, 1))) && !now.Intersect(start).Any())
                    ends.Add(now);
                if (pushes == MostPushes)
                    continue;
                for (int ball = 0; ball < count; ball++)
                    for (int way = 0; way < 4; way++)
                    {
                        byte to = Roll(now, ball, way, marks);
                        if (to == now[ball])
                            continue;
                        byte[] then = [.. now];
                        then[ball] = to;
                        Array.Sort(then);
                        if (far.TryAdd(Key(then), pushes + 1))
                            next.Enqueue(then);
                    }
            }
            if (ends.Count > 0)
                return (posts, balls, [.. ends[dice.Next(ends.Count)].Select(CellOf)]);
        }
    }

    /// <summary>Which ball lies where makes no difference.</summary>
    private static int Key(byte[] balls) => balls.Aggregate(0, (n, b) => n * 32 + b);

    // --- Light ----------------------------------------------------------------------------------

    /// <summary>Follows the light from its lens over every mirror it meets.</summary>
    /// <param name="turned">How each mirror stands.</param>
    /// <param name="path">Where it begins, changes direction, and ends.</param>
    /// <param name="passed">Every cell it goes through.</param>
    public bool Shine(ReadOnlySpan<byte> turned, List<(int X, int Z)>? path = null, List<(int X, int Z)>? passed = null)
    {
        var plan = _vault.Value;
        return plan.Mouth is { } lens && Shine(lens.Cell, plan.Blows, plan.Stones, plan.Marks, turned, path, passed);
    }

    private static bool Shine((int X, int Z) lens, int way, IReadOnlyList<PuzzleStone> mirrors, IReadOnlyList<PuzzleStone> crystals, ReadOnlySpan<byte> turned, List<(int X, int Z)>? path, List<(int X, int Z)>? passed)
    {
        var at = lens;
        int lit = 0;
        path?.Add(at);
        // It never goes round and round, because light that came back to where it was would also have to come from there.
        for (int step = 0; step < 200; step++)
        {
            var (dx, dz) = Way(way);
            at = (at.X + dx, at.Z + dz);
            if (!InGrid(at) || at == (0, 0) || at == lens)
                break;
            passed?.Add(at);
            for (int i = 0; i < crystals.Count && i < 31; i++)
                if (crystals[i].Cell == at)
                    lit |= 1 << i;
            for (int i = 0; i < mirrors.Count; i++)
                if (mirrors[i].Cell == at)
                {
                    path?.Add(at);
                    way = turned[i] == 0 ? way ^ 1 : 3 - way;
                    break;
                }
        }
        path?.Add(at);
        return crystals.Count > 0 && lit == (1 << crystals.Count) - 1;
    }

    /// <summary>Puts mirrors down at random, sees where the light goes, and puts the crystals there. So there is always a way.</summary>
    private static ((int X, int Z) Lens, int Way, (int X, int Z)[] Mirrors, (int X, int Z)[] Crystals) PlaceMirrors(ref Dice dice, int crystals)
    {
        while (true)
        {
            // From the edge inward
            int way = dice.Next(4), aside = dice.Next(Side) - GridHalf;
            var lens = way switch { 0 => (aside, -GridHalf), 1 => (-GridHalf, aside), 2 => (aside, GridHalf), _ => (GridHalf, aside) };
            var taken = new List<(int X, int Z)> { (0, 0), (0, 1), lens };
            var mirrors = new PuzzleStone[6 + dice.Next(3)];
            var turned = new byte[mirrors.Length];
            for (int i = 0; i < mirrors.Length; i++)
            {
                (int X, int Z) cell;
                do
                    cell = (dice.Next(Side) - GridHalf, dice.Next(Side) - GridHalf);
                while (taken.Contains(cell));
                taken.Add(cell);
                mirrors[i] = new PuzzleStone(default, 0f, default, cell);
                turned[i] = (byte)dice.Next(2);
            }
            // In an order that says nothing
            Array.Sort(mirrors, (a, b) => Number(a.Cell).CompareTo(Number(b.Cell)));
            var passed = new List<(int X, int Z)>();
            Shine(lens, way, mirrors, [], turned, null, passed);
            // Cells behind the first mirrors, and how many of those came before
            var free = new List<((int X, int Z) Cell, int Mirrors)>();
            int met = 0;
            foreach (var cell in passed)
                if (mirrors.Any(m => m.Cell == cell))
                    met++;
                else if (met > 0 && cell != (0, 1) && !free.Exists(f => f.Cell == cell))
                    free.Add((cell, met));
            if (free.Count < crystals || free[^1].Mirrors < 4)
                continue;
            // The last place always, and others from anywhere on the way
            var chosen = new List<(int X, int Z)> { free[^1].Cell };
            free.RemoveAt(free.Count - 1);
            while (chosen.Count < crystals)
            {
                int pick = dice.Next(free.Count);
                chosen.Add(free[pick].Cell);
                free.RemoveAt(pick);
            }
            // If too many ways to turn them were right, whatever way they stand in the beginning would be close to one of those.
            var marks = chosen.Select(c => new PuzzleStone(default, 0f, default, c)).ToArray();
            int right = 0, count = mirrors.Length;
            for (int n = 0; n < 1 << count; n++)
            {
                for (int i = 0; i < count; i++)
                    turned[i] = (byte)(n >> i & 1);
                right += Shine(lens, way, mirrors, marks, turned, null, null) ? 1 : 0;
            }
            if (right * (1 + count + count * (count - 1) / 2) > (1 << count) * 0.7f)
                continue;
            return (lens, way, [.. mirrors.Select(m => m.Cell)], [.. chosen.OrderBy(Number)]);
        }
    }

    // --- Fire and water -------------------------------------------------------------------------

    /// <summary>What becomes of a bowl that fire or water gets to.</summary>
    public static Bowl After(Bowl bowl, Element with) => (bowl, with) switch
    {
        (Bowl.Ice, Element.Fire) => Bowl.Water,
        (Bowl.Empty, Element.Fire) => Bowl.Fire,
        (Bowl.Water, Element.Fire) => Bowl.Empty,
        (Bowl.Empty, Element.Water) => Bowl.Water,
        (Bowl.Fire, Element.Water) => Bowl.Empty,
        _ => bowl,
    };

    /// <summary>What must be in a bowl at the end. Its rune says so.</summary>
    public Bowl Wanted(int bowl) => Stones[bowl].Rune == Rune.Flame ? Bowl.Fire : Bowl.Water;
    /// <summary>What can be taken from a stone, or nothing.</summary>
    public Element Gives(int stone) => Puzzle != PuzzleKind.Elements || stone < StateCount ? Element.None : Stones[stone].Rune == Rune.Flame ? Element.Fire : Element.Water;
}
