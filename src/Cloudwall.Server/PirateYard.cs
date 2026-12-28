using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;

namespace Cloudwall.Server;

/// <summary>
/// Thinks up ships for pirates, another one for every number, and always the same one for the same number. A ship begins as a map of how high its
/// deck is in every cell. Walls, rails, windows and the bow follow from that. Then come stairs, wheel, guns, engines and masts, and in the end as many
/// balloons as it takes to lift all of it. Whatever turns out badly is thrown away and thought up anew.
/// </summary>
/// <remarks>Ahead is -Z, and the first keel is at 0, 0, 0.</remarks>
internal sealed class PirateYard
{
    /// <summary>One size of ship.</summary>
    /// <param name="Rows">How many rows of cells its deck has, without the bow.</param>
    /// <param name="Below">With which chance there are rooms below the whole deck.</param>
    /// <param name="Castles">With which chance each end is higher than the middle.</param>
    /// <param name="Guns">How many cannons and ballistas on each side.</param>
    /// <param name="Least">Of how many pieces it is at least.</param>
    internal sealed record Size(string Name, (int From, int To) Wide, (int From, int To) Rows, float Below, float Castles, (int From, int To) Guns, (int From, int To) Masts, int Least, float Alone, float Crowded);

    /// <summary>From small to large. The chances are for one person up there, and for six or more.</summary>
    internal static readonly Size[] Sizes =
    [
        new("cutter", (1, 2), (4, 6), 0f, 0.35f, (1, 1), (1, 1), 30, 4f, 2f),
        new("schooner", (1, 2), (6, 8), 0.15f, 0.7f, (1, 2), (1, 2), 55, 3.5f, 3f),
        new("corsair", (2, 3), (5, 7), 0.4f, 0.75f, (2, 3), (2, 2), 80, 1.5f, 3.5f),
        new("man-of-war", (2, 3), (6, 8), 0.8f, 0.8f, (3, 4), (2, 3), 110, 0.5f, 3f),
    ];

    /// <summary>How much more its balloons lift than it weighs, at least. Loot and people come on top of that.</summary>
    private const float Spare = 1.17f;
    /// <summary>How fast one has to be with its engines and sails in an ordinary wind, and with its engines alone.</summary>
    private const float Fast = 7.5f, Crawls = 3.6f;
    private const int Tries = 400;

    private enum Rig { Square, Lateen, Gaff, Ribbed, Mixed }

    /// <summary>A post that carries balloons, and sails if it is a mast.</summary>
    private readonly record struct Pole(int X, int Z, int Spot, int Foot, int Top);

    private readonly Random _dice;
    private readonly GameData _data;
    private readonly Building _hull;
    private readonly List<(PieceKind Kind, Place At)> _all = [];
    /// <summary>How high the deck is in each cell, and how deep the hull below it goes. Both are the same for a platform at the side.</summary>
    private readonly Dictionary<(int X, int Z), (int Low, int Top)> _cells = [];
    /// <summary>Cells of the open deck that are taken.</summary>
    private readonly HashSet<(int X, int Z)> _used = [];
    /// <summary>Cells without a deck, as stairs come up there.</summary>
    private (int X, int Z)? _hatch;
    private readonly HashSet<(int X, int Z)> _stairs = [];
    /// <summary>Whether its stern is round.</summary>
    private bool _round;
    private bool _failed;
    private uint _id;
    private int _least;
    /// <summary>What it weighs and lifts so far.</summary>
    private long _grams, _lift;
    private int _x0, _x1, _z0, _z1;

    private PirateYard(int seed, GameData data) => (_dice, _data, _hull) = (new Random(seed), data, Shipyard.Empty(data.Hulls));

