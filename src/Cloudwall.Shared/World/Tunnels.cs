using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>A block of rock beside a cellar, counted in blocks from the near-left corner of its room.</summary>
public readonly record struct RockCell(sbyte X, sbyte Z)
{
    /// <summary>How far tunnels could ever reach, in blocks.</summary>
    public const int Range = 40;
    public bool InRange => Math.Abs((int)X) <= Range && Math.Abs((int)Z) <= Range;
    public RockCell Next(int side) => side switch { 0 => this with { X = (sbyte)(X - 1) }, 1 => this with { X = (sbyte)(X + 1) }, 2 => this with { Z = (sbyte)(Z - 1) }, _ => this with { Z = (sbyte)(Z + 1) } };

    /// <summary>The room itself takes up two by two.</summary>
    public bool InRoom => X is 0 or 1 && Z is 0 or 1;
    /// <summary>The stairs down from the room go through the blocks right beside it.</summary>
    public bool IsStairs => (X is -1 or 2 && Z is 0 or 1) || (X is 0 or 1 && Z == 2);
    /// <summary>Rock that has to stay, or the stairs to the surface and those down from the room would have no walls.</summary>
    public bool Stays => X is >= -1 and <= 2 && Z is >= -2 and <= 2 && !InRoom && !IsStairs;
    /// <summary>For stairs, the side they lead down to.</summary>
    public int Down => X == -1 ? 0 : X == 2 ? 1 : 3;
}

/// <summary>What is known about a block of rock: that it was dug out, or how much stone it still holds.</summary>
/// <param name="Left">From 0 when it is used up to <see cref="Full"/>, or null for a dug one.</param>
public readonly record struct RockState(byte? Left)
{
    public const byte Full = 10;
    public static readonly RockState Dug = new(null);
    public bool Open => Left == null;
}

/// <summary>
/// The shape of tunnels. They lie so far down that foundations don't reach them, so stairs lead down to them from the room.
/// </summary>
public static class Tunnels
{
    public const float Size = 3f;
    /// <summary>How far below the ground at the hatch their floor and ceiling are.</summary>
    public const float FloorDepth = 5.6f, CeilingDepth = 3f;
    private const float Tall = FloorDepth - CeilingDepth;
    public const float Wall = 0.3f;
    private const int Steps = 6;
    /// <summary>How much ground has to stay on top of the ceiling.</summary>
    private const float Cover = 0.6f;

    /// <summary>The corner of a block with the lowest X and Z, on the map.</summary>
    public static Vector2 CornerOf(in Cellar c, RockCell cell) => new(c.RoomX + cell.X * Size, c.Z + Cellar.OpeningLength + cell.Z * Size);

    public static Vector3 MiddleOf(in Cellar c, RockCell cell) =>
        new(CornerOf(c, cell).X + Size / 2f, c.Height - (FloorDepth + CeilingDepth) / 2f, CornerOf(c, cell).Y + Size / 2f);

    public static RockCell? CellAt(in Cellar c, float x, float z)
    {
        float cx = MathF.Floor((x - c.RoomX) / Size), cz = MathF.Floor((z - c.Z - Cellar.OpeningLength) / Size);
        return MathF.Abs(cx) <= RockCell.Range && MathF.Abs(cz) <= RockCell.Range ? new RockCell((sbyte)cx, (sbyte)cz) : null;
    }

    /// <summary>The ground above must stay at least this high.</summary>
    public static float LeastGround(in Cellar c, RockCell cell) => cell.IsStairs ? c.Height - Cellar.CeilingDepth + Cover : c.Height - CeilingDepth + c.Rim + Cover;

    /// <summary>The top of the ceiling, which nothing built may reach below.</summary>
    public static float RoofOf(in Cellar c, RockCell cell) => c.Height - (cell.IsStairs || cell.InRoom ? Cellar.CeilingDepth : CeilingDepth) + c.Rim;

    /// <summary>All the space a block takes up once it is dug, walls included.</summary>
    public static (Vector3 Center, Vector3 Size) SpaceOf(in Cellar c, RockCell cell)
    {
        float top = RoofOf(c, cell), bottom = c.Height - FloorDepth - c.Rim;
        return (MiddleOf(c, cell) with { Y = (top + bottom) / 2f }, new Vector3(Size + 2f * c.Rim, top - bottom, Size + 2f * c.Rim));
    }

    /// <summary>Whether someone can walk from one block to the one beside it.</summary>
    public static bool Joined(RockCell a, int side, Func<RockCell, bool> open)
    {
        var b = a.Next(side);
        if (!open(a) || !open(b))
            return false;
        // Stairs have walls beside them, except where two lie next to each other.
        if (a.IsStairs && b.IsStairs)
            return a.Down == b.Down;
        if (a.IsStairs)
            return b.InRoom || side == a.Down;
        if (b.IsStairs)
            return a.InRoom || side == (b.Down ^ 1);
        return true;
    }

    /// <summary>The solid parts around everything that was dug, as centers and sizes.</summary>
    public static IEnumerable<(Vector3 Center, Vector3 Size)> Boxes(Cellar c, IReadOnlyCollection<RockCell> dug)
    {
        var all = dug as IReadOnlySet<RockCell> ?? dug.ToHashSet();
        bool Open(RockCell cell) => cell.InRoom || all.Contains(cell);
        float low = c.Height - FloorDepth - Wall;
        foreach (var cell in dug)
        {
            var corner = CornerOf(c, cell);
            // Measured from the corner, and from the bottom of the floor
            (Vector3, Vector3) Box(float x0, float x1, float y0, float y1, float z0, float z1) =>
                (new(corner.X + (x0 + x1) / 2f, low + (y0 + y1) / 2f, corner.Y + (z0 + z1) / 2f), new(x1 - x0, y1 - y0, z1 - z0));
            // Between two distances from one side of the block, all the way across it
            (Vector3, Vector3) Slab(int side, float near, float far, float y0, float y1) => side switch
            {
                0 => Box(near, far, y0, y1, 0f, Size),
                1 => Box(Size - far, Size - near, y0, y1, 0f, Size),
                2 => Box(0f, Size, y0, y1, near, far),
                _ => Box(0f, Size, y0, y1, Size - far, Size - near),
            };
            float top = RoofOf(c, cell) - low;
            if (cell.IsStairs)
            {
                int up = cell.Down ^ 1;
                const float run = Size / Steps, rise = (FloorDepth - Cellar.FloorDepth) / Steps;
                for (int i = 0; i < Steps; i++)
                {
                    float floor = Wall + (Steps - 1 - i) * rise;
                    yield return Slab(up, i * run, (i + 1) * run, 0f, floor);
                    yield return Slab(up, i * run, (i + 1) * run, floor + Tall, top);
                }
                // Below the edge of the floor of the room
                yield return Slab(up, -Wall, 0f, 0f, FloorDepth - Cellar.FloorDepth + Wall);
            }
            else
            {
                yield return Box(0f, Size, 0f, Wall, 0f, Size);
                yield return Box(0f, Size, Wall + Tall, top, 0f, Size);
            }
            for (int side = 0; side < 4; side++)
                if (!Joined(cell, side, Open))
                    yield return Slab(side, -Wall, 0f, 0f, top);
        }
    }
}
