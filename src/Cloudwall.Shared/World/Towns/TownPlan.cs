using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>
/// Decides what stands where on an island: first the roads, then plots along them that never overlap, then what is built on each, and what
/// lies around in between last. Everything comes from the seed.
/// </summary>
public sealed partial class TownPlan
{
    private readonly Yard _yard = new();
    private readonly List<Plot> _plots = [];
    /// <summary>Where people walk: roads, squares and what is in front of doors. Nothing is built there either.</summary>
    private readonly List<Plot> _ways = [];
    /// <summary>What is right before a door or a way up. Not even a thin post may stand there.</summary>
    private readonly List<Plot> _doors = [];
    private readonly List<Stand> _stands = [];
    private readonly List<(Vector2 At, float Radius)> _squares = [];
    private readonly List<Vector2> _trees = [];
    private readonly Noise _noise;
    private readonly Vector3 _middle;
    /// <summary>How far there is room around the middle of the town, and around that of all level ground.</summary>
    private readonly float _room, _full;
    /// <summary>Where people arrive: in the rising wind, at the edge of everything.</summary>
    private readonly Vector2 _landing;
    private readonly bool _far;
    private Style _style;
    private Dice _dice;
    private float _decay;
    private int _houses;
    private bool _withered;

    /// <param name="middle">Of the level ground that all of it stands on.</param>
    /// <param name="room">How far that reaches.</param>
    /// <param name="lay">How the town lies in its land. Null for those from before there was such a thing, which are all level.</param>
    /// <param name="ground">How high the ground is at a place.</param>
    private TownPlan(uint seed, IslandLook look, Biome biome, Vector3 middle, float room, Vector2 landing, bool far, Lay? lay, Func<float, float, float>? ground)
    {
        (_noise, _middle, _full, _room, _landing, _far, _lay) = (new Noise(seed), middle, room, lay?.Reach ?? room, landing, far, lay);
        _ground = ground ?? ((x, z) => middle.Y + (lay?.Above(new Vector2(x, z)) ?? 0f));
        (_samples, _sampled) = (lay == null ? 0 : (int)(room * 4f) + 9, []);
        if (lay != null)
            Array.Fill(_sampled = new float[_samples * _samples], float.NaN);
        _dry = biome == Biome.Canyon;
        _snowy = biome == Biome.Mountains;
        _dice = new Dice(seed ^ 0xB111D5u);
        _style = Style.Of(look, biome, ref _dice);
        _ways.Add(new Plot(landing, new Vector2(Sim.Locomotion.WindRadius + 0.5f), 0f));
    }

    public static Town Build(IslandTheme theme, uint seed, Biome biome, Vector3 middle, float room, Vector2 landing, bool far, bool early = false, Lay? lay = null, Func<float, float, float>? ground = null, bool crafted = true)
    {
        var look = Town.LookOf(theme, seed);
        var plan = new TownPlan(seed, look, biome, middle, room, landing, far, lay, ground);
        var folk = Town.FolkOf(theme, seed, early);
        var what = Town.EventOf(theme, seed, early);
        var defense = early ? Defense.None : Arms.DefenseOf(theme, folk, seed);
        if (lay != null)
        {
            (plan._around, plan._hue) = (Around(theme), new Dice(seed ^ 0xF10E5u).Between(0f, 1f));
            plan._style = plan._style.Settled(new Dice(seed ^ 0x5E771Eu));
            if (crafted)
                plan.Craft(theme, seed);
        }
        plan._armament = Arms.ArmamentOf(seed);
        plan._landmark = Town.LandmarkOf(theme, seed);
        plan._beset = what is IslandEvent.Overrun or IslandEvent.Besieged;
        plan._withered = what == IslandEvent.Hungry;
        // Where nobody lives any more things begin to fall apart.
        plan._decay = theme == IslandTheme.Ruins ? plan._dice.Between(0.4f, 0.72f) : folk == IslandFolk.Nobody && plan._dice.Next(2) == 0 ? plan._dice.Between(0.05f, 0.22f) : 0f;
        switch (theme)
        {
            case IslandTheme.Castle: plan.Castle(); break;
            case IslandTheme.Village: plan.Village(city: false); break;
            case IslandTheme.City: plan.Village(city: true); break;
            case IslandTheme.Farm: plan.Farm(); break;
            case IslandTheme.Temple: plan.Sanctuary(); break;
            case IslandTheme.Palace: plan.Palace(); break;
            case IslandTheme.Ruins: plan.Ruins(); break;
            case IslandTheme.Camp: plan.Camp(); break;
            case IslandTheme.Graveyard: plan.Graveyard(); break;
            case IslandTheme.Garden: plan.Gardens(); break;
            case IslandTheme.Arena: plan.Arena(); break;
            case IslandTheme.Academy: plan.Academy(); break;
            case IslandTheme.Lone: plan.Alone(); break;
            case IslandTheme.Labyrinth: plan.Labyrinth(); break;
            default: plan.Special(theme); break;
        }
        plan.Centerpiece();
        plan.Avenue();
        if (lay != null)
            plan.Outskirts(theme);
        plan.Tend();
        plan.Ends();
        if (defense != Defense.None && theme != IslandTheme.Fortress)
            plan.Emplace();
        plan.Country();
        plan.Tell(folk);
        plan.Adorn(look, theme);
        plan.Stage(what);
        return plan.Finish(theme, look, folk, what, defense);
    }

    private Town Finish(IslandTheme theme, IslandLook look, IslandFolk folk, IslandEvent what, Defense defense)
    {
        if (_lay != null && _paving is { } last)
            Lay(last.Stuff, last.Tint);
        // Where nobody has a stall, whoever trades stands at the square.
        if (_stands.Count == 0 && _squares.Count > 0 && Start + 1.2f is var aside)
            _stands.Add((_squares[0].At + Toward(aside) * _squares[0].Radius * 0.55f, aside));
        // Friendly people don't leave as much lying about. Ruins and castles are where treasure is.
        int most = (_far ? 5 : 2) + (theme is not (IslandTheme.Village or IslandTheme.Farm) ? _far ? 3 : 1 : 0);
        if (folk is IslandFolk.Friendly or IslandFolk.Shy or IslandFolk.Generous or IslandFolk.Thievish or IslandFolk.Curious or IslandFolk.Merry or IslandFolk.Busy or IslandFolk.Playful or IslandFolk.Moonstruck or >= IslandFolk.Adoring and < IslandFolk.Treacherous)
            most = Math.Max(1, most / 2);
        if (what == IslandEvent.Rich)
            most *= 2;
        most = Math.Max(most, _prizes.Count + 1);
        var chests = new List<ChestSpot>();
        while (chests.Count < most && _prizes.Count + _yard.Nooks.Count > 0)
        {
            var from = _prizes.Count > 0 ? _prizes : _yard.Nooks;
            int pick = _dice.Next(from.Count);
            var spot = from[pick];
            from.RemoveAt(pick);
            // Snapped like everything else that both sides must agree on
            spot = spot with { At = new Vector3(MathF.Round(spot.At.X * 256f) / 256f, MathF.Round(spot.At.Y * 256f) / 256f, MathF.Round(spot.At.Z * 256f) / 256f) };
            chests.Add(spot);
            _yard.Solids.Add(new Building.SolidBox(spot.At + new Vector3(0f, IslandShape.ChestSize.Y / 2f, 0f), IslandShape.ChestSize, Mason.Yaw(spot.Yaw)));
        }
        return new Town
        {
            Ground = _ground, Theme = theme, Look = look, Folk = folk, Event = _siege == null && what is IslandEvent.Overrun or IslandEvent.Besieged ? IslandEvent.None : what, Landmark = _landmark, Spring = _spring, Fires = _yard.Fires, Pens = _pens, Works = _works, Siege = _siege, Parts = _yard.Parts, Solids = _yard.Solids, Chests = chests, Sails = _yard.Sails, Guns = _guns, Defense = _guns.Count > 0 ? defense : Defense.None, Armament = _guns.Any(g => g.Bolts) ? _guns.Any(g => !g.Bolts) ? Armament.Both : Armament.Ballistas : Armament.Cannons, Levels = _yard.Levels, Stands = _stands, Squares = _squares, Trees = _trees, Plots = [.. _plots.Where(p => !_soft.Contains(p)), .. _ways], Meadows = [.. _soft], Houses = _houses,
        };
    }