    /// <summary>The pieces of one ship, in an order in which they can be built, or null if there is none in all those tries.</summary>
    public static List<(PieceKind Kind, Place At)>? Build(Size size, int seed, GameData data)
    {
        // How broad it is and whether it has rooms below stay as they are for most tries, or there would only be ships of the kinds that turn out well
        // most often.
        var first = new Random(seed);
        int wide = first.Next(size.Wide.From, size.Wide.To + 1);
        bool below = first.NextSingle() < size.Below;
        for (int i = 0; i < Tries; i++)
        {
            var yard = new PirateYard(unchecked(seed * 7919 + i * 104_729), data);
            if (i > Tries * 3 / 4)
                (wide, below) = (yard.Between(size.Wide), yard.Chance(size.Below));
            if (yard.Try(size, wide, below))
                return yard._all;
        }
        return null;
    }

    // --- Small helpers --------------------------------------------------------------------------

    private bool Chance(float chance) => _dice.NextSingle() < chance;
    private int Between((int From, int To) range) => _dice.Next(range.From, range.To + 1);
    private T OneOf<T>(params T[] all) => all[_dice.Next(all.Length)];
    private List<T> Mixed<T>(IEnumerable<T> all) => [.. all.OrderBy(_ => _dice.Next())];

    private bool May(string item, in Place at) => _hull.Fits(Kind(item), at) == BuildProblem.None;
    private PieceKind Kind(string item) => _data.PieceOf(_data.Find(item)) ?? throw new InvalidDataException($"There is no piece called {item}.");

    private bool Put(string item, int x, int level, int z, int turn = 0)
    {
        var (kind, at) = (Kind(item), new Place(x, level, z, turn));
        if (_hull.Fits(kind, at) != BuildProblem.None || !_hull.Add(new Piece(++_id, kind, at)))
            return false;
        _all.Add((kind, at));
        (_grams, _lift) = (_grams + kind.Item.Grams, _lift + kind.Lift * 1000L);
        return true;
    }

    /// <summary>For what a ship can't do without.</summary>
    private void Must(string item, int x, int level, int z, int turn = 0) => _failed |= !Put(item, x, level, z, turn);

    private int TopOf(int x, int z) => _cells.TryGetValue((x, z), out var cell) ? cell.Top : -1;
    /// <summary>The first and last cell of a row.</summary>
    private (int From, int To) Row(int z) => (_cells.Keys.Where(c => c.Z == z).Min(c => c.X), _cells.Keys.Where(c => c.Z == z).Max(c => c.X));
    private bool Free((int X, int Z) cell) => _cells.ContainsKey(cell) && !_used.Contains(cell) && !_stairs.Contains(cell) && _hatch != cell;

    // --- One ship -------------------------------------------------------------------------------

    private bool Try(Size size, int wide, bool below)
    {
        int rows = Between(size.Rows);
        _least = size.Least;
        // Half of one has nothing on its long deck to fill it.
        if (wide == 1 && rows > 7)
            rows = 7;
        // A broad one with rooms below has too many pieces if it is long as well.
        if (wide == 3 && below)
            rows = Math.Min(rows, _dice.Next(5, 7));
        (_x0, _x1) = wide switch { 1 => (0, 0), 2 => (0, 1), _ => (-1, 1) };
        _z0 = -((rows - 1) / 2);
        _z1 = _z0 + rows - 1;
        Shape(size, wide, rows, below ? 1 : 0);
        Hatch(wide);
        // Every cell has floors, and at least the rails or walls around it come on top of those.
        if (_cells.Values.Sum(c => c.Top - c.Low + 1) > _data.Ships!.Pieces / 2)
            return false;
        Decks();
        if (_failed || TooMuch())
            return false;
        int bow = End(_z0 - 1, ram: true), stern = _round ? End(_z1 + 1, ram: false) : -1;
        Walls(bow, stern);
        Steps();
        if (_failed || !Wheel() || !Guns(size))
            return false;
        var ways = Reached();
        // Everyone gets everywhere on deck.
        if (_cells.Any(c => _hatch != c.Key && !_stairs.Contains(c.Key) && !ways.Contains((c.Key.X, c.Value.Top, c.Key.Z))))
            return false;
        if (!Hold(ways) || TooMuch())
            return false;
        var masts = Masts(size, wide);
        return masts.Count > 0 && Lift(masts) && Good();
    }

