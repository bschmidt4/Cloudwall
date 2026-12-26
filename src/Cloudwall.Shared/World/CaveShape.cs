using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>
/// The rough walls, floor and ceiling of a natural cave. It is laid out in the same blocks as tunnels, but every point is
/// pushed aside a little. Server and client build the same one, because it is solid.
/// </summary>
public sealed class CaveShape
{
    /// <summary>How far points are pushed to the side at most.</summary>
    public const float Sideways = 0.5f;

    private readonly Cellar _cave;
    private readonly Noise _x, _y, _z;
    private readonly List<Vector3> _corners = [];

    /// <summary>The corners of its triangles, three for each, clockwise from inside.</summary>
    public IReadOnlyList<Vector3> Corners => _corners;

    public CaveShape(in Cellar cave, IReadOnlySet<RockCell> dug)
    {
        _cave = cave;
        (_x, _y, _z) = (new Noise(cave.Cave), new Noise(cave.Cave + 1), new Noise(cave.Cave + 2));
        Mouth(dug);
        foreach (var cell in dug.OrderBy(c => c.X).ThenBy(c => c.Z))
            Block(cell, dug);
    }

    /// <summary>The boulders around the mouth, by which it is found from far away. They lie on the ground, above the room.</summary>
    public static IEnumerable<(Vector3 Center, float Radius)> Boulders(Cellar cave)
    {
        const float sunk = 0.35f;
        var random = new Noise(cave.Cave + 3);
        float left = cave.X, right = cave.X + cave.Width, end = cave.Z + Cellar.OpeningLength;
        (Vector3, float) Boulder(int i, float x, float z, float dx, float dz, float least)
        {
            float r = least + MathF.Abs(random.At(i, 0)) * 0.6f;
            return (new Vector3(x + dx * (r + 0.1f), cave.Height + r - sunk, z + dz * (r + 0.1f)), r);
        }
        yield return Boulder(0, left + 0.9f, end, 0f, 1f, 1.5f);
        yield return Boulder(1, right - 0.7f, end, 0f, 1f, 1.1f);
        yield return Boulder(2, left, end - 0.8f, -1f, 0f, 1.2f);
        yield return Boulder(3, right, end - 1.1f, 1f, 0f, 1.4f);
        yield return Boulder(4, left, cave.Z + 1.2f, -1f, 0f, 0.6f);
        yield return Boulder(5, right, cave.Z + 0.8f, 1f, 0f, 0.5f);
    }

    /// <summary>Where a point of a smooth cave ends up in this one.</summary>
    /// <param name="up">From 0 on the floor to 1 at the ceiling. Floors stay fairly even, or nobody could walk on them.</param>
    public Vector3 Shift(Vector3 p, float up)
    {
        // It has to meet the ground around its mouth exactly.
        float rough = Math.Clamp((_cave.Height - p.Y) / 1.5f, 0f, 1f);
        // Surfaces that are cut up differently meet at the sides of the doorway, so those stay straight.
        if (MathF.Abs(p.Z - _cave.Z - Cellar.OpeningLength) < 0.01f && (MathF.Abs(p.X - _cave.X) < 0.01f || MathF.Abs(p.X - _cave.X - _cave.Width) < 0.01f))
            rough = 0f;
        float a = p.X * 0.37f + p.Y * 0.61f, b = p.Z * 0.37f - p.Y * 0.43f;
        // Pushed together sideways, slopes would become too steep to walk up.
        float aside = Sideways * MathF.Min(1f, 0.15f + up * 1.5f);
        var moved = p + new Vector3(_x.At(a, b) * aside, _y.At(a, b) * (0.08f + 0.37f * up), _z.At(a, b) * aside) * rough;
        // Rounding absorbs tiny differences between processors.
        static float Snap(float v) => MathF.Round(v * 256f) / 256f;
        return new Vector3(Snap(moved.X), Snap(moved.Y), Snap(moved.Z));
    }

    /// <summary>Adds a surface between four corners, given all the way around, cut into smaller pieces and seen from a point inside.</summary>
    private void Surface((Vector3 At, float Up) a, (Vector3 At, float Up) b, (Vector3 At, float Up) c, (Vector3 At, float Up) d, Vector3 inside)
    {
        // Neighbors have edges of the same length, so their points meet.
        int across = Math.Max(1, (int)MathF.Round(new Vector2(b.At.X - a.At.X, b.At.Z - a.At.Z).Length()));
        int along = Math.Max(1, (int)MathF.Round(MathF.Max(new Vector2(d.At.X - a.At.X, d.At.Z - a.At.Z).Length(), MathF.Max(MathF.Abs(d.At.Y - a.At.Y), MathF.Abs(c.At.Y - b.At.Y)))));
        Vector3 At(int i, int k)
        {
            float u = i / (float)across, v = k / (float)along;
            return Shift(Vector3.Lerp(Vector3.Lerp(a.At, b.At, u), Vector3.Lerp(d.At, c.At, u), v), float.Lerp(float.Lerp(a.Up, b.Up, u), float.Lerp(d.Up, c.Up, u), v));
        }
        bool flip = Vector3.Dot(Vector3.Cross(b.At - a.At + (c.At - d.At), d.At - a.At + (c.At - b.At)), inside - (a.At + b.At + c.At + d.At) / 4f) > 0f;
        for (int k = 0; k < along; k++)
            for (int i = 0; i < across; i++)
            {
                Vector3 p = At(i, k), q = At(i + 1, k), r = At(i + 1, k + 1), s = At(i, k + 1);
                Triangle(p, q, r, flip);
                Triangle(p, r, s, flip);
            }
    }