    // --- Plots ----------------------------------------------------------------------------------

    private Vector2 Center => _lay?.Focus ?? new(_middle.X, _middle.Z);

    private bool Free(in Plot plot, float gap)
    {
        if (plot.Reach(new Vector2(_middle.X, _middle.Z)) > _full - 0.5f)
            return false;
        return !Meets(plot, _plots, gap) && !Meets(plot, _ways, gap) && (_lay == null || Fits(plot));
    }

    private static bool Meets(in Plot plot, List<Plot> others, float gap)
    {
        foreach (var other in others)
            if (plot.Meets(other, gap))
                return true;
        return false;
    }

    private bool Take(in Plot plot, float gap, float lift = 0f)
    {
        if (!Free(plot, gap) || !Climbs(plot, lift))
            return false;
        _plots.Add(plot);
        return true;
    }

    /// <summary>Someone who builds on a plot, with dice of their own so that no house changes another one.</summary>
    private Mason On(in Plot plot, float? decay = null, float lift = 0f)
    {
        Vector3 at = new(MathF.Round(plot.At.X * 16f) / 16f, _lay == null ? _middle.Y : Based(plot, lift), MathF.Round(plot.At.Y * 16f) / 16f);
        var job = new Mason.Job(new Dice(_dice.Roll()), _noise) { Rich = _crafted, Decay = decay ?? _decay, Middle = at, Turn = Mason.Yaw(plot.Yaw), Half = plot.Half };
        return new Mason(_yard, job, at, plot.Yaw);
    }

    private static Vector2 Toward(float angle) => MathF.SinCos(angle) is var (sin, cos) ? new Vector2(sin, cos) : default;
    private static float AngleOf(Vector2 way) => MathF.Atan2(way.X, way.Y);

    private bool TryHouse(HouseRule rule, Func<Vector2, Plot> where, float gap) => TryHouse(rule, _style, where, gap);

    /// <param name="where">Where it would be with a certain half size.</param>
    private bool TryHouse(HouseRule rule, Style style, Func<Vector2, Plot> where, float gap)
    {
        if (_lay != null)
            return Settle(rule, style, where, gap);
        var its = House.Draw(rule, style, ref _dice);
        var plot = where(its.Half);
        // Whoever opens the door must be able to get out.
        var door = new Plot(plot.At + Toward(plot.Yaw) * (its.Half.Y + 0.7f), new Vector2(0.95f, 0.65f), plot.Yaw);
        if (_plots.Exists(p => p.Meets(door, 0f)) || !Take(plot, gap))
            return false;
        _ways.Add(door);
        House.Build(On(plot), its, style.Next(ref _dice));
        _houses++;
        _homes.Add((plot, its.Floors));
        return true;
    }

    private void Keep(in Plot door)
    {
        _ways.Add(door);
        _doors.Add(door);
    }

    /// <summary>Whether a thin post could stand there without being in anything or in anyone's way.</summary>
    private bool Spare(Vector2 at) => _lay == null || Vector2.Distance(at, Mid) < _full && !_plots.Exists(p => p.DistanceTo(at) < 0.2f) && !_doors.Exists(p => p.DistanceTo(at) < 0.2f);

    /// <summary>Tries places anywhere until something fits.</summary>
    /// <param name="faces">Which way it looks from there. Leave out for any.</param>
    private bool Scatter(Vector2 half, float gap, Action<Mason> build, int tries = 30, float from = 0f, float to = 1f, Func<Vector2, float>? faces = null)
    {
        for (int i = 0; i < tries; i++)
        {
            float far = _room * MathF.Sqrt(_dice.Between(from * from, to * to));
            var at = _lay != null && from <= 0.25f && to == 1f && tries > 5 ? new Vector2(_middle.X, _middle.Z) + _dice.InDisc(_full) : Center + Toward(_dice.Between(0f, MathF.Tau)) * far;
            var plot = new Plot(at, half, faces?.Invoke(at) ?? _dice.Between(0f, MathF.Tau));
            // Whatever is large enough to go into needs its front free.
            var door = new Plot(at + Toward(plot.Yaw) * (half.Y + 0.7f), new Vector2(0.95f, 0.65f), plot.Yaw);
            bool enters = _lay != null && faces != null && MathF.Min(half.X, half.Y) > 2.4f;
            if (enters && Meets(door, _plots, 0f) || !Take(plot, gap))
                continue;
            if (enters)
                Keep(door);
            build(On(plot));
            return true;
        }
        return false;
    }

    private float ToMiddle(Vector2 at) => AngleOf(Center - at);

    // --- Roads ----------------------------------------------------------------------------------

    private readonly List<(Vector2 From, Vector2 To, float Wide)> _roads = [];

    private void Road(Vector2 from, Vector2 to, float wide)
    {
        if (Vector2.Distance(from, to) < 1f)
            return;
        _roads.Add((from, to, wide));
        _ways.Add(new Plot((from + to) / 2f, new Vector2(wide / 2f, Vector2.Distance(from, to) / 2f), AngleOf(to - from)));
    }

    /// <summary>Lays stones on all roads and squares. They are too thin to stumble over.</summary>
    private void Pave(Stuff stuff, Vector3 tint)
    {
        if (_lay != null)
        {
            Lay(stuff, tint);
            return;
        }
        int i = 0;
        foreach (var (from, to, wide) in _roads)
        {
            var way = Vector2.Normalize(to - from);
            var m = On(new Plot((from + to) / 2f, default, AngleOf(way)), 0f);
            // At slightly different heights, because where they cross neither may flicker.
            m.Box(0f, -0.3f, 0f, wide, 0.325f + 0.004f * (i++ % 5), Vector2.Distance(from, to) + 0.6f, stuff, tint, solid: false);
        }
    }

    private void Square(Vector2 at, float radius, Stuff stuff, Vector3 tint)
    {
        if (_lay != null)
        {
            Spread(at, radius, stuff, tint);
            return;
        }
        On(new Plot(at, default, MathF.PI / 8f), 0f).Drum(0f, -0.3f, 0f, radius * 2f, 0.35f, stuff, tint, solid: false);
        _squares.Add((at, radius));
    }

    /// <summary>A way that bends a little, in a few straight parts.</summary>
    private void Winding(Vector2 from, Vector2 to, float wide, float bend)
    {
        const int parts = 3;
        Vector2 along = to - from, aside = new Vector2(-along.Y, along.X) * (bend * _dice.Between(-1f, 1f)), last = from;
        for (int i = 1; i <= parts; i++)
        {
            float t = (float)i / parts;
            var next = from + along * t + aside * MathF.Sin(t * MathF.PI);
            Road(last, next, wide);
            last = next;
        }
    }

    // --- Villages and cities --------------------------------------------------------------------

    private HouseRule Pick(params (HouseRule Rule, int Share)[] from)
    {
        int roll = _dice.Next(from.Sum(f => f.Share));
        foreach (var (rule, share) in from)
            if ((roll -= share) < 0)
                return rule;
        return from[0].Rule;
    }

