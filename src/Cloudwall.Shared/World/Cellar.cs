using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.World;

/// <summary>
/// A hatch in the ground with stairs down (toward +Z) to a buried room. X and Z are the near-left
/// corner of the opening and Height is the leveled ground around it.
/// </summary>
/// <param name="Margin">How much further than the room the ground is leveled on both sides. Cellars from older saves have none.</param>
public readonly record struct Cellar(uint Id, int X, int Z, float Height, int Margin = 1)
{
    public const int OpeningWidth = 2, OpeningLength = 5, RoomLength = 6;
    public const float FloorDepth = 3.5f, CeilingDepth = 0.9f;
    private const int Steps = 10;
    private const float Wall = 0.3f;
    private const int HalfRoom = 3;

    // Ground that is leveled for the cellar and can't be dug afterward. Wide enough for whole foundations over the room.
    public int MinX => X - HalfRoom - Margin;
    public int MaxX => X + OpeningWidth + HalfRoom + Margin;
    public int MinZ => Z - 1;
    public int MaxZ => Z + OpeningLength + RoomLength + 1;

    public bool Covers(int x, int z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
    public bool Overlaps(in Cellar o) => MinX <= o.MaxX && MaxX >= o.MinX && MinZ <= o.MaxZ && MaxZ >= o.MinZ;

    /// <summary>Whether the buried room, with its walls, is below a point. The stairs are not part of it.</summary>
    public bool RoomBelow(float x, float z) => MathF.Abs(x - X - OpeningWidth / 2f) < HalfRoom + Wall
        && z > Z + OpeningLength - Wall && z < Z + OpeningLength + RoomLength + Wall;

    /// <summary>
    /// Ground points to remove. Removing a point removes the four squares touching it, so one row
    /// down the middle opens a gap two meters wide.
    /// </summary>
    public IEnumerable<(int X, int Z)> Holes()
    {
        for (int z = Z + 1; z < Z + OpeningLength; z++)
            yield return (X + 1, z);
    }

    /// <summary>All the space it takes up below ground, walls included: the way down and the room.</summary>
    public IEnumerable<(Vector3 Center, Vector3 Size)> Space()
    {
        float cx = X + OpeningWidth / 2f, wide = 2f * Wall;
        yield return (new(cx, Height - FloorDepth / 2f, Z + OpeningLength / 2f), new(OpeningWidth + wide, FloorDepth + wide, OpeningLength + wide));
        float top = Height - CeilingDepth + Wall, bottom = Height - FloorDepth - Wall;
        yield return (new(cx, (top + bottom) / 2f, Z + OpeningLength + RoomLength / 2f), new(2f * HalfRoom + wide, top - bottom, RoomLength + wide));
    }

    /// <summary>How far a point is from the leveled ground, on the map.</summary>
    public float DistanceTo(float x, float z) =>
        new Vector2(MathF.Max(MathF.Max(MinX - x, x - MaxX), 0f), MathF.Max(MathF.Max(MinZ - z, z - MaxZ), 0f)).Length();

    /// <summary>The solid parts as centers and sizes, without those of the tunnels.</summary>
    /// <param name="dug">The blocks around it that were dug out. Where stairs lead down to them, a wall is open.</param>
    public IEnumerable<(Vector3 Center, Vector3 Size)> Boxes(IReadOnlySet<RockCell> dug)
    {
        float floor = Height - FloorDepth, cx = X + OpeningWidth / 2f;
        float roomZ = Z + OpeningLength, roomEnd = roomZ + RoomLength, half = HalfRoom;
        (Vector3, Vector3) Box(float x0, float x1, float y0, float y1, float z0, float z1) =>
            (new((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), new(x1 - x0, y1 - y0, z1 - z0));

        for (int i = 0; i < Steps; i++)
        {
            float run = OpeningLength / (float)Steps;
            yield return Box(X, X + OpeningWidth, floor - Wall, Height - (i + 1) * FloorDepth / Steps, Z + i * run, Z + (i + 1) * run);
        }
        // Stairwell sides and the wall behind the first step
        yield return Box(X - Wall, X, floor - Wall, Height, Z, roomZ);
        yield return Box(X + OpeningWidth, X + OpeningWidth + Wall, floor - Wall, Height, Z, roomZ);
        yield return Box(X - Wall, X + OpeningWidth + Wall, floor - Wall, Height, Z - Wall, Z);
        // Room: floor, ceiling, sides, far end, and the near end either side of the stairs
        yield return Box(cx - half, cx + half, floor - Wall, floor, roomZ, roomEnd);
        yield return Box(cx - half, cx + half, Height - CeilingDepth, Height - CeilingDepth + Wall, roomZ, roomEnd);
        float middle = (roomZ + roomEnd) / 2f, low = floor - Wall, top = Height - CeilingDepth + Wall;
        for (sbyte i = 0; i < 2; i++)
        {
            float from = i == 0 ? roomZ - Wall : middle, to = i == 0 ? middle : roomEnd + Wall;
            if (!dug.Contains(new RockCell(-1, i)))
                yield return Box(cx - half - Wall, cx - half, low, top, from, to);
            if (!dug.Contains(new RockCell(2, i)))
                yield return Box(cx + half, cx + half + Wall, low, top, from, to);
            if (!dug.Contains(new RockCell(i, 2)))
                yield return Box(i == 0 ? cx - half : cx, i == 0 ? cx : cx + half, low, top, roomEnd, roomEnd + Wall);
        }
        yield return Box(cx - half, X, floor - Wall, Height - CeilingDepth + Wall, roomZ - Wall, roomZ);
        yield return Box(X + OpeningWidth, cx + half, floor - Wall, Height - CeilingDepth + Wall, roomZ - Wall, roomZ);
        // Above the doorway, up to the surface
        yield return Box(X, X + OpeningWidth, Height - CeilingDepth, Height - 0.02f, roomZ, roomZ + Wall);
    }

    public void Write(PacketWriter w)
    {
        w.UInt32(Id);
        w.UInt32((uint)X);
        w.UInt32((uint)Z);
        w.Single(Height);
        w.Byte((byte)Margin);
    }

    public static Cellar Read(ref PacketReader r) => new(r.UInt32(), (int)r.UInt32(), (int)r.UInt32(), r.Single(), r.Byte());
}