    /// <summary>How high its deck is everywhere.</summary>
    private void Shape(Size size, int wide, int rows, int middle)
    {
        // The parts at both ends that are higher
        int aft = Chance(size.Castles) ? _dice.Next(1, rows > 6 ? 4 : wide == 3 && middle == 1 ? 2 : 3) : 0;
        int fore = rows - aft >= 5 && !(wide == 3 && middle == 1) && Chance(size.Castles * 0.6f) ? _dice.Next(1, 3) : 0;
        // And one that is higher still
        int poop = aft >= 3 && middle == 0 && wide > 1 && Chance(0.5f) ? 1 : 0;
        // Broad ones can have a pointed bow or stern.
        int slim = wide == 3 && fore == 0 && Chance(0.4f) ? 1 : 0, tail = wide == 3 && aft == 0 && Chance(0.35f) ? 1 : 0;
        for (int z = _z0; z <= _z1; z++)
        {
            int top = middle + (z < _z0 + fore ? 1 : 0) + (z > _z1 - aft ? 1 : 0) + (z > _z1 - poop ? 1 : 0);
            bool narrow = z < _z0 + slim || z > _z1 - tail;
            for (int x = narrow ? 0 : _x0; x <= (narrow ? 0 : _x1); x++)
                _cells[(x, z)] = (0, top);
        }
        // Platforms at both sides, for guns
        if (Chance(wide == 1 ? 0.75f : 0.3f))
        {
            int first = _z0 + fore + slim, last = _z1 - aft - tail, from = _dice.Next(first, Math.Max(first, last - 1) + 1), to = Math.Min(last, from + _dice.Next(0, 2));
            for (int z = from; z <= to; z++)
                foreach (int x in new[] { _x0 - 1, _x1 + 1 })
                    _cells[(x, z)] = (middle, middle);
        }
        // A balcony behind the stern
        if (aft > 0 && rows < 8 && Chance(0.25f))
        {
            int top = TopOf(_x0, _z1);
            for (int x = _x0; x <= _x1; x++)
                _cells[(x, _z1 + 1)] = (top, top);
        }
        // Or one that is as round as the bow
        else
        {
            _round = rows < 8 && Row(_z1) is var (from, to) && to - from < 3 && Chance(0.25f);
        }
    }

    /// <summary>The way below, if there are rooms below everything.</summary>
    private void Hatch(int wide)
    {
        int deck = _cells.Values.Where(c => c.Low == 0).Min(c => c.Top);
        if (wide == 1 || deck < 1)
            return;
        // They come up onto the row before them.
        var all = _cells.Where(c => c.Value == (0, deck) && _cells.TryGetValue((c.Key.X, c.Key.Z - 1), out var next) && next == (0, deck)).Select(c => c.Key).ToList();
        if (all.Count > 0)
            _hatch = all[_dice.Next(all.Count)];
    }

    private void Decks()
    {
        // From the first keel on, or nothing would hold up the next one.
        foreach (int z in Enumerable.Range(_z0, _z1 - _z0 + 1).OrderBy(Math.Abs))
            Must("keel", 0, 0, z);
        for (int level = 0; level <= 4; level++)
        {
            foreach (var ((x, z), (low, top)) in _cells.OrderBy(c => Math.Abs(c.Key.X)).ThenBy(c => Math.Abs(c.Key.Z)))
                if (level >= low && level <= top && !(level == 0 && x == 0 && z <= _z1) && !(_hatch == (x, z) && level == top))
                    Must("wood_floor", x, level, z);
            // What stands on this deck holds up the next one.
            foreach (var ((x, z), (low, top)) in _cells)
                if (level >= low && level < top)
                    for (int side = 0; side < 4; side++)
                        if (Wall(x, z, level, side) is { } wall)
                            Put(wall, x + (side == 3 ? 1 : 0), level, z + (side == 2 ? 1 : 0), side & 1);
        }
    }

    /// <summary>How often there is a window in its sides, and from which row on.</summary>
    private int Windows => field == 0 ? field = _dice.Next(1, 5) : field;

