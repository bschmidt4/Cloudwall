using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>Camps, graveyards, gardens, arenas and academies, and what stands out on an island whatever it is.</summary>
public sealed partial class TownPlan
{
    /// <summary>Chests that are there in any case, because everything around them is about them.</summary>
    private readonly List<ChestSpot> _prizes = [];
    /// <summary>Where houses are, for whoever wants to do something to them.</summary>
    private readonly List<(Plot Plot, int Floors)> _homes = [];
    private IslandLandmark _landmark;
    private bool _beset;
    private Vector2? _spring;

    private void Prize(Mason m, float x, float y, float z, float yaw = 0f) => _prizes.Add(new ChestSpot(m.Place(new Vector3(x, y, z)), m.Facing + yaw));

    // --- Camps ----------------------------------------------------------------------------------

    /// <summary>Tents and wagons in rings around a fire. The largest tent is across from where people arrive.</summary>
    private void Camp()
    {
        float start = Start, square = Math.Clamp(_room * 0.24f, 6f, 9.5f);
        _ways.Add(new Plot(Center, new Vector2(square * 0.9f), start));
        Arrive(Center + Toward(start) * square * 0.85f, Toward(start), 3f, 0.12f);
        // No two tents have the same color. Where the place is known for one, some are light or like roofs would be.
        Style Hers() => _style.Strict ? _style.Next(ref _dice) is var hers && _dice.Next(5) is var way && way < 2 ? hers with { Accent = Vector3.Min(way == 0 ? hers.RoofTint * 0.6f : hers.WallTint * 0.85f, Vector3.One) } : hers : _style with { Accent = Style.Hue(_dice.Between(0f, 1f), 0.75f, 0.95f) };
        bool Pitch(float reach, float angle, float far, bool chest)
        {
            var at = Center + Toward(angle) * (far + reach);
            var plot = new Plot(at, new Vector2(reach * 1.08f), ToMiddle(at));
            var door = new Plot(at + Toward(plot.Yaw) * (reach * 1.08f + 0.7f), new Vector2(0.9f, 0.65f), plot.Yaw);
            if (_plots.Exists(p => p.Meets(door, 0f)) || !Take(plot, 1f))
                return false;
            _ways.Add(door);
            Tent.Round(On(plot), reach, Hers(), chest);
            _houses++;
            return true;
        }
        for (int i = 0; i < 8 && !Pitch(_room > 34f ? 5f : 4.2f, start + MathF.PI + (i + 1) / 2 * (i % 2 == 0 ? 0.12f : -0.12f), square + 0.8f, true); i++) { }
        for (int i = 0; i < (_crafted ? 400 : 200) && _lay != null && _houses == 0; i++)
        {
            _house = _steep = i >= 200;
            Pitch(_dice.Between(2.7f, 4f), _dice.Between(0f, MathF.Tau), _dice.Between(square + 0.8f, _room - 5f), true);
        }
        _house = _steep = false;
        Raise(start);
        for (float ring = square + 0.8f; ring < _room - 6f; ring += 9.5f)
            for (float angle = _dice.Between(0f, 1f), end = angle + MathF.Tau; angle < end;)
            {
                float turn = angle, far = ring + _dice.Between(0f, 1.6f);
                bool done = _dice.Next(5) switch
                {
                    0 or 1 => Pitch(_dice.Between(2.7f, 3.9f), turn, far, true),
                    2 => Along(new Vector2(1.55f, 2.7f), 2.7f, m =>
                    {
                        var wagon = m.Show(Kit.Wagon, Hers());
                        wagon.Box(0f, 0.8f, 0f, 2.1f, 2.4f, 3.8f, Stuff.Planks, _style.Accent);
                        for (int s = -1; s <= 1; s += 2)
                            wagon.Box(0f, 0f, s * 1.2f, 2.1f, 0.8f, 0.9f, Stuff.Timber, _style.Wood);
                    }),
                    _ => Along(new Vector2(1.7f, 1.9f), 1.9f, m => Tent.Small(m, Hers())),
                };
                angle += (done ? 5.2f : 1.5f) / (ring + 2f);
                bool Along(Vector2 half, float deep, Action<Mason> build)
                {
                    var plot = new Plot(Center + Toward(turn) * (far + deep), half, turn + MathF.PI);
                    if (!Take(plot, 1f))
                        return false;
                    build(On(plot));
                    return true;
                }
            }
        Square(Center, square, Stuff.Soil, new Vector3(1.25f));
        Pave(Stuff.Soil, new Vector3(1.2f));
        Fire(Center, 1.5f);
        for (int i = 0; i < 6; i++)
        {
            float angle = start + (i + 0.5f) * MathF.Tau / 6f;
            On(new Plot(Center + Toward(angle) * 3f, default, angle)).Show(Kit.Log, _style).Box(0f, 0f, 0f, 1.7f, 0.42f, 0.4f, Stuff.Timber, _style.Wood);
        }
        for (int i = 0; i < 2; i++)
        {
            float angle = start + (i == 0 ? 1.3f : -1.3f);
            Stall(new Plot(Center + Toward(angle) * square * 0.76f, new Vector2(1.7f, 1.4f), angle + MathF.PI));
        }
        for (int i = (int)(_room * 0.5f); i > 0; i--)
            switch (_dice.Next(6))
            {
                case 0: Scatter(new Vector2(1f, 0.6f), 0.4f, m => Goods.Crates(m, _style, true), 10); break;
                case 1: Scatter(new Vector2(0.6f), 0.4f, m => Goods.Barrel(m, 0f, 0f, _style), 10); break;
                case 2: Scatter(new Vector2(1f, 2.7f), 0.5f, m => Goods.Cart(m, _style), 10); break;
                case 3: Scatter(new Vector2(0.5f), 0.6f, m => Goods.Pole(m, Hers()), 10, faces: ToMiddle); break;
                case 4: Scatter(new Vector2(1.1f, 0.6f), 0.4f, m => Goods.Woodpile(m, _style), 10); break;
                default: Tree(1.5f); break;
            }
        // A place for horses
        Scatter(new Vector2(4f, 3f), 1f, m => { Goods.Pen(m, 8f, 6f, _style); Goods.Haystack(m.Within(-1.8f, 0f, -1f)); }, 30, 0.4f, faces: ToMiddle);
    }