    private void Village(bool city)
    {
        if (_lay != null)
        {
            Settle(city);
            return;
        }
        float square = Math.Clamp(_room * (city ? 0.27f : 0.24f), 6.5f, city ? 17f : 12f), start = Start;
        // Some villages lie along one road, with lanes across it.
        bool lanes = !city && _room > 28f && _dice.Next(5) < 2;
        int arms = city ? _room > 45f ? 6 : 4 : lanes ? 2 : 3 + _dice.Next(2);
        float wide = city ? 4.4f : 3.4f;
        bool walled = city && _room > 34f && _dice.Next(3) != 0;
        float edge = walled ? _room - 12f : _room - 2f;
        _ways.Add(new Plot(Center, new Vector2(square * 0.94f), start));
        for (int i = 0; i < arms; i++)
        {
            float angle = start + (i + (i == 0 || walled ? 0f : _dice.Between(-0.18f, 0.18f))) * MathF.Tau / arms;
            var to = Center + Toward(angle) * (i == 0 || walled ? _room - 6f : edge);
            if (walled)
                // Straight to the gates
                Road(Center + Toward(angle) * square * 0.9f, to, wide);
            else
                Winding(Center + Toward(angle) * square * 0.9f, to, wide, city ? 0.05f : 0.12f);
        }
        if (walled)
        {
            // A wall between the arms and their gates in line with them
            int each = MathF.Tau * edge / arms / 2f > 17f ? 2 : 1;
            Curtain(edge + 3.4f, arms * each, start, [.. Enumerable.Range(0, arms).Select(i => i * each)], 0f, Tower.LeastForStairs, _style.InStone);
        }
        for (float along = square + 9f; lanes && along < edge - 5f; along += 19f)
            for (int s = -1; s <= 1; s += 2)
                for (int q = -1; q <= 1; q += 2)
                    if (Center + Toward(start) * along * s is var at && MathF.Sqrt(edge * edge - along * along) - 1f is var far && far > 6f)
                        Winding(at, at + Toward(start + MathF.PI / 2f) * q * far, wide * 0.8f, 0.06f);
        // Streets around the middle, if there is room for houses on both sides
        for (float ring = square + (city ? 19f : 21f); !lanes && ring < edge - 9f; ring += city ? 21f : 24f)
        {
            int parts = Math.Max(8, (int)(ring * MathF.Tau / 13f));
            for (int i = 0; i < parts; i++)
                Road(Center + Toward(start + i * MathF.Tau / parts) * ring, Center + Toward(start + (i + 1) * MathF.Tau / parts) * ring, wide * 0.8f);
        }

        var special = new Queue<HouseRule>(city ? [HouseRule.Manor, HouseRule.Chapel, HouseRule.Tavern, HouseRule.Bakery, HouseRule.Storehouse, HouseRule.Smithy, HouseRule.Library, HouseRule.Tavern, HouseRule.Barracks, HouseRule.Bakery] : [HouseRule.Tavern, HouseRule.Chapel, HouseRule.Smithy, HouseRule.Bakery, HouseRule.Barn, HouseRule.Storehouse]);
        // What fell apart consists of far more pieces.
        int most = _decay > 0f ? 46 : city ? 78 : 46;
        // The best places are at the square.
        Around(square + 0.8f, start, () => special.Count > 0 ? special.Dequeue() : City(), city ? 0.7f : 2f);
        Raise(start);
        foreach (var (from, to, broad) in _roads.ToList())
            for (int s = -1; s <= 1; s += 2)
            {
                Vector2 way = Vector2.Normalize(to - from), side = new Vector2(way.Y, -way.X) * s;
                float length = Vector2.Distance(from, to), yaw = AngleOf(-side);
                for (float along = 0.5f; along < length && _houses < most;)
                {
                    var rule = special.Count > 0 && _dice.Next(3) == 0 ? special.Peek() : City();
                    float used = 0f, back = city ? 0.5f : _dice.Between(0.8f, 3f);
                    if (TryHouse(rule, half => new Plot(from + way * (along + (used = half.X)) + side * (broad / 2f + back + half.Y), half, yaw), city ? 0.35f : 1.4f))
                    {
                        if (special.Count > 0 && special.Peek() == rule)
                            special.Dequeue();
                        along += used * 2f + (city ? 0.5f : _dice.Between(2f, 5f));
                    }
                    else
                        along += 1.5f;
                }
            }
        HouseRule City() => city ? Pick((HouseRule.Townhouse, 6), (HouseRule.Tenement, _far ? 3 : 1), (HouseRule.House, 3), (HouseRule.Storehouse, 1))
            : Pick((HouseRule.House, 5), (HouseRule.Cottage, 5), (HouseRule.Barn, 1));

        // Whatever is still free between the streets of a city becomes houses too, and the smallest villages have a few.
        for (int i = 0; i < 260 && _houses < (city ? most : 6); i++)
        {
            var at = Center + Toward(_dice.Between(0f, MathF.Tau)) * _dice.Between(square + 4.5f, edge);
            var (from, to, _) = _roads.MinBy(r => Vector2.Distance((r.From + r.To) / 2f, at));
            TryHouse(City(), half => new Plot(at, half, AngleOf((from + to) / 2f - at)), 0.6f);
        }

        // The square: something in the middle, and stalls around it
        var stone = _style.InStone.Rock;
        Square(Center, square, Stuff.Cobbles, stone);
        Pave(city || _dice.Next(2) == 0 ? Stuff.Cobbles : Stuff.Soil, city ? stone * 0.92f : new Vector3(1.25f));
        var middle = On(new Plot(Center, new Vector2(2f), start));
        switch (city ? 1 + _dice.Next(2) : _dice.Next(3))
        {
            case 0: Goods.Well(middle, _style); break;
            case 1: Goods.Fountain(middle, _style); break;
            default: Goods.Statue(middle, _style); break;
        }
        int stalls = city ? Math.Clamp((int)(square * 0.75f), 5, 12) : 1 + _dice.Next(3);
        for (int i = 0; i < stalls; i++)
        {
            // Between the arms, looking at the middle
            float angle = start + (i + 0.5f) * MathF.Tau / stalls, far = square * 0.66f;
            if (Enumerable.Range(0, arms).Any(a => MathF.Abs(MathF.IEEERemainder(angle - start - a * MathF.Tau / arms, MathF.Tau)) * far < 3.4f) && !city)
                angle += MathF.PI / arms;
            Stall(new Plot(Center + Toward(angle) * far, new Vector2(1.7f, 1.4f), angle + MathF.PI));
        }
        if (!city && _dice.Next(3) == 0)
            Scatter(new Vector2(5.2f), 1.5f, m => Tower.Mill(m, _style), from: 0.5f, faces: at => AngleOf(at - Center));
        Clutter(city);
    }

    /// <summary>Puts houses in a circle that all look at the middle.</summary>
    private void Around(float radius, float start, Func<HouseRule> next, float gap)
    {
        HouseRule? due = null;
        for (float angle = start; angle < start + MathF.Tau;)
        {
            due ??= next();
            float used = 0f, facing = angle;
            if (TryHouse(due, half => new Plot(Center + Toward(facing) * (radius + (used = half.Y)), half, facing + MathF.PI), gap))
            {
                due = null;
                angle += 0.12f;
            }
            else
                angle += 0.06f;
        }
    }

    private void Stall(in Plot plot)
    {
        // Nobody sells anything right before a door.
        if (_lay != null && Meets(plot, _doors, 0f))
            return;
        var stall = On(plot);
        Goods.Stall(stall, _style with { Accent = _dice.Next(3) == 0 ? _style.Accent : Style.Hue(_dice.Between(0f, 1f), 0.75f, 0.95f) }, sells: true);
        _stands.Add(Stand.Behind(stall));
    }