    /// <summary>What closes a room on one side of a cell, or null where it goes on.</summary>
    /// <param name="side">0 is -Z, 1 is -X, 2 is +Z and 3 is +X.</param>
    private string? Wall(int x, int z, int level, int side)
    {
        var (dx, dz) = Way(side);
        bool there = _cells.TryGetValue((x + dx, z + dz), out var next);
        if (there && level >= next.Low && level < next.Top)
            return null;
        // The way out onto the deck beside it, but not where the stairs go up
        if (there && next.Top == level)
            return dz != 0 && x == Door(z, z + dz) ? "wood_doorway" : "wood_wall";
        // The bow is closed by its own pieces.
        if (side == 0 && z == _z0 || side == 2 && z == _z1 && _round)
            return null;
        return side == 2 ? "wood_window" : Windows switch { 1 => "wood_wall", 2 => "wood_window", 3 => (z & 1) == 0 ? "wood_window" : "wood_wall", _ => z > _z1 - 2 ? "wood_window" : "wood_wall" };
    }

    private static (int X, int Z) Way(int side) => side switch { 0 => (0, -1), 1 => (-1, 0), 2 => (0, 1), _ => (1, 0) };

    private readonly Dictionary<(int, int), (int Stairs, int Door)> _ends = [];

    /// <summary>In which columns the stairs and the door are between a row and the lower one beside it.</summary>
    private (int Stairs, int Door) Joins(int high, int low)
    {
        if (_ends.TryGetValue((high, low), out var end))
            return end;
        var (from, to) = Row(low);
        var (a, b) = Row(high);
        var all = Mixed(Enumerable.Range(Math.Max(from, a), Math.Min(to, b) - Math.Max(from, a) + 1).Where(x => _hatch != (x, low)));
        return _ends[(high, low)] = (all.Count > 0 ? all[0] : int.MinValue, all.Count > 1 ? all[1] : int.MinValue);
    }

    private int Door(int high, int low) => Joins(high, low).Door;

    /// <summary>The bow or a round stern, as high as the deck beside it.</summary>
    /// <param name="ram">Whether it can also end below the deck.</param>
    /// <returns>Up to which level it closes that end.</returns>
    private int End(int z, bool ram)
    {
        int beside = Math.Clamp(z, _z0, _z1), turn = z < _z0 ? 0 : 2;
        var (from, to) = Row(beside);
        int wide = to - from + 1, top = TopOf(from, beside), first = turn == 0 ? from : to;
        // Wings right at the front leave no room for one.
        if (wide > 3)
        {
            _failed = true;
            return -1;
        }
        for (int level = 0; level < top; level++)
            Must($"hull_{wide}", first, level, z, turn);
        // One that is as high as a man, one to look over, or none at all, so that the lower one looks like a ram
        float roll = _dice.NextSingle();
        if (ram && top > 0 && roll < 0.2f)
            return top - 1;
        Must(roll > 0.85f ? $"hull_{wide}" : $"half_hull_{wide}", first, top, z, turn);
        return top;
    }

    /// <summary>Rails wherever someone could fall.</summary>
    private void Walls(int bow, int stern)
    {
        string rail = Chance(0.8f) ? "wood_half_wall" : "wood_quarter_wall";
        bool inner = Chance(0.4f);
        foreach (var ((x, z), (_, top)) in _cells)
            for (int side = 0; side < 4; side++)
            {
                var (dx, dz) = Way(side);
                int next = TopOf(x + dx, z + dz);
                if (next >= top || side == 0 && z == _z0 && bow >= top || side == 2 && z == _z1 && stern >= top || next >= 0 && (!inner || dz != 0 && Joins(z, z + dz).Stairs == x))
                    continue;
                Put(rail, x + (side == 3 ? 1 : 0), top, z + (side == 2 ? 1 : 0), side & 1);
            }
    }

