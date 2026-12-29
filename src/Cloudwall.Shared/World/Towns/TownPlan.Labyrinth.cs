using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>A labyrinth of stone that takes up a whole island. Its paths wind around chambers, and what is worth finding is in its middle and where paths end.</summary>
public sealed partial class TownPlan
{
    /// <summary>How thick and how high its walls are. Nobody can climb over them.</summary>
    private const float WallThick = 0.9f, WallTall = 4.8f;
    /// <summary>How far walls stay from where people land.</summary>
    private const float LandingRoom = 5.5f;

    private void Labyrinth()
    {
        float start = AngleOf(_landing - Center), cell = _room > 40f ? 4.2f : 3.6f;
        var stone = _style.InStone;
        // Squares are counted from the middle, from -reach to reach, with the way in toward +Z. All arrays have one more on each side.
        int reach = (int)(_room / cell) + 1, wide = reach * 2 + 1;
        var frame = new Plot(Center, new Vector2(_room), start);
        float arrive = Vector2.Distance(_landing, Center);
        bool Inside(int x, int z)
        {
            var far = new Vector2(MathF.Abs(x) + 0.5f, MathF.Abs(z) + 0.5f) * cell;
            var near = Vector2.Max(new Vector2(MathF.Abs(x), MathF.Abs(z - arrive / cell)) * cell - new Vector2(cell / 2f), Vector2.Zero);
            return far.Length() < _room - 0.8f && near.Length() > LandingRoom;
        }
        int At(int x, int z) => (x + reach) * wide + z + reach;
        // Which chamber each square belongs to: 0 for none, and 1 for the one in the middle
        var chamber = new int[wide * wide];
        var been = new bool[wide * wide];
        // Whether one can go from a square toward +X, and toward +Z
        var open = new bool[wide * wide, 2];
        ref bool Between(int x, int z, int dx, int dz) => ref dx != 0 ? ref open[At(Math.Min(x, x + dx), z), 0] : ref open[At(x, Math.Min(z, z + dz)), 1];

        var chambers = new List<(int X, int Z)>();
        bool Carve(int x, int z)
        {
            for (int i = -2; i <= 2; i++)
                for (int k = -2; k <= 2; k++)
                    if (!Inside(x + i, z + k) && Math.Max(Math.Abs(i), Math.Abs(k)) < 2 || Math.Abs(x + i) < reach && Math.Abs(z + k) < reach && chamber[At(x + i, z + k)] != 0)
                        return false;
            chambers.Add((x, z));
            for (int i = -1; i <= 1; i++)
                for (int k = -1; k <= 1; k++)
                {
                    chamber[At(x + i, z + k)] = chambers.Count;
                    if (i < 1)
                        open[At(x + i, z + k), 0] = true;
                    if (k < 1)
                        open[At(x + i, z + k), 1] = true;
                }
            return true;
        }
        Carve(0, 0);
        for (int tries = 0, most = 1 + (int)(_room * _room / 650f); tries < 200 && chambers.Count < most; tries++)
            Carve(_dice.Next(wide - 4) - reach + 2, _dice.Next(wide - 4) - reach + 2);

        // Digs until every square can be reached. Only one way leads out of the middle, but several out of other chambers.
        var way = new Stack<(int X, int Z)>();
        void Enter(int x, int z)
        {
            int its = chamber[At(x, z)];
            been[At(x, z)] = true;
            way.Push((x, z));
            if (its == 0)
                return;
            var (mx, mz) = chambers[its - 1];
            for (int i = -1; i <= 1; i++)
                for (int k = -1; k <= 1; k++)
                    if (!been[At(mx + i, mz + k)])
                    {
                        been[At(mx + i, mz + k)] = true;
                        if (its > 1 && _dice.Next(3) == 0)
                            way.Push((mx + i, mz + k));
                    }
        }
        Enter(_dice.Next(3) - 1, -1);
        Span<(int X, int Z)> sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        Span<(int X, int Z)> free = stackalloc (int, int)[4];
        while (way.TryPeek(out var at))
        {
            int many = 0;
            foreach (var (dx, dz) in sides)
                if (Inside(at.X + dx, at.Z + dz) && !been[At(at.X + dx, at.Z + dz)])
                    free[many++] = (dx, dz);
            if (many == 0)
            {
                way.Pop();
                continue;
            }
            var (ax, az) = free[_dice.Next(many)];
            Between(at.X, at.Z, ax, az) = true;
            Enter(at.X + ax, at.Z + az);
        }
        var all = new List<(int X, int Z)>();
        for (int x = -reach; x <= reach; x++)
            for (int z = -reach; z <= reach; z++)
                if (been[At(x, z)])
                    all.Add((x, z));
        // A few more openings, so that there is more than one way
        for (int i = all.Count / 16; i > 0; i--)
        {
            var (x, z) = all[_dice.Next(all.Count)];
            var (dx, dz) = _dice.Next(2) == 0 ? (1, 0) : (0, 1);
            if (Inside(x + dx, z + dz) && been[At(x + dx, z + dz)] && chamber[At(x, z)] != 1 && chamber[At(x + dx, z + dz)] != 1)
                Between(x, z, dx, dz) = true;
        }
        // The way in is straight ahead of whoever lands.
        var door = all.Where(c => c.X == 0).MaxBy(c => c.Z);
        open[At(door.X, door.Z), 1] = true;

        var m = On(frame);
        Vector2 Where(float x, float z) => m.Place(new Vector3(x * cell, 0f, z * cell)) is var p ? new Vector2(p.X, p.Z) : default;
        bool Stands(int x, int z, int which) =>
            (been[At(x, z)] || (which == 0 ? x < reach && been[At(x + 1, z)] : z < reach && been[At(x, z + 1)])) && !open[At(x, z), which];
        // Walls that go on in a line are one.
        for (int which = 0; which < 2; which++)
            for (int i = -reach; i <= reach; i++)
                for (int k = -reach; k <= reach; k++)
                {
                    int from = k;
                    while (k <= reach && (which == 0 ? Stands(i, k, 0) : Stands(k, i, 1)))
                        k++;
                    if (k == from)
                        continue;
                    float middle = ((from + k - 1) / 2f) * cell, across = (i + 0.5f) * cell, length = (k - from) * cell + WallThick;
                    // Those that cross are not equally high, or both would flicker.
                    float tall = WallTall + which * 0.03f;
                    var (x, z) = which == 0 ? (across, middle) : (middle, across);
                    var (sx, sz) = which == 0 ? (WallThick, length) : (length, WallThick);
                    m.Box(x, -0.4f, z, sx, tall + 0.4f, sz, Stuff.Stone, stone.Rock);
                    m.Box(x, tall, z, sx + 0.24f, 0.22f, sz + 0.24f, Stuff.Carved, stone.Rock * 1.05f, solid: false);
                    _plots.Add(new Plot(Where(x / cell, z / cell), new Vector2(sx, sz) / 2f, start));
                }

        // Whatever is strewn about later may stand on a path, but not where it is narrowest, or there would be no way past it. Old ones stay as they are.
        foreach (var (x, z) in _lay != null ? all : [])
            for (int which = 0; which < 2; which++)
                if (open[At(x, z), which] && !(chamber[At(x, z)] is > 0 and var its && its == chamber[which == 0 ? At(x + 1, z) : At(x, z + 1)]))
                    _ways.Add(new Plot(Where(which == 0 ? x + 0.5f : x, which == 0 ? z : z + 0.5f), which == 0 ? new Vector2(0.5f, cell / 2f) : new Vector2(cell / 2f, 0.5f), start));

        // --- What is in it
        for (int s = -1; s <= 1; s += 2)
            Goods.Pole(m.Within(s * (cell / 2f + 0.2f), 0f, (door.Z + 0.5f) * cell + 0.9f), stone);
        _ways.Add(new Plot(Where(0f, door.Z + 0.5f), new Vector2(cell / 2f, 2f), start));
        Mason Room(float x, float z, float yaw = 0f) => m.Within(x * cell, 0f, z * cell, yaw);
        void Keep(float x, float z, float half) => _ways.Add(new Plot(Where(x, z), new Vector2(half), start));
        Square(Center, cell * 1.3f, Stuff.Cobbles, stone.Rock);
        Keep(0f, 0f, cell * 1.4f);
        Goods.Statue(Room(0f, 0f), stone);
        for (int s = -1; s <= 1; s += 2)
        {
            Prize(m, s * cell * 0.75f, 0f, 0f, -s * MathF.PI / 2f);
            Goods.Lamp(Room(s * 1.1f, 1.1f), stone);
        }
        for (int i = 1; i < chambers.Count; i++)
        {
            var (x, z) = chambers[i];
            Keep(x, z, cell * 1.4f);
            Furnish(Room(x, z, _dice.Next(4) * MathF.PI / 2f), stone, i == 1 ? _landmark : IslandLandmark.None, cell);
        }
        if (chambers.Count < 2)
            _landmark = IslandLandmark.None;
        // Where paths end there is something for whoever went that far.
        var ends = all.Where(c => chamber[At(c.X, c.Z)] == 0 && Exits(c.X, c.Z) == 1).ToList();
        int Exits(int x, int z) => (open[At(x, z), 0] ? 1 : 0) + (open[At(x, z), 1] ? 1 : 0) + (open[At(x - 1, z), 0] ? 1 : 0) + (open[At(x, z - 1), 1] ? 1 : 0);
        for (int found = 0, hidden = _far ? 5 : 2; ends.Count > 0; found++)
        {
            int pick = _dice.Next(ends.Count);
            var (x, z) = ends[pick];
            ends.RemoveAt(pick);
            // Looking at the only way out
            float yaw = open[At(x, z), 1] ? 0f : open[At(x, z), 0] ? MathF.PI / 2f : open[At(x, z - 1), 1] ? MathF.PI : -MathF.PI / 2f;
            var end = Room(x, z, yaw);
            if (found >= hidden && _dice.Next(3) == 0)
                continue;
            Keep(x, z, cell / 2f - 0.5f);
            if (found < hidden)
                Prize(end, 0f, 0f, -0.4f);
            else
                switch (_dice.Next(5))
                {
                    case 0: Goods.Lamp(end.Within(0f, 0f, -0.8f), stone); break;
                    case 1: Obelisk(end.Within(0f, 0f, -0.5f), stone); break;
                    case 2: Goods.Crates(end.Within(0f, 0f, -0.6f), _style, true); break;
                    case 3: Goods.Statue(end.Within(0f, 0f, -0.3f), stone); break;
                    default:
                        Goods.Barrel(end, -0.6f, -0.7f, _style);
                        Goods.Barrel(end, 0.5f, -0.8f, _style);
                        break;
                }
        }
    }