    private void Fire(Vector2 at, float size)
    {
        var m = On(new Plot(at, default, _dice.Between(0f, MathF.Tau)), 0f);
        m.Show(Kit.Campfire, _style, size: new Vector3(size)).Drum(0f, 0f, 0f, 1.7f * size, 0.5f, Stuff.Stone, _style.Rock);
        _yard.Fires.Add((m.Place(new Vector3(0f, 1.6f, 0f)), 18f));
    }

    // --- Graves ---------------------------------------------------------------------------------

    /// <summary>A chapel at the end of a road, and rows of graves behind low fences. The rich have small temples of their own.</summary>
    private void Graveyard()
    {
        float start = Start;
        var ahead = Toward(start);
        var stone = _style.InStone;
        for (int tries = 0; tries < 12; tries++)
            if (TryHouse(HouseRule.Chapel with { Wide = (8f, tries < 6 ? 12f : 9f) }, stone, half => new Plot(Center - ahead * (_room * 0.94f - half.Y - tries * 0.5f), half, start), 1f))
                break;
        var end = _homes.Count > 0 ? _homes[0].Plot is var chapel ? chapel.At + ahead * (chapel.Half.Y + 1f) : default : Center;
        Arrive(end, ahead, 3f, 0.1f);
        float middle = MathF.Min(5f, _room * 0.18f);
        _ways.Add(new Plot(Center, new Vector2(middle * 0.9f), start));
        Raise(start);
        for (int i = 0; i < (_far ? 2 : 1); i++)
            for (int tries = 0; tries < 40; tries++)
            {
                var at = Center + Toward(start + _dice.Between(-1.4f, 1.4f)) * _room * _dice.Between(0.5f, 0.85f);
                if (TryHouse(HouseRule.Cottage, half => new Plot(at, half, ToMiddle(at)), 1.5f))
                    break;
            }
        int tombs = 1 + (int)(_room / 15f);
        for (int i = 0; i < tombs; i++)
            Scatter(new Vector2(3.4f, 4.2f), 1.2f, m => Temple(m, new Vector2(6f, 7.6f), stone, chest: true), 60, 0.3f, faces: ToMiddle);
        for (int i = _crafted ? 34 : 0; i < 40; i++)
        {
            int across = 2 + _dice.Next(4), along = 2 + _dice.Next(3);
            bool fenced = _dice.Next(3) == 0;
            var half = new Vector2(across * 0.9f + 0.5f, along * 1.45f + 0.4f);
            // They all look the same way.
            Scatter(half, 0.8f, m =>
            {
                for (int x = 0; x < across; x++)
                    for (int z = 0; z < along; z++)
                    {
                        if (m.Its.Dice.Next(9) == 0)
                            continue;
                        var one = m.Within((x - (across - 1) / 2f) * 1.8f, 0f, (z - (along - 1) / 2f) * 2.9f, m.Its.Dice.Between(-0.06f, 0.06f));
                        if (m.Its.Dice.Next(3) == 0)
                            one.Within(0f, 0f, -0.85f).Show(Kit.Tombstone, stone, tall: 0.8f).Box(0f, -0.2f, 0f, 0.75f, 1.35f, 0.25f, Stuff.Carved, stone.Rock);
                        else
                            one.Show(Kit.Grave, stone with { Accent = Style.Hue(m.Its.Dice.Between(0f, 1f), 0.7f, 1f) }, tall: 0.8f).Box(0f, -0.2f, -0.85f, 0.7f, 1.25f, 0.24f, Stuff.Carved, stone.Rock);
                    }
                if (fenced)
                    Goods.Pen(m, half.X * 2f, half.Y * 2f, _style);
            }, 4, 0.1f, faces: _ => start);
        }
        Square(Center, middle, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.9f);
        Obelisk(On(new Plot(Center, new Vector2(1f), start)), stone);
        foreach (var (from, to, wide) in _roads.ToList())
            for (int s = -1; s <= 1; s += 2)
            {
                var way = Vector2.Normalize(to - from);
                var at = Vector2.Lerp(from, to, 0.5f) + new Vector2(way.Y, -way.X) * s * (wide / 2f + 0.5f);
                if (Take(new Plot(at, new Vector2(0.2f), 0f), 0.05f))
                    Goods.Lamp(On(new Plot(at, new Vector2(0.3f), AngleOf(new Vector2(-way.Y, way.X)) + (s < 0 ? MathF.PI : 0f))), _style);
            }
        for (int i = (int)(_room * 0.5f); i > 0; i--)
            switch (_dice.Next(5))
            {
                case 0: Scatter(new Vector2(0.9f), 0.8f, m => Obelisk(m, stone), 10); break;
                case 1: Scatter(new Vector2(1.2f), 1f, m => Goods.Statue(m, stone), 10, faces: ToMiddle); break;
                case 2: Garden(); break;
                default: Tree(1.3f); break;
            }
    }