    private void Steps()
    {
        for (int z = _z0; z < _z1; z++)
        {
            int here = _cells.Where(c => c.Key.Z == z && c.Value.Low == 0).Max(c => c.Value.Top), next = _cells.Where(c => c.Key.Z == z + 1 && c.Value.Low == 0).Max(c => c.Value.Top);
            if (here == next)
                continue;
            var (high, low) = here > next ? (z, z + 1) : (z + 1, z);
            int x = Joins(high, low).Stairs;
            _failed |= x == int.MinValue || !_stairs.Add((x, low));
            if (!_failed)
                Must("wood_stairs", x, TopOf(x, low), low, here > next ? 0 : 2);
        }
        if (_hatch is { } hatch)
            Must("wood_stairs", hatch.X, TopOf(hatch.X, hatch.Z) - 1, hatch.Z);
    }

    /// <summary>The wheel stands on the highest deck behind the middle, and now and then somewhere else.</summary>
    private bool Wheel()
    {
        bool aft = Chance(0.88f);
        foreach (var cell in _cells.Keys.Where(Free).OrderByDescending(c => aft ? TopOf(c.X, c.Z) * 10 + (c.Z > 0 ? 20 : 0) - c.Z : -Math.Abs(c.Z)).ThenBy(c => Math.Abs(c.X - (_x0 + _x1) / 2f)).ThenBy(_ => _dice.Next()).ToList())
            if (Put("helm", cell.X, TopOf(cell.X, cell.Z), cell.Z))
                return _used.Add(cell);
        return false;
    }

    /// <summary>As many guns on one side as on the other.</summary>
    private bool Guns(Size size)
    {
        int wanted = Between(size.Guns), placed = 0;
        // Platforms are made for them, and after those comes the open deck in the middle.
        var rows = Enumerable.Range(_z0, _z1 - _z0 + 1).OrderByDescending(z => _cells.Any(c => c.Key.Z == z && c.Value is { Low: > 0 } || c.Key.Z == z && (c.Key.X < _x0 || c.Key.X > _x1)) ? 3f : 2f - TopOf(0, z) * 0.6f + _dice.NextSingle()).ToList();
        int bolts = Chance(size.Guns.To > 1 ? 0.7f : 0.25f) ? size.Guns.To > 3 && Chance(0.3f) ? 2 : 1 : 0;
        if (wanted == 1)
            // Without a cannon they would be no danger.
            bolts = 0;
        (int X, int Z)? single = null;
        foreach (int z in rows)
        {
            if (placed == wanted)
                break;
            var (from, to) = Row(z);
            string gun = placed >= wanted - bolts ? "ship_ballista" : "ship_cannon";
            if (from != to)
            {
                if (Free((from, z)) && Free((to, z)) && TopOf(from, z) == TopOf(to, z) && Gun(gun, from, z, 1) && Gun(gun, to, z, 3))
                    placed++;
            }
            // On a deck of one cell there is only room for one of them, and the other one goes beside it.
            else if (Free((from, z)) && single is { } other)
            {
                if (!Gun(gun, other.X, other.Z, 1) || !Gun(gun, from, z, 3))
                    return false;
                (single, placed) = (null, placed + 1);
            }
            else if (Free((from, z)))
            {
                single = (from, z);
            }
        }
        return placed >= size.Guns.From;
    }

    private bool Gun(string gun, int x, int z, int turn)
    {
        int top = TopOf(x, z), edge = x + (turn == 3 ? 1 : 0);
        _used.Add((x, z));
        var rail = _hull.At(new Slot(SlotKind.Edge, edge, top, z, 1));
        // Ballistas shoot from below the chest, so the rail before them is lower.
        if (gun == "ship_ballista" && rail?.Shape == PieceShape.HalfWall)
        {
            _hull.Remove(rail);
            _all.RemoveAll(p => p.Kind == rail.Kind && p.At == rail.At);
            _grams -= rail.Kind.Item.Grams;
            Must("wood_quarter_wall", edge, top, z, 1);
        }
        return Put(gun, x, top, z, turn);
    }