    private void Triangle(Vector3 a, Vector3 b, Vector3 c, bool flip)
    {
        if (Vector3.Cross(b - a, c - a).LengthSquared() < 1e-8f)
            return;
        _corners.Add(a);
        _corners.Add(flip ? c : b);
        _corners.Add(flip ? b : c);
    }

    /// <summary>The way down from the surface and the first room.</summary>
    private void Mouth(IReadOnlySet<RockCell> dug)
    {
        float top = _cave.Height, floor = top - Cellar.FloorDepth, ceiling = top - Cellar.CeilingDepth;
        float left = _cave.X, right = _cave.X + _cave.Width, start = _cave.Z, end = _cave.Z + Cellar.OpeningLength;
        Vector3 middle = new((left + right) / 2f, floor + 1.5f, (start + end) / 2f + 1f), room = new(middle.X, floor + 1.3f, end + Cellar.RoomLength / 2f);
        // A slope down, with a wall on both sides that begins at nothing
        Surface((new(left, top, start), 0f), (new(right, top, start), 0f), (new(right, floor, end), 0f), (new(left, floor, end), 0f), middle);
        foreach (float x in new[] { left, right })
            Surface((new(x, top, start), 0f), (new(x, floor, end), 0f), (new(x, top, end), 1f), (new(x, top, start), 0f), middle);
        // Above the way into the room, and beside it
        Surface((new(left, ceiling, end), 1f), (new(right, ceiling, end), 1f), (new(right, top, end), 1f), (new(left, top, end), 1f), middle);
        float x0 = Tunnels.CornerOf(_cave, default).X, x1 = x0 + Cellar.RoomLength;
        foreach (var (from, to) in new[] { (x0, left), (right, x1) })
            Surface((new(from, floor, end), 0f), (new(to, floor, end), 0f), (new(to, ceiling, end), 1f), (new(from, ceiling, end), 1f), room);
        for (sbyte cx = 0; cx < 2; cx++)
            for (sbyte cz = 0; cz < 2; cz++)
                Around(new RockCell(cx, cz), dug, Cellar.FloorDepth, Cellar.CeilingDepth, skip: cz == 0 ? 2 : -1);
    }

    private void Block(RockCell cell, IReadOnlySet<RockCell> dug) => Around(cell, dug, Tunnels.FloorDepth, Tunnels.CeilingDepth, skip: -1);

    /// <summary>Floor, ceiling and those walls that are not open.</summary>
    private void Around(RockCell cell, IReadOnlySet<RockCell> dug, float floorDepth, float ceilingDepth, int skip)
    {
        var corner = Tunnels.CornerOf(_cave, cell);
        const float size = Tunnels.Size;
        // Stairs come down from the height of the room.
        float Drop(float x, float z) => !cell.IsStairs ? 0f : (Tunnels.FloorDepth - Cellar.FloorDepth) * (1f - cell.Down switch { 0 => size - x, 1 => x, _ => z } / size);
        (Vector3, float) Low(float x, float z) => (new(corner.X + x, _cave.Height - floorDepth + Drop(x, z), corner.Y + z), 0f);
        (Vector3, float) High(float x, float z) => (new(corner.X + x, _cave.Height - ceilingDepth + Drop(x, z), corner.Y + z), 1f);
        var inside = Tunnels.MiddleOf(_cave, cell) with { Y = _cave.Height - (floorDepth + ceilingDepth) / 2f + Drop(size / 2f, size / 2f) };
        Surface(Low(0, 0), Low(size, 0), Low(size, size), Low(0, size), inside);
        Surface(High(0, 0), High(size, 0), High(size, size), High(0, size), inside);
        for (int side = 0; side < 4; side++)
        {
            if (side == skip || Tunnels.Joined(cell, side, c => c.InRoom || dug.Contains(c)))
                continue;
            var (ax, az, bx, bz) = side switch { 0 => (0f, 0f, 0f, size), 1 => (size, 0f, size, size), 2 => (0f, 0f, size, 0f), _ => (0f, size, size, size) };
            Surface(Low(ax, az), Low(bx, bz), High(bx, bz), High(ax, az), inside);
        }
    }
}