    private static void Obelisk(Mason m, Style style)
    {
        m = m.Show(Kit.Obelisk, style, tall: 3.6f);
        m.Box(0f, -0.4f, 0f, 1.5f, 0.6f, 1.5f, Stuff.Carved, style.Rock);
        m.Box(0f, 0.2f, 0f, 0.8f, 3.5f, 0.8f, Stuff.Carved, style.Rock);
    }

    // --- Gardens --------------------------------------------------------------------------------

    /// <summary>A maze of hedges with a chest in its middle, and a court with flowers, bushes in odd shapes and a house for whoever owns it.</summary>
    private void Gardens()
    {
        float start = Start, square = Math.Clamp(_room * 0.16f, 4.5f, 8f);
        Vector2 ahead = Toward(start), aside = new(ahead.Y, -ahead.X);
        var stone = _style.InStone;
        int cells = Math.Clamp((int)(_room * 0.85f / Cell) | 1, 7, 15);
        float half = cells * Cell / 2f + 0.4f;
        var maze = new Plot(Center - ahead * _room * 0.22f, new Vector2(half), start);
        _plots.Add(maze);
        var court = Center + ahead * _room * 0.42f;
        _ways.Add(new Plot(court, new Vector2(square * 0.92f), start));
        Arrive(court + ahead * square * 0.8f, ahead, 3.4f);
        Road(maze.At + ahead * half, court - ahead * square * 0.8f, 2.6f);
        Maze(On(maze), cells, stone);
        for (int i = 0; i < (_room > 34f ? 3 : 1); i++)
            for (int tries = 0; tries < 60; tries++)
            {
                var at = Center + Toward(start + (tries % 2 == 0 ? 1f : -1f) * _dice.Between(0.5f, 1.9f)) * _room * _dice.Between(0.6f, 0.86f);
                if (TryHouse(i == 0 && tries < 25 ? HouseRule.Manor with { Wing = 0f, Wide = (8f, 12f), Deep = (6.5f, 8f) } : HouseRule.Cottage, stone, size => new Plot(at, size, AngleOf(court - at)), 1f))
                    break;
            }
        Raise(start);
        for (int i = _room > 30f ? 3 : 2; i > 0; i--)
            Scatter(new Vector2(3.3f), 0.8f, m => Gazebo(m, stone), 60, 0.4f, faces: at => AngleOf(court - at));
        for (int s = -1; s <= 1; s += 2)
            for (float along = square + 1f; along < _room * 0.58f - 9f; along += 2.6f)
            {
                var at = court + ahead * along + aside * s * 2.5f;
                if (Take(new Plot(at, new Vector2(0.55f), start), 0.05f))
                    Bush(On(new Plot(at, new Vector2(0.55f), start)), stone);
            }
        Square(court, square, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        Goods.Fountain(On(new Plot(court, new Vector2(2.4f), start)), stone);
        for (int i = 0; i < 4; i++)
            Bed(new Plot(court + Toward(start + (i + 0.5f) * MathF.PI / 2f) * (square + 0.9f), new Vector2(2.2f, 0.6f), start + (i + 0.5f) * MathF.PI / 2f), 0.05f);
        for (int i = (int)(_room * 1.3f); i > 0; i--)
            switch (_dice.Next(8))
            {
                case 0: Scatter(new Vector2(1.2f), 0.8f, m => Goods.Statue(m, stone), 10, faces: ToMiddle); break;
                case 1 or 2: Scatter(new Vector2(0.55f), 0.7f, m => Bush(m, stone), 10); break;
                case 3 or 4: Tree(1.4f); break;
                default: Garden(); break;
            }
        _stands.Add((court + (ahead + aside) * square * 0.52f, start + 0.8f));
    }

    private static void Bush(Mason m, Style style) =>
        m.Show(m.Its.Dice.Next(2) == 0 ? Kit.Topiary : Kit.Topiary2, style).Box(0f, 0f, 0f, 0.7f, 2.4f, 0.7f, Stuff.Hedge);

    private static void Gazebo(Mason m, Style style)
    {
        m = m.Show(Kit.Gazebo, style, tall: 5f);
        m.Drum(0f, -0.4f, 0f, 6f, 0.6f, Stuff.Carved, style.Rock);
        for (int k = 0; k < 8; k++)
        {
            float a = (k + 0.5f) * MathF.Tau / 8f, b = k * MathF.Tau / 8f;
            m.Box(MathF.Sin(a) * 2.85f, 0.2f, MathF.Cos(a) * 2.85f, 0.32f, 2.7f, 0.32f, Stuff.Carved, style.Rock, a);
            if (k != 0)
                m.Box(MathF.Sin(b) * 2.64f, 0.2f, MathF.Cos(b) * 2.64f, 1.95f, 0.75f, 0.14f, Stuff.Carved, style.Rock, b);
        }
        m.Drum(0f, 2.75f, 0f, 6f, 0.4f, Stuff.Carved, style.Rock);
        m.Drum(0f, 3.1f, 0f, 5.6f, 1.6f, style.Roof, style.RoofTint);
    }

    /// <summary>How wide the paths of a maze are, from the middle of one hedge to that of the next.</summary>
    private const float Cell = 2.5f;

    /// <summary>Digs paths until each place can be reached, starting in the middle, and then opens a few more so that there is more than one way.</summary>
    /// <param name="cells">How many there are along each side. Odd.</param>
    private void Maze(Mason m, int cells, Style style)
    {
        const float thick = 0.7f, tall = 2.4f;
        int middle = cells / 2;
        // Whether there is a hedge on the right of each cell, and whether there is one before it
        var right = new bool[cells + 1, cells + 1];
        var front = new bool[cells + 1, cells + 1];
        // They are counted from 1, so that the outer hedges on the left and behind are those of the cells at 0.
        for (int i = 0; i <= cells; i++)
            for (int k = 1; k <= cells; k++)
                (right[i, k], front[k, i]) = (true, true);
        ref bool Between(int x, int z, int dx, int dz) => ref dx != 0 ? ref right[Math.Min(x, x + dx), z] : ref front[x, Math.Min(z, z + dz)];
        var been = new bool[cells + 2, cells + 2];
        var way = new Stack<(int X, int Z)>();
        // An open place in the middle
        for (int x = middle; x <= middle + 2; x++)
            for (int z = middle; z <= middle + 2; z++)
            {
                been[x, z] = true;
                if (x < middle + 2)
                    right[x, z] = false;
                if (z < middle + 2)
                    front[x, z] = false;
            }
        // One way leads out of it.
        way.Push((middle + 1, middle));
        (int, int)[] sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        while (way.TryPeek(out var at))
        {
            var open = sides.Where(s => at.X + s.Item1 is var x && at.Z + s.Item2 is var z && x >= 1 && z >= 1 && x <= cells && z <= cells && !been[x, z]).ToArray();
            if (open.Length == 0)
            {
                way.Pop();
                continue;
            }
            var (dx, dz) = open[_dice.Next(open.Length)];
            Between(at.X, at.Z, dx, dz) = false;
            been[at.X + dx, at.Z + dz] = true;
            way.Push((at.X + dx, at.Z + dz));
        }
        for (int i = cells * cells / 14; i > 0; i--)
            if (1 + _dice.Next(cells - 1) is var x && 1 + _dice.Next(cells) is var z && (x < middle - 1 || x > middle + 2 || z < middle - 1 || z > middle + 2))
                if (_dice.Next(2) == 0)
                    right[x, z] = false;
                else
                    front[z, x] = false;
        front[middle + 1, cells] = false;
        // Hedges that go on in a line are one.
        float Edge(int i) => (i - cells / 2f) * Cell;
        void Hedge(float a, float b, float across, bool along)
        {
            float mid = (a + b) / 2f, length = b - a + thick;
            m.Box(along ? across : mid, -0.3f, along ? mid : across, along ? thick : length, tall + 0.3f, along ? length : thick, Stuff.Hedge);
        }
        for (int i = 0; i <= cells; i++)
            for (int k = 1; k <= cells; k++)
            {
                int from = k;
                while (k <= cells && right[i, k])
                    k++;
                if (k > from)
                    Hedge(Edge(from - 1), Edge(k - 1), Edge(i), true);
            }
        for (int i = 0; i <= cells; i++)
            for (int k = 1; k <= cells; k++)
            {
                int from = k;
                while (k <= cells && front[k, i])
                    k++;
                if (k > from)
                    Hedge(Edge(from - 1), Edge(k - 1), Edge(i), false);
            }
        // The way in, and what everyone looks for
        for (int s = -1; s <= 1; s += 2)
            Goods.Pole(m.Within(s * (Cell / 2f + 0.1f), 0f, Edge(cells) + 0.05f), style);
        for (int i = 0; i < 4; i++)
            Bush(m.Within((i % 2 * 2 - 1) * 2.7f, 0f, (i / 2 * 2 - 1) * 2.7f), style);
        Goods.Statue(m.Within(0f, 0f, -0.9f), style);
        Prize(m, 0f, 0f, 0.95f);
        _squares.Add((new Vector2(m.Its.Middle.X, m.Its.Middle.Z), 2.5f));
    }

    // --- Arenas ---------------------------------------------------------------------------------

    /// <summary>A ring where people fight, with steps to sit on around it and a high wall behind them. Who fights there sleeps outside.</summary>
    private void Arena()
    {
        const int sides = 12;
        const float rise = 0.36f, deep = 0.9f;
        float start = Start, ring = Math.Clamp(_room * 0.28f, 6.5f, 13f);
        var ahead = Toward(start);
        var stone = _style.InStone;
        int tiers = _room > 34f ? 5 + _dice.Next(3) : 3;
        float back = ring + tiers * deep, wall = back + 0.35f, tall = tiers * rise + 2.7f, tan = MathF.Tan(MathF.PI / sides);
        var plot = new Plot(Center, new Vector2(wall + 0.6f), start);
        _plots.Add(plot);
        Arrive(Center + ahead * (wall + 0.5f), ahead, 3.6f);
        _ways.Add(new Plot(Center - ahead * (wall + 2f), new Vector2(1.8f, 1.4f), start));
        var m = On(Rounded(plot));
        (m.Its.Tall, m.Its.Half) = (tall + 0.5f, new Vector2(wall));
        for (int i = 0; i < sides; i++)
        {
            float a = i * MathF.Tau / sides;
            bool gate = i is 0 or sides / 2;
            for (int k = 0; k < tiers && !gate; k++)
                if (ring + (k + 0.5f) * deep is var far)
                    m.Within(MathF.Sin(a) * far, 0f, MathF.Cos(a) * far, a).Box(0f, -0.4f, 0f, 2f * (far + deep / 2f) * tan, 0.4f + (k + 1) * rise, deep, Stuff.Carved, stone.Rock * (k % 2 == 0 ? 1f : 0.9f));
            var on = m.Within(MathF.Sin(a) * wall, 0f, MathF.Cos(a) * wall, a);
            float half = (wall + 0.3f) * tan;
            on.Wall(half * 2f, -House.Deep, tall + House.Deep, 0.6f, stone.Wall, stone.WallTint, gate ? [new Mason.Gap(0f, MathF.Min(3.4f, half * 2f - 0.8f), 0f, House.Deep + 3.2f)] : []);
            on.Box(0f, tall, 0f, half * 2f + 0.2f, 0.3f, 0.95f, Stuff.Carved, stone.Rock);
            if (gate)
                on.Box(0f, tall + 0.3f, 0f, half * 1.6f, 1.1f, 0.7f, stone.Wall, stone.WallTint);
            else
            {
                // Arches that lead nowhere
                if (!m.Decays && half > 2.2f)
                    on.Show(Kit.Arch, stone, 0f, 0f, 0.3f, size: new Vector3(MathF.Min(1f, half / 2.5f), MathF.Min(1f, tall / 4.4f), 1f));
                Goods.Banner(on, 0f, tall - 0.2f, i % 2 == 0 ? 0.36f : -0.36f, 2.1f, stone);
            }
            Goods.Flag(on.Within(half, 0f, 0f), 0f, tall + 0.3f, 0f, stone);
        }
        // Walls beside both ways in, so that nobody falls off the seats
        for (int g = 0; g < 2; g++)
        {
            var way = m.Within(0f, 0f, 0f, g * MathF.PI);
            for (int s = -1; s <= 1; s += 2)
                way.Within(s * (ring * tan + 0.1f), 0f, 0f, s * MathF.PI / sides).Box(0f, -0.4f, (ring + back) / 2f / MathF.Cos(MathF.PI / sides), 0.35f, tiers * rise + 1f, tiers * deep, Stuff.Carved, stone.Rock);
        }
        // Whoever wins gets what is on the highest seats.
        float high = ring + (tiers - 0.5f) * deep;
        Prize(m.Within(-high, 0f, 0f, MathF.PI / 2f), 0f, tiers * rise, 0f);
        On(new Plot(Center, default, start + MathF.PI / 8f), 0f).Drum(0f, -0.3f, 0f, ring * 2.05f, 0.33f, Stuff.Adobe, new Vector3(0.98f, 0.8f, 0.55f), solid: false);
        _squares.Add((Center, ring * 0.9f));
        Raise(start);
        var due = new Queue<HouseRule>([HouseRule.Barracks, HouseRule.Tavern, HouseRule.Smithy, HouseRule.Barracks, HouseRule.House, HouseRule.Storehouse, HouseRule.House, HouseRule.Tavern, HouseRule.Barn, HouseRule.House, HouseRule.Townhouse, HouseRule.House]);
        for (int left = 3 + (int)((_room - 23f) / 3f); left > 0 && due.TryDequeue(out var rule); left--)
            for (int tries = 0; tries < 50; tries++)
            {
                var at = Center + Toward(_dice.Between(0f, MathF.Tau)) * _dice.Between(wall + 4f, _room - 3f);
                if (TryHouse(rule, _style, half => new Plot(at, half, ToMiddle(at)), 1.2f))
                    break;
            }
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        for (int i = 0; i < 3; i++)
            Scatter(new Vector2(1.8f, 1.5f), 0.8f, m =>
            {
                Goods.Stall(m, _style, sells: true);
                _stands.Add(Stand.Behind(m));
            }, 40, (wall + 2f) / _room, faces: ToMiddle);
        for (int i = (int)(_room * 0.35f); i > 0; i--)
            switch (_dice.Next(4))
            {
                case 0: Scatter(new Vector2(1.2f), 1f, m => Goods.Statue(m, stone), 12, 0.5f, faces: ToMiddle); break;
                case 1: Scatter(new Vector2(0.5f), 0.5f, m => Goods.Pole(m, stone), 12, 0.5f, faces: ToMiddle); break;
                case 2: Scatter(new Vector2(1f, 0.6f), 0.4f, m => Goods.Crates(m, _style, true), 12, 0.5f); break;
                default: Tree(1.4f); break;
            }
    }

    // --- Academies ------------------------------------------------------------------------------

    /// <summary>A library behind a court with a model of the sky, houses for those who learn, and towers from which they watch the stars.</summary>
    private void Academy()
    {
        float start = Start, square = Math.Clamp(_room * 0.2f, 4.8f, 9f);
        Vector2 ahead = Toward(start), aside = new(ahead.Y, -ahead.X);
        var stone = _style.InStone;
        if (stone.Crown == Kit.Spire)
            stone = stone with { Crown = Kit.Dome };
        var court = Center + ahead * _room * 0.06f;
        Arrive(court + ahead * square * 0.8f, ahead, 3.6f);
        _ways.Add(new Plot(court, new Vector2(square * 0.94f), start));
        for (int tries = 0; tries < 16; tries++)
            if (TryHouse(tries < 8 && _room > 28f ? HouseRule.Library : HouseRule.Library with { Wide = (8f, 10f), Deep = (6.5f, 7.5f) }, stone, half => new Plot(court - ahead * (square + half.Y + 0.8f + tries % 8 * 0.4f), half, start), 1f))
                break;
        for (int s = -1; s <= 1; s += 2)
            for (int tries = 0; tries < 10; tries++)
                if (TryHouse(HouseRule.Study, stone, half => new Plot(court + aside * s * (square + 1f + half.Y + tries * 0.5f), half, AngleOf(-aside * s)), 1f))
                    break;
        Raise(start);
        for (int i = Math.Clamp((int)(_room / 11f), 2, 5); i > 0; i--)
        {
            // Each has another height.
            float reach = _dice.Between(3.4f, 4.1f);
            int floors = 3 + _dice.Next(_far ? 6 : 4);
            for (int tries = 0; tries < 60; tries++)
            {
                var at = Center + Toward(_dice.Between(0f, MathF.Tau)) * _room * _dice.Between(0.5f, 0.86f);
                var plot = new Plot(at, new Vector2(reach + 0.4f), AngleOf(court - at));
                var door = new Plot(at + Toward(plot.Yaw) * (reach + 1.1f), new Vector2(0.95f, 0.65f), plot.Yaw);
                if (_plots.Exists(p => p.Meets(door, 0f)) || !Take(plot, 1.1f))
                    continue;
                _ways.Add(door);
                Tower.Build(On(plot), 8, reach, floors, [new(0, 0)], stone, stairs: true, pointed: true, chest: true);
                break;
            }
        }
        for (int i = (int)((_room - 20f) / 6f); i > 0; i--)
            for (int tries = 0; tries < 30; tries++)
            {
                var at = Center + Toward(_dice.Between(0f, MathF.Tau)) * _room * _dice.Between(0.5f, 0.88f);
                if (TryHouse(_dice.Next(3) == 0 ? HouseRule.Study : HouseRule.House, stone, half => new Plot(at, half, AngleOf(court - at)), 1.4f))
                    break;
            }
        Square(court, square, Stuff.Cobbles, stone.Rock);
        if (!_crafted)
            On(new Plot(court, default, start + MathF.PI / 8f), 0f).Drum(0f, -0.3f, 0f, square * 1.25f, 0.37f, Stuff.Carved, Vector3.Lerp(stone.Rock, stone.Accent, 0.4f), solid: false);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        Whole(On(new Plot(court, new Vector2(1.5f), start))).Show(Kit.Orrery, stone, tall: 3.4f).Drum(0f, -0.3f, 0f, 3f, 3.6f, Stuff.Carved, stone.Rock);
        for (int i = _room > 32f ? 3 : 2; i > 0; i--)
            Scatter(new Vector2(1.3f), 1f, m => m.Show(Kit.Telescope, stone, tall: 2.4f).Drum(0f, -0.3f, 0f, 2.2f, 1.9f, Stuff.Carved, stone.Rock), 40, 0.2f);
        for (int s = -1; s <= 1; s += 2)
            for (float along = square + 6f; along < _room * 0.9f; along += 10.6f)
                if (new Plot(court + ahead * along + aside * s * 3.4f, new Vector2(4.5f, 0.6f), start + MathF.PI / 2f) is var arches && Take(arches, 0.4f))
                    Arcade(On(arches), stone);
        for (int i = (int)(_room * 0.7f); i > 0; i--)
            switch (_dice.Next(6))
            {
                case 0: Scatter(new Vector2(1.2f), 0.9f, m => Goods.Statue(m, stone), 12, 0.2f, faces: ToMiddle); break;
                case 1: Scatter(new Vector2(0.55f), 0.7f, m => Bush(m, stone), 12); break;
                case 2 or 3: Garden(); break;
                default: Tree(1.4f); break;
            }
        _stands.Add((court + (ahead + aside) * square * 0.5f, start + 0.8f));
    }

    // --- One building ----------------------------------------------------------------------------

    /// <summary>A single building of any type, with a path to it. Often there is nothing else at all.</summary>
    private void Alone()
    {
        float start = Start;
        var ahead = Toward(start);
        int kind = _dice.Next(16);
        if (kind < 10)
        {
            var rule = Pick((HouseRule.Cottage, 5), (HouseRule.House, 4), (HouseRule.Tavern, 2), (HouseRule.Smithy, 2), (HouseRule.Chapel, 3), (HouseRule.Library, 2), (HouseRule.Study, 3), (HouseRule.Barn, 2), (HouseRule.Manor, 2), (HouseRule.Bakery, 1), (HouseRule.Barracks, 1), (HouseRule.Townhouse, 2), (HouseRule.Keep, 1));
            for (int tries = 0; tries < 40 && _houses == 0; tries++)
                TryHouse(tries < 20 ? rule : HouseRule.Cottage, half => new Plot(Center - ahead * MathF.Max(0f, _room - 1f - half.Length() - tries % 20 * 0.5f), half, start), 0f);
            // Wherever the ground lets one stand, then, even if that is steep
            _steep = true;
            for (int tries = 0; tries < 200 && _houses == 0; tries++)
            {
                var at = Center + _dice.InDisc(MathF.Max(1f, _room - 5f));
                TryHouse(HouseRule.Cottage, half => new Plot(at, half, start), 0f);
            }
            _steep = false;
            if (_houses == 0)
            {
                var last = new Plot(Center, new Vector2(4.4f), start);
                _plots.Add(last);
                _houses++;
                Tent.Round(On(last), 4f, _style, chest: true);
            }
        }
        else
        {
            var (plot, stone) = (new Plot(Center - ahead * (_room * 0.35f), new Vector2(kind < 13 ? 4.3f : kind < 15 ? 5.2f : 4.4f), start), _style.InStone);
            _plots.Add(plot);
            _houses++;
            if (kind < 13)
                Tower.Build(On(plot), 8, 3.7f, 2 + _dice.Next(_far ? 6 : 4), [new(0, 0)], stone, stairs: true, pointed: _dice.Next(4) != 0, chest: true);
            else if (kind < 15)
            {
                Tower.Mill(On(plot with { Yaw = start + MathF.PI }), _style);
                Prize(On(plot), _dice.Between(-3f, 3f), 0f, 6.4f);
                _ways.Add(new Plot(plot.At + ahead * 6.4f, new Vector2(3.8f, 0.8f), start));
            }
            else
                Tent.Round(On(plot), 4f, _style, chest: true);
        }
        var home = _plots[0];
        var door = home.At + ahead * (home.Half.Y + 3.2f);
        _squares.Add((door, 3f));
        _ways.Add(new Plot(door, new Vector2(2f, 2.6f), start));
        if (_dice.Next(3) != 0)
        {
            Arrive(home.At + ahead * (home.Half.Y + 0.2f), ahead, 2.4f, 0.1f);
            Pave(_dice.Next(2) == 0 ? Stuff.Soil : Stuff.Cobbles, _dice.Next(2) == 0 ? new Vector3(1.2f) : _style.Rock);
        }
        Raise(start);
        // Some have no corner for a chest inside. Then it is beside the door.
        if (_prizes.Count + _yard.Nooks.Count == 0)
        {
            var beside = new Plot(home.At + ahead * (home.Half.Y + 0.9f) + new Vector2(ahead.Y, -ahead.X) * MathF.Max(2f, home.Half.X * 0.7f), new Vector2(0.8f, 0.6f), start);
            _plots.Add(beside);
            Prize(On(beside), 0f, 0f, 0f);
        }
        for (int i = _dice.Next(3) == 0 ? 0 : 1 + _dice.Next(9); i > 0; i--)
            switch (_dice.Next(9))
            {
                case 0: Scatter(new Vector2(1.5f), 0.5f, m => Goods.Well(m, _style), 10); break;
                case 1 or 2: Garden(); break;
                case 3: Scatter(new Vector2(1.1f, 0.6f), 0.4f, m => Goods.Woodpile(m, _style), 10); break;
                case 4: Scatter(new Vector2(1.4f), 0.5f, Goods.Haystack, 10); break;
                case 5: Scatter(new Vector2(1.2f), 0.6f, m => Goods.Statue(m, _style.InStone), 10, faces: ToMiddle); break;
                case 6: Scatter(new Vector2(1f, 2.7f), 0.5f, m => Goods.Cart(m, _style), 10); break;
                default: Tree(1.2f); break;
            }
    }

    // --- What stands out ------------------------------------------------------------------------

    /// <summary>Finds a place for what one remembers of an island. Comes after what must be there, and before what fills the rest.</summary>
    private void Raise(float start)
    {
        if (_beset)
            Beset(start);
        // There must be room for houses, too.
        if (_beset && _room < 30f)
            _landmark = IslandLandmark.None;
        var stone = _style.InStone;
        var gem = stone with { Accent = Vector3.Max(stone.Accent, new Vector3(0.25f)) };
        bool found = _landmark switch
        {
            IslandLandmark.Colossus => MathF.Min(3.3f, _room * 0.07f) is var size && Scatter(new Vector2(1.25f, 1.25f) * size + new Vector2(0f, 1f), 1f, m => Colossus(m.Within(0f, 0f, -1f), size, stone), 200, 0.3f, faces: ToMiddle),
            IslandLandmark.Beacon => Scatter(new Vector2(4.2f), 1.3f, m => Tower.Build(Whole(m), 8, 3.7f, _far ? 8 : 6, [new(0, 0)], stone with { Crown = Kit.Beacon }, stairs: true, pointed: true, chest: true), 200, 0.35f, faces: ToMiddle),
            IslandLandmark.Spring => Scatter(new Vector2(3.4f), 1f, m =>
            {
                Pool(Whole(m), stone);
                _spring = new Vector2(m.Its.Middle.X, m.Its.Middle.Z);
            }, 200, 0.2f),
            IslandLandmark.Circle => Math.Clamp(_room * 0.12f, 3.6f, 5.6f) is var wide && Scatter(new Vector2(wide + 0.9f), 0.8f, m => Circle(m, wide, gem), 200, 0.25f, faces: ToMiddle),
            _ => true,
        };
        if (!found)
            _landmark = IslandLandmark.None;
    }

    /// <summary>Time leaves these alone, or nobody would know what they were.</summary>
    private static Mason Whole(Mason m) => new(m.Yard, new Mason.Job(m.Its.Dice, m.Its.Noise) { Middle = m.Its.Middle, Turn = m.Its.Turn, Half = m.Its.Half, Rich = m.Its.Rich }, m.Place(Vector3.Zero), m.Facing);

    private void Colossus(Mason m, float size, Style style)
    {
        m = Whole(m);
        var of = m.Show(Kit.Statue, style, size: new Vector3(size));
        of.Box(0f, -0.4f * size, 0f, 2.4f * size, 0.65f * size, 2.4f * size, Stuff.Carved, style.Rock);
        of.Box(0f, 0.25f * size, 0f, 1.6f * size, 1.4f * size, 1.6f * size, Stuff.Carved, style.Rock);
        of.Box(0f, 1.63f * size, 0f, 0.9f * size, 2.6f * size, 0.75f * size, Stuff.Plaster);
        Prize(m, 0f, 0f, 1.2f * size + 0.5f);
    }

    private static void Pool(Mason m, Style style)
    {
        var of = m.Show(Kit.Spring, style, tall: 0.2f);
        for (int i = 0; i < 12; i++)
            if (i * MathF.Tau / 12f is var a)
                of.Box(MathF.Sin(a) * 2.65f, -0.3f, MathF.Cos(a) * 2.65f, 1.45f, 0.58f, 0.75f, Stuff.Stone, style.Rock, a);
        of.Drum(0f, 0f, 0f, 4.6f, 0.15f, Stuff.Water, solid: false);
        of.Drum(0f, -0.2f, 0f, 1.6f, 2.2f, Stuff.Stone, style.Rock);
    }

    private void Circle(Mason m, float wide, Style style)
    {
        int count = (int)(wide * MathF.Tau / 2.9f);
        for (int i = 0; i < count; i++)
        {
            // One lies on the ground.
            if (i == 2)
                continue;
            float a = (i + 0.5f) * MathF.Tau / count, tall = m.Its.Dice.Between(0.75f, 1.15f);
            var one = m.Within(MathF.Sin(a) * wide, 0f, MathF.Cos(a) * wide, a + MathF.PI + m.Its.Dice.Between(-0.15f, 0.15f));
            one.Show(Kit.Menhir, style, size: new Vector3(1f, tall, 1f), tall: 0.3f).Box(0f, -0.4f, 0f, 1.25f, 4.2f * tall, 0.75f, Stuff.Stone, style.Rock);
        }
        m.Within(0f, 0f, 0f).Box(0f, -0.4f, 0f, 2.2f, 0.75f, 1.5f, Stuff.Carved, style.Rock);
        // Even in ruins the stone in the middle is whole enough for a chest, so it goes beside it.
        Prize(m, 0f, 0f, 1.3f);
        if (wide > 4.5f)
            for (int s = -1; s <= 1; s += 2)
                m.Show(Kit.Crystal, style, s * 1.7f, 0f, -0.6f, s, new Vector3(0.6f)).Box(s * 1.7f, 0f, -0.6f, 0.6f, 0.9f, 0.6f, Stuff.Gem, style.Accent);
    }
}