    /// <summary>What is in a chamber: what the whole island is remembered for, or something smaller.</summary>
    private void Furnish(Mason m, Style stone, IslandLandmark mark, float cell)
    {
        switch (mark)
        {
            case IslandLandmark.Colossus:
                Colossus(m.Within(0f, 0f, -1f), cell > 4f ? 2.7f : 2.2f, stone);
                return;
            case IslandLandmark.Beacon:
                Tower.Build(Whole(m), 8, 3.5f, _far ? 7 : 5, [new(0, 0)], stone with { Crown = Kit.Beacon }, stairs: true, pointed: true, chest: true);
                return;
            case IslandLandmark.Spring:
                Pool(Whole(m), stone);
                _spring = m.Place(Vector3.Zero) is var at ? new Vector2(at.X, at.Z) : default;
                return;
            case IslandLandmark.Circle:
                Circle(m, 3.5f, stone with { Accent = Vector3.Max(stone.Accent, new Vector3(0.25f)) });
                return;
        }
        switch (_dice.Next(5))
        {
            case 0:
                Fire(m.Place(Vector3.Zero) is var hearth ? new Vector2(hearth.X, hearth.Z) : default, 1.2f);
                break;
            case 1:
                Goods.Fountain(m, stone);
                break;
            case 2:
                Goods.Well(m, stone);
                break;
            case 3:
                // Four stones around a chest
                for (int i = 0; i < 4; i++)
                    Obelisk(m.Within((i % 2 * 2 - 1) * cell * 0.8f, 0f, (i / 2 * 2 - 1) * cell * 0.8f), stone);
                Prize(m, 0f, 0f, 0f);
                break;
            default:
                Goods.Flowers(m, cell * 1.7f, cell * 1.7f, _style, _dice.Between(0f, 1f));
                break;
        }
    }
}