    /// <summary>Everywhere that someone gets to on foot from the wheel.</summary>
    private HashSet<(int X, int Level, int Z)> Reached()
    {
        var wheel = _hull.Pieces.First(p => p.Shape == PieceShape.Helm).At;
        var all = new HashSet<(int X, int Level, int Z)> { (wheel.X, wheel.Level, wheel.Z) };
        var next = new Queue<(int X, int Level, int Z)>(all);
        while (next.TryDequeue(out var at))
        {
            int stairs = Stairs(at.X, at.Level, at.Z);
            for (int side = 0; side < 4; side++)
            {
                var (dx, dz) = Way(side);
                // Off the stairs at their upper end or their lower one
                int level = stairs < 0 ? at.Level : side == stairs ? at.Level + 1 : side == (stairs ^ 2) ? at.Level : -1;
                if (level < 0)
                    continue;
                var (x, z) = (at.X + dx, at.Z + dz);
                if (Closed(at.X, level, at.Z, side))
                    continue;
                if (Stands(x, level, z) && (Stairs(x, level, z) is var up && (up < 0 || side == up)))
                    Add((x, level, z));
                // Down the stairs that come up here
                else if (stairs < 0 && !Stands(x, level, z) && level > 0 && Stairs(x, level - 1, z) is var down and >= 0 && side == (down ^ 2))
                    Add((x, level - 1, z));
            }
        }
        return all;

        void Add((int, int, int) at)
        {
            if (all.Add(at))
                next.Enqueue(at);
        }
        bool Stands(int x, int level, int z) => _hull.At(new Slot(SlotKind.Cell, x, level, z))?.Shape is PieceShape.Keel or PieceShape.Floor;
        int Stairs(int x, int level, int z) => _hull.At(new Slot(SlotKind.Volume, x, level, z)) is { Shape: PieceShape.Stairs } stairs ? stairs.At.Turn : -1;
        bool Closed(int x, int level, int z, int side) => _hull.At(new Slot(SlotKind.Edge, x + (side == 3 ? 1 : 0), level, z + (side == 2 ? 1 : 0), side & 1)) is { } wall && wall.Shape != PieceShape.Doorway;
    }

    /// <summary>Engines and the chest, in the rooms if there are any.</summary>
    private bool Hold(HashSet<(int X, int Level, int Z)> ways)
    {
        var rooms = Mixed(ways.Where(w => w.Level < TopOf(w.X, w.Z) && _hatch != (w.X, w.Z) && !_stairs.Contains((w.X, w.Z)))).OrderByDescending(w => w.Z).ToList();
        var open = ways.Where(w => w.Level == TopOf(w.X, w.Z) && Free((w.X, w.Z))).OrderByDescending(w => w.Z).ThenBy(_ => _dice.Next()).ToList();
        var places = new Queue<(int X, int Level, int Z)>(rooms.Concat(open));
        double tons = _hull.Pieces.Sum(p => (double)p.Kind.Item.Grams) / 1e6;
        // Sails alone are too slow against the wind to catch anyone. What comes on top of this makes it about half as heavy again.
        for (int engines = tons < 1.9 ? 1 : tons < 4.2 ? 2 : 3; engines > 0; engines--)
            if (!Next(w => Put("engine", w.X, w.Level, w.Z)))
                return false;
        return Next(w => Mixed([2, 1, 3, 0]).OrderBy(t => t == 2 ? 0 : 1).Any(t => Put("chest", w.X, w.Level, w.Z, t)));

        bool Next(Func<(int X, int Level, int Z), bool> put)
        {
            while (places.TryDequeue(out var at))
                if (put(at))
                {
                    if (at.Level == TopOf(at.X, at.Z))
                        _used.Add((at.X, at.Z));
                    return true;
                }
            return false;
        }
    }

    // --- Masts and balloons ---------------------------------------------------------------------

    /// <summary>The highest deck around one of the nine points of a cell, or -1.</summary>
    private int FootOf(int x, int z, int spot)
    {
        int foot = -1;
        for (int i = (spot & 1) == 0 ? -1 : 0; i <= 0; i++)
            for (int j = spot >> 1 == 0 ? -1 : 0; j <= 0; j++)
                if (_hatch != (x + i, z + j))
                    foot = Math.Max(foot, TopOf(x + i, z + j));
        return foot;
    }