    /// <summary>What stands about between houses.</summary>
    private void Clutter(bool city)
    {
        // Lamps where roads begin and end
        foreach (var (from, to, wide) in _roads.Where((_, i) => i % 2 == 0).ToList())
        {
            var way = Vector2.Normalize(to - from);
            var at = from + way * 1.2f + new Vector2(way.Y, -way.X) * (wide / 2f + 0.35f);
            if (Take(new Plot(at, new Vector2(0.2f), 0f), 0.05f))
                Goods.Lamp(On(new Plot(at, new Vector2(0.3f), AngleOf(new Vector2(-way.Y, way.X)))), _style);
        }
        int more = (int)(_room * (city ? 0.35f : 0.6f));
        for (int i = 0; i < more; i++)
            switch (_dice.Next(city ? 4 : 7))
            {
                case 0: Scatter(new Vector2(1f, 0.6f), 0.4f, m => Goods.Crates(m, _style, true), 8); break;
                case 1: Scatter(new Vector2(0.8f, 0.5f), 0.4f, m => { Goods.Barrel(m, -0.4f, 0f, _style); Goods.Barrel(m, 0.4f, 0.1f, _style); }, 8); break;
                case 2: Scatter(new Vector2(1.1f, 0.6f), 0.4f, m => Goods.Woodpile(m, _style), 8); break;
                case 3: Tree(1.6f); break;
                case 4: Scatter(new Vector2(1.4f), 0.6f, Goods.Haystack, 8); break;
                case 5: Scatter(new Vector2(1f, 2.7f), 0.5f, m => Goods.Cart(m, _style), 8); break;
                default:
                    var half = new Vector2(_dice.Between(2.2f, 4f), _dice.Between(2f, 3f));
                    Scatter(half, 0.8f, m => { Goods.Field(m, half.X * 2f, half.Y * 2f, _style, _withered); Goods.Pen(m, half.X * 2f, half.Y * 2f, _style); }, 12);
                    break;
            }
    }

    private void Tree(float room)
    {
        for (int i = 0; i < 12; i++)
        {
            var at = _lay != null ? new Vector2(_middle.X, _middle.Z) + _dice.InDisc(_full) : Center + Toward(_dice.Between(0f, MathF.Tau)) * _room * MathF.Sqrt(_dice.Between(0f, 1f));
            at = new Vector2(MathF.Round(at.X * 4f) / 4f, MathF.Round(at.Y * 4f) / 4f);
            if (!Take(new Plot(at, new Vector2(0.6f), 0f), room))
                continue;
            _trees.Add(at);
            return;
        }
    }

    // --- Farms ----------------------------------------------------------------------------------

    private void Farm()
    {
        float start = Start, turn = start + _dice.Between(-0.15f, 0.15f);
        float yard = Math.Clamp(_room * 0.2f, 6f, 9f);
        _ways.Add(new Plot(Center, new Vector2(yard * 0.85f), turn));
        Arrive(Center + Toward(start) * yard * 0.85f, Toward(start), 2.8f, 0.06f);
        int homes = _far ? 2 + _dice.Next(2) : 1;
        // The house at the back, a barn on each side, and whatever else there is room for
        var due = new List<(HouseRule Rule, float Angle)> { (HouseRule.House, MathF.PI), (HouseRule.Barn, MathF.PI / 2f), (_dice.Next(2) == 0 ? HouseRule.Storehouse : HouseRule.Barn, -MathF.PI / 2f) };
        foreach (var (rule, angle) in due)
            for (int i = 0; i < 6; i++)
                if (TryHouse(rule, half => new Plot(Center + Toward(turn + angle) * (yard + i * 0.7f + half.Y), half, turn + angle + MathF.PI), 1f))
                    break;
        for (int i = 1; i < homes; i++)
            for (int tries = 0; tries < 30; tries++)
            {
                var at = Center + Toward(_dice.Between(0f, MathF.Tau)) * (_crafted ? yard + _dice.Between(5f, 11f + tries * 0.4f) : _room * _dice.Between(0.5f, 0.9f));
                if (TryHouse(HouseRule.Cottage, half => new Plot(at, half, ToMiddle(at)), 2f))
                    break;
            }
        Raise(start);
        Square(Center, yard, Stuff.Soil, new Vector3(1.25f));
        Pave(Stuff.Soil, new Vector3(1.2f));
        Goods.Well(On(new Plot(Center + Toward(turn + 2.4f) * yard * 0.4f, new Vector2(1.2f), turn)), _style);
        if (_dice.Next(4) != 0)
            Scatter(new Vector2(5.2f), 1.5f, m => Tower.Mill(m, _style), 60, 0.4f, faces: at => AngleOf(at - Center));
        if (_dice.Next(2) == 0)
            // Where grain is kept
            Scatter(new Vector2(3.2f), 1f, m => Tower.Build(m, 8, 2.6f, 2, [new(0, 0)], _style with { Wall = Stuff.Planks, WallTint = _style.Wood * 1.2f }, stairs: false, pointed: true), 40, 0.25f, 0.8f, ToMiddle);
        // Fields all lie the same way, as plows go straight.
        for (int i = _crafted ? 60 : 0; i < 60; i++)
        {
            float big = i < 30 ? 1f : 0.6f;
            var half = new Vector2(_dice.Between(5f, 9f), _dice.Between(4f, 7f)) * big;
            float yaw = turn + _dice.Next(2) * MathF.PI / 2f;
            bool fenced = _dice.Next(2) == 0, animals = _dice.Next(5) == 0;
            Scatter(half, 1.1f, m =>
            {
                if (animals)
                    m.Within(0f, 0f, 0f).Box(half.X * 0.5f, 0f, -half.Y * 0.4f, 1.6f, 0.45f, 0.6f, Stuff.Planks, _style.Wood);
                else
                    Goods.Field(m, half.X * 2f, half.Y * 2f, _style, _withered);
                if (fenced || animals)
                    Goods.Pen(m, half.X * 2f, half.Y * 2f, _style);
            }, 3, 0.2f, faces: _ => yaw);
        }
        for (int i = (int)(_room * 0.35f); i > 0; i--)
            switch (_dice.Next(4))
            {
                case 0: Scatter(new Vector2(1.4f), 0.5f, Goods.Haystack, 10); break;
                case 1: Scatter(new Vector2(1f, 2.7f), 0.5f, m => Goods.Cart(m, _style), 10); break;
                case 2: Tree(1.5f); break;
                default: Scatter(new Vector2(1.1f, 0.6f), 0.4f, m => Goods.Woodpile(m, _style), 10); break;
            }
        _stands.Add((Center + Toward(turn + MathF.PI) * yard * 0.55f, turn));
    }

    // --- Ruins ----------------------------------------------------------------------------------