    private bool Stand(in Pole pole)
    {
        for (int level = pole.Foot; level < pole.Top; level++)
            if (!May("wood_pillar", new Place(pole.X, level, pole.Z, pole.Spot * 4)))
            {
                if (level == pole.Foot)
                    return false;
                break;
            }
        for (int level = pole.Foot; level < pole.Top; level++)
            if (!Put("wood_pillar", pole.X, level, pole.Z, pole.Spot * 4))
                _failed = true;
        return !_failed;
    }

    /// <summary>The masts along the middle of the ship, or in pairs beside it, with their sails.</summary>
    private List<Pole> Masts(Size size, int wide)
    {
        var rig = (Rig)_dice.Next(5);
        // On a line of the grid if one runs along its middle, and otherwise two beside each other, or between the lines
        int kind = wide == 2 ? 0 : wide == 3 && Chance(0.45f) ? 1 : 2;
        int wanted = Between(size.Masts), apart = rig is Rig.Square ? 2 : 3;
        var all = new List<Pole>();
        var rows = new List<int>();
        foreach (int z in Mixed(Enumerable.Range(_z0, _z1 - _z0 + 2)).OrderBy(z => Math.Abs(z - (_z0 + (_z1 - _z0) * (rows.Count + 0.5f) / wanted)) + _dice.NextSingle() * 2f).ToList())
        {
            if (rows.Count == wanted)
                break;
            if (rows.Exists(r => Math.Abs(r - z) < apart))
                continue;
            int spot = kind < 2 ? 0 : Chance(0.5f) ? 3 : 1;
            int[] beside = kind switch { 0 => [1], 1 => [0, 1], _ => [0] };
            int foot = beside.Max(x => FootOf(x, z, spot));
            if (foot < 0 || foot > 2 || beside.Any(x => FootOf(x, z, spot) != foot) || spot == 3 && !Free((0, z)))
                continue;
            int top = Math.Min(4, foot + (size.Rows.To < 7 ? _dice.Next(2, 4) : _dice.Next(3, 5)));
            var poles = beside.Select(x => new Pole(x, z, spot, foot, top)).ToList();
            if (!poles.TrueForAll(p => Stand(p)))
                continue;
            rows.Add(z);
            if (spot == 3)
                _used.Add((0, z));
            var mine = rig == Rig.Mixed ? (Rig)_dice.Next(4) : rig;
            // Two beside each other only have room for those that hang across.
            Rigged(poles, kind == 1 ? Rig.Square : mine);
            all.AddRange(poles);
        }
        return all;
    }

    private void Rigged(List<Pole> poles, Rig rig)
    {
        // Above the heads of the crew
        int from = poles[0].Foot + 1, to = poles[0].Top - 1;
        var sails = new List<(string Item, int Level)>();
        string along = rig switch { Rig.Lateen => "lateen_sail", Rig.Gaff => "gaff_sail", _ => "ribbed_sail" };
        if (rig == Rig.Square)
        {
            bool great = to > from && poles.Count == 1 && Chance(0.5f);
            if (great)
                sails.Add(("great_sail", from + 1));
            for (int level = from + (great ? 2 : 0); level <= to; level++)
                sails.Add((level == to && level > from && poles.Count == 1 && Chance(0.5f) ? "top_sail" : "mast_sail", level));
        }
        else if (to > from && Chance(0.35f))
        {
            sails.Add(("tall_sail", from + 1));
        }
        else
        {
            for (int level = from; level <= to; level++)
                sails.Add((level > from && Chance(0.4f) ? OneOf("jib", "mast_sail", "top_sail") : along, level));
        }
        foreach (var (item, level) in sails)
            foreach (var pole in poles)
                Put(item, pole.X, level, pole.Z, pole.Spot * 4);
    }