    private void Ruins()
    {
        int kind = _lay?.Ruin ?? _dice.Next(4);
        if (kind == 0)
        {
            Castle();
            return;
        }
        if (kind == 1)
        {
            Village(city: _dice.Next(2) == 0);
            return;
        }
        // A place where people once prayed: one large temple, smaller ones, and columns along the way
        float start = Start;
        var stone = _style.InStone;
        var half = new Vector2(MathF.Min(9f, _room * 0.27f), MathF.Min(14f, _room * 0.42f));
        var main = new Plot(Center - Toward(start) * _room * 0.12f, half, start);
        _plots.Add(main);
        Arrive(main.At + Toward(start) * (half.Y + 0.2f), Toward(start), 3.6f);
        Temple(On(main), half * 2f - new Vector2(1f), stone, chest: true);
        Square(main.At + Toward(start) * (half.Y + 3.5f), 4f, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        Raise(start);
        int more = 2 + (int)(_room / 14f);
        for (int i = 0; i < more; i++)
            switch (_dice.Next(4))
            {
                case 0: Scatter(new Vector2(4f, 5.5f), 2f, m => Temple(m, new Vector2(7f, 10f), stone, chest: true), 40, 0.35f, faces: ToMiddle); break;
                case 1: Scatter(new Vector2(3.8f), 2f, m => Tower.Build(m, 8, 3.4f, 2 + _dice.Next(2), [new(0, 0)], stone, stairs: false, pointed: false), 40, 0.35f, faces: ToMiddle); break;
                case 2: Scatter(new Vector2(1.2f), 1.5f, m => Goods.Statue(m, stone), 40, 0.25f, faces: ToMiddle); break;
                default: Scatter(new Vector2(4.5f, 1f), 1.5f, m => Arcade(m, stone), 40, 0.25f); break;
            }
        for (int i = (int)(_room * 0.5f); i > 0; i--)
            if (_dice.Next(3) == 0)
                Tree(1.2f);
            else
                Scatter(new Vector2(0.8f), 0.5f, m => Fallen(m, stone), 10);
    }

    /// <summary>A part of a column that lies on the ground.</summary>
    private static void Fallen(Mason m, Style style)
    {
        m.Box(0f, -0.15f, 0f, 1.3f, 0.7f, 0.7f, Stuff.Carved, style.Rock, 0.3f);
        m.Box(0.2f, -0.1f, 0.75f, 0.5f, 0.4f, 0.45f, Stuff.Carved, style.Rock, 1f, solid: false);
    }

    /// <summary>Columns with arches, or what is left of them.</summary>
    private static void Arcade(Mason m, Style style)
    {
        for (int i = 0; i < 4; i++)
        {
            m.Box((i - 1.5f) * 2.6f, -0.4f, 0f, 0.8f, 4f, 0.8f, Stuff.Carved, style.Rock);
            if (i > 0)
                m.Box((i - 2f) * 2.6f, 3.4f, 0f, 1.9f, 0.7f, 0.7f, Stuff.Carved, style.Rock);
        }
    }

    /// <summary>Steps on all sides, columns around a room with an altar, and a wide roof.</summary>
    private static void Temple(Mason m, Vector2 size, Style style, bool chest)
    {
        float w = size.X / 2f, d = size.Y / 2f, up = 0f;
        m.Its.Tall = 7f;
        const float each = 0.28f, tall = 4.2f;
        // Time leaves the steps alone.
        var ground = new Mason(m.Yard, new Mason.Job(m.Its.Dice, m.Its.Noise) { Middle = m.Its.Middle, Turn = m.Its.Turn }, m.Its.Middle, m.Facing);
        for (int i = 0; i < 3; i++, up += each)
            ground.Box(0f, i == 0 ? -House.Deep : up, 0f, 2f * (w - i * 0.4f), each + (i == 0 ? House.Deep : 0f), 2f * (d - i * 0.4f), Stuff.Carved, style.Rock * (1f + 0.05f * i));
        float cw = w - 1.35f, cd = d - 1.35f;
        int across = Math.Max(2, (int)MathF.Round(cw * 2f / 2.7f)), along = Math.Max(2, (int)MathF.Round(cd * 2f / 2.7f));
        void Column(float x, float z)
        {
            // Some fell entirely.
            if (m.Decays && m.Its.Dice.Next(6) == 0)
                return;
            var column = m.Show(Kit.Column, style, x, up, z, size: new Vector3(1f, tall / 4f, 1f), tall: tall);
            column.Box(x, up, z, 0.95f, 0.22f, 0.95f, Stuff.Carved, style.Rock);
            column.Drum(x, up + 0.22f, z, 0.72f, tall - 0.44f, Stuff.Carved, style.Rock);
            column.Box(x, up + tall - 0.22f, z, 0.95f, 0.22f, 0.95f, Stuff.Carved, style.Rock);
        }
        for (int i = 0; i <= across; i++)
            for (int s = -1; s <= 1; s += 2)
                // An even number of them would leave none in the middle, where the way in is.
                if (MathF.Abs(((float)i / across - 0.5f) * 2f * cw) is var x && (s < 0 || x > 0.9f))
                    Column(((float)i / across - 0.5f) * 2f * cw, s * cd);
        for (int i = 1; i < along; i++)
            for (int s = -1; s <= 1; s += 2)
                Column(s * cw, ((float)i / along - 0.5f) * 2f * cd);
        for (int s = -1; s <= 1; s += 2)
        {
            m.Box(0f, up + tall, s * cd, 2f * cw + 1f, 0.7f, 0.9f, Stuff.Carved, style.Rock);
            m.Box(s * cw, up + tall, 0f, 0.9f, 0.7f, 2f * cd - 0.9f, Stuff.Carved, style.Rock);
        }
        float rw = cw - 1.5f, rd = cd - 1.7f;
        if (rw > 1.4f && rd > 1.6f)
        {
            // The room inside, open toward the front
            var gap = new Mason.Gap(0f, 1.6f, 0f, 2.8f);
            for (int face = 0; face < 4; face++)
            {
                bool longs = face % 2 == 0;
                float half = longs ? rw : rd - 0.4f, aside = (longs ? rd : rw) - 0.2f, a = face * MathF.PI / 2f;
                m.Within(MathF.Sin(a) * aside, 0f, MathF.Cos(a) * aside, a).Wall(half * 2f, up, tall, 0.4f, Stuff.Carved, style.Rock * 0.95f, face == 0 ? [gap] : []);
            }
            ground.Box(0f, up, -rd + 1.1f, MathF.Min(2.4f, rw * 1.2f), 0.35f, 1.3f, Stuff.Carved, style.Rock * 1.1f);
            if (chest)
                m.Yard.Nooks.Add(new ChestSpot(m.Place(new Vector3(0f, up + 0.35f, -rd + 1.1f)), m.Facing));
        }
        else if (chest)
            m.Yard.Nooks.Add(new ChestSpot(m.Place(new Vector3(0f, up, -cd + 1.6f)), m.Facing));
        float angle = 0.36f, rise = (cw + 0.45f) * MathF.Tan(angle), length = (cw + 0.9f) / MathF.Cos(angle);
        var roof = m.Within(0f, up + tall + 0.7f, 0f, MathF.PI / 2f);
        for (int s = -1; s <= 1; s += 2)
        {
            roof.Slope(new Vector3(0f, rise - MathF.Sin(angle) * length / 2f + 0.1f, s * MathF.Cos(angle) * length / 2f), 2f * cd + 1.6f, 0.2f, length, s * angle, style.Roof, style.RoofTint);
            m.Gable(0f, up + tall + 0.7f, s * cd, 2f * cw + 0.9f, rise, 0.5f, Stuff.Carved, style.Rock);
        }
    }

    // --- Palaces and temples --------------------------------------------------------------------

    /// <summary>A straight avenue between columns and flowers, a fountain, and behind it a hall with slim towers and a wing on each side.</summary>
    private void Palace()
    {
        float start = Start, square = Math.Clamp(_room * 0.2f, 4.6f, 9f);
        Vector2 ahead = Toward(start), aside = new(ahead.Y, -ahead.X);
        var stone = _style.InStone;
        var court = Center + ahead * _room * 0.08f;
        Arrive(court + ahead * square * 0.8f, ahead, 4f);
        _ways.Add(new Plot(court, new Vector2(square * 0.94f), start));
        for (int tries = 0; tries < 16; tries++)
        {
            var rule = tries < 8 && _room > 30f ? HouseRule.Palace : HouseRule.Palace with { Wide = (8f, 11f), Deep = (6.5f, 8f) };
            var its = House.Draw(rule, stone, ref _dice);
            var half = its.Half + new Vector2(1.3f);
            var plot = new Plot(court - ahead * (square + half.Y + 1f + tries % 8 * 0.4f), half, start);
            if (!Take(plot, 1f))
                continue;
            _ways.Add(new Plot(plot.At + ahead * (half.Y + 0.7f), new Vector2(0.95f, 0.65f), start));
            // From the door to the court
            Road(plot.At + ahead * half.Y, court - ahead * square * 0.8f, 3f);
            var m = On(plot);
            House.Build(m, its, stone);
            Turrets(m, its, stone);
            _houses++;
            // Whoever speaks for the palace waits beside its door.
            _stands.Add((plot.At + ahead * (half.Y + 1.4f) + aside * 2.4f, start));
            break;
        }
        for (int s = -1; s <= 1; s += 2)
        {
            var side = aside * s;
            for (int tries = 0; tries < 8; tries++)
                if (TryHouse(tries < 4 ? HouseRule.Manor with { Wing = 0f, Tops = [Top.Hip] } : HouseRule.House with { Stone = true }, stone, half => new Plot(court + side * (square + 1.2f + half.Y + tries % 4 * 0.6f), half, AngleOf(-side)), 1f))
                    break;
            // Columns with arches along the avenue, as far as there is room, and flowers between them and the road
            for (float along = square + 6.5f; along < _room; along += 11.5f)
            {
                var at = court + ahead * along + side * 5.6f;
                if (Take(new Plot(at, new Vector2(4.5f, 0.6f), start + MathF.PI / 2f), 0.5f))
                    Arcade(On(new Plot(at, new Vector2(4.5f, 0.6f), start + MathF.PI / 2f)), stone);
                Bed(new Plot(at - side * 2.4f, new Vector2(3.6f, 0.6f), start + MathF.PI / 2f), 0.15f);
            }
        }
        Raise(start);
        Square(court, square, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        var middle = On(new Plot(court, new Vector2(2.4f), start));
        if (_dice.Next(3) == 0)
            Goods.Statue(middle, stone);
        else
            Goods.Fountain(middle, stone);
        int more = (int)(_room * 0.5f);
        for (int i = 0; i < more; i++)
            switch (_dice.Next(5))
            {
                case 0: Scatter(new Vector2(1.2f), 1f, m => Goods.Statue(m, stone), 12, 0.2f, faces: ToMiddle); break;
                case 1 or 2: Garden(); break;
                default: Tree(1.4f); break;
            }
    }

    /// <summary>Steps up to a large hall with columns, a round arena before it, and where the warriors sleep.</summary>
    private void Sanctuary()
    {
        float start = Start, ring = Math.Clamp(_room * 0.24f, 6f, 10f);
        var ahead = Toward(start);
        var stone = _style.InStone;
        var half = new Vector2(MathF.Min(9f, _room * 0.27f), MathF.Min(12f, _room * 0.32f));
        var arena = Center + ahead * _room * 0.24f;
        var main = new Plot(arena - ahead * (ring + half.Y + 1.2f), half, start);
        _plots.Add(main);
        _houses++;
        _ways.Add(new Plot(arena, new Vector2(ring), start));
        Road(main.At + ahead * (half.Y + 0.1f), arena - ahead * ring * 0.8f, 3.6f);
        Arrive(arena + ahead * ring * 0.8f, ahead, 3.6f);
        Temple(On(main), half * 2f - new Vector2(1f), stone, chest: true);
        Square(arena, ring, Stuff.Cobbles, stone.Rock * 0.9f);
        // A second ring, so that it is clear where one fights
        if (!_crafted)
            On(new Plot(arena, default, MathF.PI / 8f), 0f).Drum(0f, -0.3f, 0f, ring * 1.3f, 0.37f, Stuff.Carved, Vector3.Lerp(stone.Rock, stone.Accent, 0.45f), solid: false);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        for (int i = 0; i < 8; i++)
        {
            float angle = start + (i + 0.5f) * MathF.Tau / 8f;
            var pole = new Plot(arena + Toward(angle) * (ring + 0.9f), new Vector2(0.5f), angle + MathF.PI);
            if (Take(pole, 0.1f))
                Goods.Pole(On(pole), stone);
        }
        Raise(start);
        foreach (var rule in new[] { HouseRule.Barracks, HouseRule.Barracks, HouseRule.Smithy, HouseRule.Storehouse }.Take(_room > 34f ? 4 : 2))
            for (int tries = 0; tries < 30; tries++)
            {
                var at = Center + Toward(_dice.Between(0f, MathF.Tau)) * _room * _dice.Between(0.55f, 0.85f);
                if (TryHouse(rule, stone, size => new Plot(at, size, AngleOf(arena - at)), 1.4f))
                    break;
            }
        for (int i = _room > 34f ? 2 : 1; i > 0; i--)
            Scatter(new Vector2(3.9f), 1.3f, m => Tower.Build(m, 8, 3.5f, 3 + _dice.Next(3), [new(0, 0)], stone, stairs: true, pointed: true, chest: true), 60, 0.45f, faces: ToMiddle);
        for (int i = (int)(_room * 0.35f); i > 0; i--)
            switch (_dice.Next(4))
            {
                case 0: Scatter(new Vector2(1.2f), 1.2f, m => Goods.Statue(m, stone), 12, 0.3f, faces: ToMiddle); break;
                case 1: Garden(); break;
                default: Tree(1.4f); break;
            }
        _stands.Add((arena + new Vector2(ahead.Y, -ahead.X) * ring * 0.6f, start));
    }

    private void Bed(in Plot plot, float gap)
    {
        if (Take(plot, gap))
            Goods.Flowers(On(plot), plot.Half.X * 2f, plot.Half.Y * 2f, _style, _dice.Between(0f, 1f));
    }

    private void Garden()
    {
        if (_crafted)
        {
            Verge();
            return;
        }
        var half = new Vector2(_dice.Between(1f, 2.4f), _dice.Between(0.5f, 1.1f));
        float hue = _dice.Between(0f, 1f);
        // Two kinds of flowers for one island, and not all there are
        if (_lay != null)
            hue = _hue + (hue < 0.7f ? 0f : 0.13f);
        Scatter(half, 0.7f, m => Goods.Flowers(m, half.X * 2f, half.Y * 2f, _style, hue), 12);
    }

    /// <summary>What makes a place look the way it is known for, wherever there is still room.</summary>
    private void Adorn(IslandLook look, IslandTheme theme)
    {
        if (look == IslandLook.Flowery)
            for (int i = (int)(_room * 1.1f); i > 0; i--)
                Garden();
        else if (look == IslandLook.Overgrown)
            for (int i = (int)(_room * 0.9f); i > 0; i--)
                Tree(0.7f);
        else if (look is IslandLook.Rainbow or IslandLook.Autumn or IslandLook.Frosty or IslandLook.Crystal)
            for (int i = (int)(_room * 0.4f); i > 0; i--)
                switch (look)
                {
                    case IslandLook.Rainbow: Garden(); break;
                    case IslandLook.Autumn when i % 3 != 0: Scatter(new Vector2(0.9f, 0.7f), 0.3f, m => m.Show(Kit.Pumpkin, _style).Box(0f, 0f, 0.1f, 1.2f, 0.5f, 0.7f, Stuff.Planks), 12); break;
                    case IslandLook.Frosty when i % 4 == 0: Scatter(new Vector2(0.8f), 0.6f, m => m.Show(Kit.Snowman, _style with { Accent = Style.Hue(_dice.Between(0f, 1f), 0.8f, 0.95f) }).Box(0f, 0f, 0f, 0.8f, 2.2f, 0.8f, Stuff.Plaster), 12, faces: ToMiddle); break;
                    case IslandLook.Crystal or IslandLook.Frosty:
                        float size = _dice.Between(0.6f, 1.7f);
                        var color = look == IslandLook.Frosty ? new Vector3(0.6f, 1.1f, 1.7f) : i % 2 == 0 ? new Vector3(1.1f, 0.5f, 1.6f) : new Vector3(0.35f, 1.3f, 1.5f);
                        Scatter(new Vector2(0.65f * size), 0.3f, m => m.Show(Kit.Crystal, _style with { Accent = color }, size: new Vector3(size)).Box(0f, -0.2f, 0f, 0.9f * size, 1.5f * size, 0.9f * size, Stuff.Gem, color), 12);
                        break;
                    default: Tree(1f); break;
                }
        else if (look != IslandLook.Plain && theme is not (IslandTheme.Ruins or IslandTheme.Farm))
            for (int i = (int)(_room * 0.14f); i > 0; i--)
                Scatter(new Vector2(0.5f), 0.5f, m => Goods.Pole(m, _style.InStone), 12, faces: ToMiddle);
    }

    private Vector2? _siege;
    /// <summary>How far around it the ground is free.</summary>
    private float _lair;

    /// <summary>Finds a place for those who lie before the town: beside the way in, but not where people land. Before anything that fills the rest.</summary>
    private void Beset(float start)
    {
        for (int i = 0; i < 200 && _siege == null; i++)
        {
            // Further around, and then closer together, if there is no room, and always on the smallest islands
            _lair = i < 100 && _room > 30f ? 4.5f : 3.2f;
            var at = Center + Toward(start + (i % 2 == 0 ? 1f : -1f) * _dice.Between(0.5f, i % 100 < 50 ? 1.6f : 3.1f)) * (_room - _lair - _dice.Between(2f, 4f));
            if (Vector2.Distance(at, _landing) > 8.5f + _lair && Free(new Plot(at, new Vector2(_lair), 0f), 0f))
                _siege = at;
        }
        if (_siege is { } camp)
            _ways.Add(new Plot(camp, new Vector2(_lair), 0f));
    }

    /// <summary>What there is to see of what goes on.</summary>
    private void Stage(IslandEvent what)
    {
        var (middle, radius) = _squares.Count > 0 ? _squares[0] : (Center, 6f);
        switch (what)
        {
            case IslandEvent.Feast:
                // Around the square first, then along the roads
                for (int i = 0; i < 8; i++)
                {
                    float angle = AngleOf(_landing - Center) + (i + 0.5f) * MathF.Tau / 8f, wide = radius * 0.62f;
                    var at = middle + Toward(angle) * radius * 0.86f;
                    var end = new Vector2(Toward(angle).Y, -Toward(angle).X) * wide / 2f;
                    if (Spare(at + end) && Spare(at - end))
                        Goods.Garland(On(new Plot(at, default, angle)), wide, _style);
                }
                foreach (var road in _roads.Where((_, i) => i % 2 == 0).ToList())
                    if (Vector2.Distance((road.From + road.To) / 2f, middle) > radius + 2f && Vector2.Distance((road.From + road.To) / 2f, _landing) > 9f)
                        Hang(road, 0.7f);
                break;
            case IslandEvent.Rich:
                for (int i = 5 + (int)(_room * 0.35f); i > 0; i--)
                {
                    float size = _dice.Between(0.9f, 2.2f);
                    Scatter(new Vector2(size * 0.7f), 0.2f, m => Goods.Gold(m, size), 14);
                }
                break;
            case IslandEvent.Building:
                // At the backs of houses, where nobody walks
                int left = 2 + (int)(_room / 12f);
                foreach (var (home, floors) in _homes)
                    if (left > 0 && floors > 1 && new Plot(home.At - Toward(home.Yaw) * (home.Half.Y + 0.65f), new Vector2(1.7f, 0.65f), home.Yaw + MathF.PI) is var behind && Take(behind, 0f))
                    {
                        left--;
                        var site = On(behind).Within(0f, 0f, -0.75f);
                        var stands = site.Show(Kit.Scaffold, _style);
                        for (int i = 0; i < 6; i++)
                            stands.Box((i % 3 - 1) * 1.5f, 0f, i < 3 ? 0.15f : 1.05f, 0.1f, 5f, 0.1f, Stuff.Timber, _style.Wood);
                        for (int i = 0; i < 2; i++)
                            stands.Box(0f, 2.05f + i * 2f, 0.6f, 3.2f, 0.1f, 0.85f, Stuff.Planks, _style.Wood);
                    }
                for (int i = 4 + (int)(_room / 6f); i > 0; i--)
                    if (i % 3 != 0)
                        Scatter(new Vector2(0.95f, 0.65f), 0.3f, m => m.Show(Kit.Blocks, _style).Box(0f, 0f, 0f, 1.7f, 0.76f, 1.1f, Stuff.Carved, _style.Rock), 20);
                    else
                        Scatter(new Vector2(1.1f, 0.6f), 0.3f, m => Goods.Woodpile(m, _style), 20);
                break;
            case IslandEvent.Market:
                for (int i = 4 + (int)(_room / 9f); i > 0; i--)
                {
                    var hers = _style with { Accent = Style.Hue(_dice.Between(0f, 1f), 0.75f, 0.95f) };
                    Scatter(new Vector2(1.7f, 1.4f), 0.4f, m =>
                    {
                        Goods.Stall(m, hers, sells: true);
                        _stands.Add(Stand.Behind(m));
                    }, 40, 0.1f, 0.85f, ToMiddle);
                }
                break;
            case IslandEvent.Overrun or IslandEvent.Besieged:
                if (_siege is not { } camp)
                    break;
                for (int i = 0; i < 4; i++)
                {
                    float angle = AngleOf(Center - camp) + (i - 1.5f) * 0.75f;
                    Goods.Barricade(On(new Plot(camp + Toward(angle) * (_lair + 0.8f), default, angle)), _style);
                }
                for (int i = 0; i < 3 && what == IslandEvent.Besieged; i++)
                    Goods.Pole(On(new Plot(camp + Toward(i * MathF.Tau / 3f + 0.4f) * _lair * 0.8f, default, AngleOf(Center - camp))), _style with { Accent = new Vector3(0.5f, 0.05f, 0.06f), Rock = _style.Rock * 0.7f });
                break;
        }
    }

    // --- Castles --------------------------------------------------------------------------------

    private void Castle()
    {
        float start = Start, edge = _room - 12.5f;
        int sides = edge < 24f ? 4 : 5 + _dice.Next(edge > 32f ? 4 : 2);
        var stone = _style.InStone;
        // The road goes through the gate to the yard.
        Arrive(Center + Toward(start) * 3f, Toward(start), 3.4f, gate: edge + 5f);
        float reach = Tower.LeastForStairs + (_far ? _dice.Between(0f, 0.8f) : 0f);
        Curtain(edge, sides, start, [0], 0.06f, reach, stone);
        float inner = edge * MathF.Cos(MathF.PI / sides) - 2.2f;
        // The keep stands at the back, away from the gate, and higher than everything else
        var turret = new Vector2(1.3f);
        for (int tries = 0; tries < 21; tries++)
        {
            var rule = tries < 7 && inner > 20f ? HouseRule.Keep : tries < 14 && inner > 14f ? HouseRule.Keep with { Wide = (8f, 10f), Deep = (7f, 8.5f) } : HouseRule.Manor with { Wing = 0f, Wide = (8f, 10f), Deep = (6.5f, 7.5f) };
            var its = House.Draw(rule, stone, ref _dice);
            bool turrets = rule.Tops != null;
            var half = its.Half + (turrets ? turret : default);
            var plot = new Plot(Center - Toward(start) * MathF.Max(0f, inner - half.Y - 2f - tries % 7 * 0.6f), half, start);
            var door = new Plot(plot.At + Toward(start) * (half.Y + 0.7f), new Vector2(0.95f, 0.65f), start);
            if (!Take(plot, 1.1f))
                continue;
            Keep(door);
            var m = On(plot);
            House.Build(m, its, stone);
            _houses++;
            if (turrets)
                Turrets(m, its, stone);
            break;
        }
        // One tower that can be seen from far away, with a room at its very top
        int high = _dice.Next(3) + (_far ? 6 : 5);
        float wide = _dice.Between(3.5f, 4.3f);
        for (int tries = 0; tries < 60; tries++)
        {
            float angle = start + MathF.PI + (tries % 2 == 0 ? 1f : -1f) * _dice.Between(0.5f, 1.9f);
            var plot = new Plot(Center + Toward(angle) * (inner - wide - 0.7f - tries * 0.12f), new Vector2(wide + 0.3f), angle + MathF.PI);
            if (!Take(plot, 1.3f))
                continue;
            _ways.Add(new Plot(plot.At + Toward(plot.Yaw) * (wide + 1f), new Vector2(0.95f, 0.65f), plot.Yaw));
            Tower.Build(On(plot), 8, wide, high, [new(0, 0)], stone, stairs: true, pointed: true, chest: true);
            break;
        }
        Raise(start);
        var due = new List<HouseRule> { HouseRule.Barracks, HouseRule.Smithy, HouseRule.Barn, HouseRule.Chapel, HouseRule.Storehouse, HouseRule.Tavern, HouseRule.Barracks, HouseRule.House, HouseRule.House, HouseRule.Cottage };
        foreach (var rule in due.Take(2 + (int)(inner / 3.6f)))
            for (int tries = 0; tries < 26; tries++)
            {
                // With their backs to the wall, looking at the yard
                float angle = start + _dice.Between(0.5f, MathF.Tau - 0.5f), wall = edge * MathF.Cos(MathF.PI / sides) - 2.6f - tries * 0.1f;
                var at = Center + Toward(angle) * wall;
                if (TryHouse(rule, stone, half => new Plot(at - Toward(angle) * half.Y, half, angle + MathF.PI), 1.6f))
                    break;
            }
        Square(Center + Toward(start) * 1.5f, MathF.Min(7f, inner * 0.42f), Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.92f);
        Scatter(new Vector2(1.4f), 1f, m => Goods.Well(m, stone), 40, 0f, inner / _room * 0.8f);
        for (int i = 0; i < 2; i++)
            Scatter(new Vector2(1.8f, 1.5f), 1.2f, m =>
            {
                Goods.Stall(m, stone, sells: true);
                _stands.Add(Stand.Behind(m));
            }, 30, 0.1f, inner / _room * 0.8f, ToMiddle);
        for (int i = (int)(inner * 0.5f); i > 0; i--)
            switch (_dice.Next(4))
            {
                case 0: Scatter(new Vector2(1f, 0.6f), 0.5f, m => Goods.Crates(m, stone, true), 10, 0f, inner / _room); break;
                case 1: Scatter(new Vector2(0.5f), 0.5f, m => Goods.Barrel(m, 0f, 0f, stone), 10, 0f, inner / _room); break;
                case 2: Scatter(new Vector2(1f, 2.7f), 0.6f, m => Goods.Cart(m, stone), 10, 0f, inner / _room); break;
                default: Tree(1.8f); break;
            }
    }

    /// <summary>Slim round towers at the corners of a keep, with pointed roofs and flags. Nobody gets inside of these.</summary>
    private void Turrets(Mason m, House.Plan plan, Style style)
    {
        float x = plan.Wide / 2f + 0.75f, z = plan.Deep / 2f + 0.75f, tall = House.Tall(plan) + _dice.Between(2.5f, 4.5f), wide = 2.3f, spire = _dice.Between(3.6f, 5.5f);
        for (int i = 0; i < 4; i++)
        {
            (float sx, float sz) = (i % 2 == 0 ? -x : x, i < 2 ? -z : z);
            float up = tall + (i == 0 ? 2.5f : 0f);
            m.Drum(sx, -House.Deep, sz, wide, up + House.Deep, style.Wall, style.WallTint);
            m.Show(Kit.Cornice, style, sx, up - 0.25f, sz, size: new Vector3((wide / 2f + 0.3f) / 2.32f, 1f, (wide / 2f + 0.3f) / 2.32f)).Drum(sx, up, sz, wide + 0.4f, 0.35f, Stuff.Carved, style.Rock);
            m.Show(Kit.Spire, style, sx, up + 0.35f, sz, size: new Vector3((wide + 0.8f) / 8f, spire / 8f, (wide + 0.8f) / 8f)).Drum(sx, up + 0.35f, sz, wide + 0.8f, spire, style.Roof, style.RoofTint, cone: true);
            Goods.Flag(m, sx, up + 0.35f + spire, sz, style);
        }
    }

    /// <summary>
    /// A wall with towers at its corners that people can walk along on top. The stairs are in the towers.
    /// </summary>
    /// <param name="radius">How far the towers are from the middle.</param>
    /// <param name="gates">Which of its sides have a gate. The first one looks in the direction of <paramref name="start"/>.</param>
    /// <param name="uneven">How irregular it is.</param>
    private void Curtain(float radius, int sides, float start, IReadOnlyList<int> gates, float uneven, float reach, Style style)
    {
        const int floors = 2;
        const float thick = 1.8f, high = House.Sill + floors * House.Storey;
        bool pointed = _dice.Next(2) == 0;
        var corners = new Vector2[sides];
        for (int i = 0; i < sides; i++)
            // The gates stay where their roads are.
            corners[i] = Center + Toward(start + (i + 0.5f) * MathF.Tau / sides) * radius * (gates.Contains(i) || gates.Contains((i + 1) % sides) ? 1f : _dice.Between(1f - uneven, 1f + uneven));
        for (int i = 0; i < sides; i++)
        {
            Vector2 here = corners[i], next = corners[(i + 1) % sides], before = corners[(i + sides - 1) % sides];
            // One side looks along the wall to the next tower. The way in is on the side toward the middle.
            float yaw = AngleOf(next - here);
            int Side(Vector2 to) => ((int)MathF.Round(MathF.IEEERemainder(AngleOf(to - here) - yaw, MathF.Tau) / (MathF.Tau / 8f)) + 8) % 8;
            var plot = new Plot(here, new Vector2(reach + 0.1f), yaw);
            _plots.Add(plot);
            int extra = 1 + _dice.Next(3);
            Tower.Build(On(plot), 8, reach, floors + 1 + extra, [new(Side(Center), 0), new(0, floors), new(Side(before), floors)], style, stairs: true, pointed, chest: _dice.Next(3) == 0);

            // From this tower to the next one is side i + 1.
            float length = Vector2.Distance(here, next) - 2f * (reach - 0.35f);
            var wall = new Plot((here + next) / 2f, new Vector2(length / 2f, thick / 2f), yaw + MathF.PI / 2f);
            _plots.Add(wall with { Half = new Vector2(length / 2f, thick / 2f + 0.3f) });
            // Whoever works on it has Z pointing outward.
            bool flip = Vector2.Dot(Toward(wall.Yaw), wall.At - Center) < 0f;
            var m = On(wall with { Yaw = wall.Yaw + (flip ? MathF.PI : 0f) });
            m.Its.Half = new Vector2(1000f);
            m.Its.Tall = high + 1f;
            bool gate = gates.Contains((i + 1) % sides);
            m.Wall(length, -House.Deep, high + House.Deep, thick, style.Wall, style.WallTint, gate ? [new Mason.Gap(0f, 3.4f, House.Deep, House.Deep + 3.9f)] : []);
            m.Box(0f, high, thick / 2f - 0.2f, length, 0.55f, 0.4f, style.Wall, style.WallTint);
            House.Merlons(m.Within(0f, 0f, thick / 2f - 0.2f), length, high + 0.55f, 0.4f, style);
            if (!gate)
                continue;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Box(s * 2.75f, -House.Deep, thick / 2f + 0.5f, 1.9f, high + 2.6f + House.Deep, 1.1f, style.Wall, style.WallTint);
                m.Box(s * 2.75f, high + 2.6f, thick / 2f + 0.5f, 2.2f, 0.4f, 1.4f, style.Wall, style.WallTint * 0.9f);
                Goods.Banner(m, s * 2.75f, 5.4f, thick / 2f + 1.1f, 2.6f, style);
                // Its doors stand open.
                m.Show(Kit.GateLeaf, style, s * 1.75f, 0.05f, -thick / 2f - 0.8f).Box(s * 1.75f, 0.05f, -thick / 2f - 0.8f, 0.16f, 3.7f, 1.6f, Stuff.Planks, style.Wood, solid: false);
            }
            for (int s = -1; s <= 1 && !m.Decays; s += 2)
                m.Show(Kit.Arch, style, 0f, 0f, s * (thick / 2f + 0.1f), s > 0 ? 0f : MathF.PI);
            // The lower end of what they let down at night
            var bars = m.Show(Kit.Portcullis, style, 0f, 3.9f, 0.3f);
            for (int k = 0; k < 7 && !m.Decays; k++)
                bars.Box((k - 3) * 0.5f, 3.1f, 0.3f, 0.1f, 0.9f, 0.1f, Stuff.Iron, solid: false);
        }
    }
}