    /// <summary>Where balloons can be tied to the top of a pole, always one on each side of the ship.</summary>
    private static IEnumerable<(int X, int Z)> Bunch(Pole p) => p.Spot switch
    {
        0 => [(p.X - 1, p.Z), (p.X, p.Z), (p.X - 1, p.Z - 1), (p.X, p.Z - 1)],
        1 => [(p.X, p.Z), (p.X, p.Z - 1)],
        2 => [(p.X - 1, p.Z), (p.X, p.Z)],
        _ => [(p.X, p.Z)],
    };

    /// <summary>As many balloons as it takes: at first on the masts, and then on posts along both sides.</summary>
    private bool Lift(List<Pole> masts)
    {
        foreach (var at in masts.SelectMany(m => Bunch(m).Select(b => (m.Top, b.X, b.Z))).Distinct().ToList())
            Balloon(at.Top, at.X, at.Z);
        // The same places on both sides, those at the ends first
        var sides = Mixed(Enumerable.Range(_z0, _z1 - _z0 + 2)).OrderByDescending(z => Math.Min(4, Math.Abs(z - (_z0 + _z1 + 1) / 2f)) + (masts.Exists(m => Math.Abs(m.Z - z) < 2) ? 0f : 1.5f) + _dice.NextSingle()).ToList();
        int tall = _dice.Next(1, 3);
        foreach (int z in sides)
        {
            if (Lifts())
                break;
            var (from, to) = Row(Math.Clamp(z, _z0, _z1));
            if (z > _z0 && z <= _z1 && Row(z - 1) is var (a, b) && (a > from || b < to))
                (from, to) = (a, b);
            int foot = Math.Max(FootOf(from, z, 0), FootOf(to + 1, z, 0));
            if (foot < 0 || FootOf(from, z, 0) != FootOf(to + 1, z, 0))
                continue;
            int top = Math.Min(4, foot + 1 + tall);
            if (top < foot + 2)
                continue;
            Pole left = new(from, z, 0, foot, top), right = left with { X = to + 1 };
            int before = _all.Count;
            if (!Stand(left) || !Stand(right))
                return false;
            var (one, other) = (Bunch(left).ToList(), Bunch(right).ToList());
            // Those further out first, and the two of each pair together
            foreach (int i in new[] { 0, 2, 1, 3 })
            {
                if (Lifts())
                    break;
                int mirror = i ^ 1;
                Balloon(top, one[i].X, one[i].Z);
                Balloon(top, other[mirror].X, other[mirror].Z);
            }
        }
        // Behind the stern, tied to its deck
        for (int x = _x0; x <= _x1 && !Lifts(); x++)
            if (TopOf(x, _z1 + 1) < 0)
                Balloon(Math.Max(1, TopOf(x, _z1)), x, _z1 + 1);
        return Lifts();
    }

    private void Balloon(int level, int x, int z)
    {
        // Not where the heads of people on a higher deck are
        if (level >= TopOf(x, z) + 2)
            Put("balloon", x, level, z);
        else if (TopOf(x, z) < 0)
            Put("balloon", x, level, z);
    }

    private bool Lifts() => _lift >= _grams * Spare;

    /// <summary>Whether masts and balloons for all of this would still be too much, so that there is no use in going on.</summary>
    private bool TooMuch()
    {
        var balloon = Kind("balloon");
        return _all.Count + _grams * Spare / (balloon.Lift * 1000f - balloon.Item.Grams * Spare) + 4 > _data.Ships!.Pieces;
    }

    /// <summary>Whether it is worth flying: fast enough, and with a place for everyone.</summary>
    private bool Good()
    {
        if (_failed)
            return false;
        var shape = ShipShape.Of(_hull);
        var rules = _data.Ships!;
        var stations = new Stations(_hull);
        int guns = _hull.Pieces.Count(p => PieceForm.IsGun(p.Shape));
        return _hull.Pieces.Count >= _least && stations.Helm != null && stations.Guns.Count == guns && stations.Guns.Count(g => g.Side == 1) * 2 == guns && stations.Lookouts.Count > 1
            && rules.Speed(shape.Engines + shape.Sails * 0.6f, shape) >= Fast && rules.Speed(shape.Engines, shape) >= Crawls && _hull.Pieces.All(p => p.Strength > 0);
    }
}
