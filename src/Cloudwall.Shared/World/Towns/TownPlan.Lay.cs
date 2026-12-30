using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>How a town follows its <see cref="Towns.Lay"/>: what stands on a slope and how one gets up to it, and which way roads take.</summary>
public sealed partial class TownPlan
{
    /// <summary>Null for towns from before there was such a thing. Those are all level, with a square in the middle.</summary>
    private readonly Lay? _lay;
    private readonly Func<float, float, float> _ground;
    /// <summary>How high something stands whose base was already built.</summary>
    private readonly Dictionary<Plot, float> _bases = [];
    private const float StepRise = 0.28f, StepRun = 0.36f;
    /// <summary>How deep the place before a door or the first stair of something is, above the steps that lead there.</summary>
    private const float DoorDeep = 0.4f;
    /// <summary>How far from the middle of a town steps must end. There is often a fountain or something else to walk around.</summary>
    private const float Amid = 3.4f;
    /// <summary>What is larger than this needs a base of its own on a slope. Everything else just stands a little crooked.</summary>
    private float _small = 1.95f, _usual = 1.95f;
    /// <summary>Whether what takes a plot is a house, which can stand on a base wherever it is.</summary>
    private bool _house;
    /// <summary>Whether a house may stand where it takes a high base.</summary>
    private bool _steep;

    private Vector2 Mid => new(_middle.X, _middle.Z);

    /// <summary>The way that a town looks. That isn't always exactly where people arrive.</summary>
    private float Start => AngleOf(_landing - Center) + (_lay?.Turn ?? 0f);

    private float GroundAt(Vector2 at) => _lay!.LevelAt(at - Mid, 0f) is { } level ? _middle.Y + level : _ground(at.X, at.Y);

    /// <summary>The lowest and the highest ground below something.</summary>
    private (float Low, float High) Survey(in Plot plot)
    {
        if (_lay!.LevelAt(plot.At - Mid, plot.Half.Length()) is { } level)
            return (_middle.Y + level, _middle.Y + level);
        Vector2 ahead = Toward(plot.Yaw), aside = new(ahead.Y, -ahead.X);
        int wide = Math.Max(1, (int)MathF.Ceiling(plot.Half.X * 2f / 1.2f)), deep = Math.Max(1, (int)MathF.Ceiling(plot.Half.Y * 2f / 1.2f));
        float low = float.MaxValue, high = float.MinValue;
        for (int i = 0; i <= wide; i++)
            for (int k = 0; k <= deep; k++)
            {
                var at = plot.At + aside * ((2f * i / wide - 1f) * plot.Half.X) + ahead * ((2f * k / deep - 1f) * plot.Half.Y);
                float y = Sampled(at);
                (low, high) = (MathF.Min(low, y), MathF.Max(high, y));
            }
        return (low, high);
    }

    private readonly float[] _sampled;
    private readonly int _samples;

    /// <summary>About how high the ground is. Many ask for the same places again and again.</summary>
    private float Sampled(Vector2 at)
    {
        const float each = 0.5f;
        int x = (int)MathF.Round((at.X - Mid.X) / each) + _samples / 2, z = (int)MathF.Round((at.Y - Mid.Y) / each) + _samples / 2;
        if (x < 0 || z < 0 || x >= _samples || z >= _samples)
            return _ground(at.X, at.Y);
        ref float known = ref _sampled[x * _samples + z];
        if (float.IsNaN(known))
            known = _ground(Mid.X + (x - _samples / 2) * each, Mid.Y + (z - _samples / 2) * each);
        return known;
    }

    /// <summary>The largest square inside of something round, so that no corners of its base stick out.</summary>
    private Plot Rounded(in Plot plot) => _lay == null ? plot : plot with { Half = plot.Half * 0.7f };

    private bool Large(in Plot plot) => MathF.Max(plot.Half.X, plot.Half.Y) > _small;

    /// <summary>Whether the ground is even enough for it.</summary>
    private bool Fits(in Plot plot)
    {
        var (low, high) = Survey(plot);
        float most = !Large(plot) ? _small > 2f ? 0.8f : 0.5f : _house ? _steep ? 5f : 2.8f : _lay!.Even ? 0.35f : MathF.Max(plot.Half.X, plot.Half.Y) > 5f ? _crafted ? 1.4f : 1.8f : _crafted ? 1.2f : 2.2f;
        return high - low <= most;
    }

    /// <summary>How high the base of something is, and whether there is anything of it to be seen.</summary>
    private (float Low, float Top, bool Seen) BaseOf(in Plot plot, float lift)
    {
        var (low, high) = Survey(plot);
        // Round towers reach a little farther than what was measured.
        if (_crafted && high - low > 0.02f)
            high += 0.05f;
        float top = MathF.Ceiling((high + lift) * 64f) / 64f;
        // On newer islands even a small slope gets one, or the ground would come through the floor on its higher side.
        return (low, top, top - low > (_crafted ? 0.06f : 0.22f));
    }

    /// <summary>How many steps lead from the front of a base down to the ground, or -1 if it is too far.</summary>
    private int StepsFrom(in Plot plot, float top)
    {
        var ahead = Toward(plot.Yaw);
        var front = plot.At + ahead * (plot.Half.Y + 0.15f + DoorDeep);
        for (int i = 1; i <= 16; i++)
            if (GroundAt(front + ahead * ((i - 0.5f) * StepRun)) >= top - i * StepRise - 0.05f)
                return i - 1;
        return -1;
    }

    /// <summary>What must stay free before something with so many steps.</summary>
    private static Plot WayUp(in Plot plot, int steps)
    {
        float half = (DoorDeep + steps * StepRun) / 2f + 0.55f;
        return new Plot(plot.At + Toward(plot.Yaw) * (plot.Half.Y + 0.2f + half), new Vector2(1.35f, half), plot.Yaw);
    }

    /// <summary>Makes sure that there is room for steps up to something, and keeps it free.</summary>
    private bool Climbs(in Plot plot, float lift)
    {
        if (_lay == null || !Large(plot) || MathF.Min(plot.Half.X, plot.Half.Y) < 1.3f)
            return true;
        var (_, top, seen) = BaseOf(plot, lift);
        if (!seen)
            return true;
        int steps = StepsFrom(plot, top);
        if (steps <= 0)
            return steps == 0;
        var way = WayUp(plot, steps);
        if (Meets(way, _plots, 0f) || way.DistanceTo(Center) < Amid || way.Reach(Mid) > _full - 0.5f)
            return false;
        // On a road only if they lead the same way, or they would block it
        if (steps > 2)
            foreach (var other in _ways)
                if (MathF.Abs(MathF.Sin(other.Yaw - plot.Yaw)) > 0.4f && way.Meets(other, -0.5f))
                    return false;
        Keep(way);
        return true;
    }

    /// <summary>Builds what something stands on, if the ground isn't level or it should be higher, and tells how high that is.</summary>
    private float Based(in Plot plot, float lift)
    {
        if (_bases.TryGetValue(plot, out float known))
            return known;
        if (!Large(plot))
            return MathF.Round(GroundAt(plot.At) * 64f) / 64f;
        var (low, top, seen) = BaseOf(plot, lift);
        // Without steps before it, the lowest side must not be too far down for the first step of its own.
        if (!seen && !_crafted)
            top = MathF.Min(top, MathF.Ceiling((low + 0.07f) * 64f) / 64f);
        _bases[plot] = top;
        if (!seen)
            return top;
        Vector3 at = new(MathF.Round(plot.At.X * 16f) / 16f, top, MathF.Round(plot.At.Y * 16f) / 16f);
        var m = new Mason(_yard, new Mason.Job(new Dice(1), _noise) { Middle = at }, at, plot.Yaw);
        var stone = _style.InStone;
        float wide = plot.Half.X * 2f + 0.3f, deep = plot.Half.Y * 2f + 0.3f, down = top - low + 0.7f;
        if (_lay!.Stilts && top - low > 0.9f && _house)
        {
            m.Box(0f, -down, 0f, wide, down - 0.02f, deep, Stuff.Timber, drawn: false);
            m.Box(0f, -0.3f, 0f, wide, 0.28f, deep, Stuff.Planks, _style.Wood, solid: false);
            int across = Math.Max(1, (int)(wide / 2.6f)), along = Math.Max(1, (int)(deep / 2.6f));
            for (int i = 0; i <= across; i++)
                for (int k = 0; k <= along; k++)
                    m.Box(((float)i / across - 0.5f) * (wide - 0.4f), -down, ((float)k / along - 0.5f) * (deep - 0.4f), 0.32f, down - 0.3f, 0.32f, Stuff.Timber, _style.Wood * 0.85f, solid: false);
        }
        else
        {
            m.Box(0f, -down, 0f, wide, down - 0.02f, deep, Stuff.Stone, stone.Rock * 0.92f);
            if (top - low > 1.1f && MathF.Min(wide, deep) > 2.5f)
                m.Box(0f, -0.3f, 0f, wide + 0.16f, 0.22f, deep + 0.16f, Stuff.Carved, stone.Rock, solid: false);
        }
        if (MathF.Min(plot.Half.X, plot.Half.Y) < 1.3f)
            return top;
        int steps = Math.Max(0, StepsFrom(plot, top));
        // What was put there without asking for a place needs its steps free as well.
        if (steps > 0 && WayUp(plot, steps) is var way && !_ways.Contains(way))
            Keep(way);
        float under = MathF.Max(down, steps * StepRise + 1f);
        // Where the ground only comes up to it further out, that bridges the gap.
        float before = steps > 0 ? DoorDeep : GroundAt(plot.At + Toward(plot.Yaw) * (plot.Half.Y + 0.25f)) < top - StepRise ? DoorDeep + StepRun : 0f;
        if (before > 0f)
            m.Box(0f, -under, (deep + before) / 2f, 2.1f, under - 0.02f, before + 0.01f, _lay.Stilts ? Stuff.Planks : Stuff.Carved, _lay.Stilts ? _style.Wood : stone.Rock);
        for (int i = 1; i <= steps; i++)
            m.Box(0f, -under, deep / 2f + DoorDeep + (i - 0.5f) * StepRun, 2.1f, under - i * StepRise, StepRun + 0.01f, _lay.Stilts ? Stuff.Planks : Stuff.Carved, (_lay.Stilts ? _style.Wood : stone.Rock) * (i % 2 == 0 ? 1f : 0.92f));
        return top;
    }

    // --- Houses ---------------------------------------------------------------------------------

    /// <summary>How many floors a house gets here, and how slim it is.</summary>
    private HouseRule Grown(HouseRule rule, Vector2 at)
    {
        if (_decay > 0.3f || rule.Use is Use.Stable or Use.Chapel or Use.Smithy)
            return rule;
        if (_around.Low)
            return rule.Tops == null && _lay!.Skyline is Skyline.Tall or Skyline.Towers && _dice.Next(3) == 0 ? rule with { Floors = (rule.Floors.Least, rule.Floors.Most + 1) } : rule;
        // Villages are low. One house or two may have a third floor.
        if (_crafted && _theme == IslandTheme.Village)
            return rule with { Floors = (Math.Min(rule.Floors.Least, 2), _lay!.Skyline switch { Skyline.Low => 1, Skyline.Mixed or Skyline.Towers => 2, _ => _dice.Next(7) == 0 ? 3 : 2 }) };
        HouseRule More(int more) => rule with { Floors = (Math.Clamp(rule.Floors.Least + more, 1, 7), Math.Clamp(rule.Floors.Most + more, 1, 8)) };
        float near = 1f - Math.Clamp(Vector2.Distance(at, Center) / _full, 0f, 1f);
        switch (_lay!.Skyline)
        {
            case Skyline.Low: return rule.Tops != null ? rule : rule with { Floors = (1, Math.Max(1, rule.Floors.Least)) };
            case Skyline.Tall: return More(1 + _dice.Next(2));
            case Skyline.Towers when rule.Use == Use.Home && _dice.Next(5) < 2:
                return rule with { Wide = (6.2f, 7f), Deep = (5.6f, 6.4f), Floors = (4, 7), Wing = 0f, Porch = 0f };
            case Skyline.Rising: return More((int)MathF.Round(near * 3.6f - 0.4f));
            case Skyline.Falling: return More((int)MathF.Round((1f - near) * 3.6f - 0.4f));
            default: return More(_dice.Next(4) == 0 ? 1 + _dice.Next(2) : 0);
        }
    }

    /// <summary>The same as <see cref="TryHouse(HouseRule, Style, Func{Vector2, Plot}, float)"/> where land isn't level.</summary>
    private bool Settle(HouseRule rule, Style style, Func<Vector2, Plot> where, float gap)
    {
        var its = House.Draw(Grown(rule, where(new Vector2(4f)).At), style, ref _dice);
        float lift = _lay!.Podiums && _dice.Next(3) != 0 ? _crafted ? _dice.Between(0.3f, 0.8f) : _dice.Between(0.5f, 2.2f) : 0f;
        var first = where(its.Half);
        for (int i = 0; i < 3; i++)
        {
            // A little further back there may be room for steps.
            var plot = first with { At = first.At - Toward(first.Yaw) * i * 1.6f };
            var door = new Plot(plot.At + Toward(plot.Yaw) * (its.Half.Y + 0.7f), new Vector2(0.95f, 0.65f), plot.Yaw);
            _house = true;
            bool taken = !_plots.Exists(p => p.Meets(door, 0f)) && Take(plot, gap, lift);
            if (taken)
            {
                Keep(door);
                int sides = _yard.Sides.Count;
                House.Build(On(plot, lift: lift), its, style.Next(ref _dice), spare: its.Floors > 2);
                if (_crafted)
                    _built[plot] = (rule.Use, sides, _yard.Sides.Count);
                _houses++;
                _homes.Add((plot, its.Floors));
            }
            _house = false;
            if (taken)
                return true;
            if (lift == 0f && _lay.LevelAt(first.At - Mid, its.Half.Length()) != null)
                return false;
        }
        return false;
    }

    /// <summary>A string of flags across a road, unless one of its posts would stand in something.</summary>
    private void Hang((Vector2 From, Vector2 To, float Wide) road, float more)
    {
        var at = new Plot((road.From + road.To) / 2f, default, AngleOf(road.To - road.From));
        var aside = new Vector2(Toward(at.Yaw).Y, -Toward(at.Yaw).X) * (road.Wide + more) / 2f;
        if (!Spare(at.At + aside) || !Spare(at.At - aside))
            return;
        Goods.Garland(On(at), road.Wide + more, _style);
    }

    /// <summary>A narrow way from the front of a house to the next road or open place, if nothing stands in between.</summary>
    private void Lane(in Plot plot)
    {
        var ahead = Toward(plot.Yaw);
        float out1 = plot.Half.Y + 0.6f;
        if (Large(plot) && BaseOf(plot, 0f) is { Seen: true } its)
            out1 += DoorDeep + Math.Max(0, StepsFrom(plot, its.Top)) * StepRun;
        var from = plot.At + ahead * out1;
        Vector2 to = default;
        float least = 34f;
        foreach (var (a, b, wide) in _roads)
        {
            var on = Closest(a, b, from);
            if (Vector2.Distance(on, from) - wide / 2f is var away && away < least)
                (least, to) = (away, on);
        }
        foreach (var (at, radius) in _squares.Concat(_lay!.Courts))
            if (Vector2.Distance(at, from) - radius is var away && away < least)
                (least, to) = (away, at + Vector2.Normalize(from - at) * radius * 0.8f);
        if (least is < 1f or >= 34f)
            return;
        for (int tries = 0; tries < 5; tries++)
        {
            Vector2 along = to - from, bend = new Vector2(-along.Y, along.X) * _dice.Between(-0.1f, 0.1f) * (tries + 1);
            Vector2[] points = [from, from + along * 0.35f + bend, from + along * 0.7f + bend * 0.8f, to];
            if (Clear(points, 1.7f, plot))
            {
                Lead(points, 1.7f);
                return;
            }
        }
    }

    private static Vector2 Closest(Vector2 a, Vector2 b, Vector2 to) => a + (b - a) * Math.Clamp(Vector2.Dot(to - a, b - a) / MathF.Max(0.01f, (b - a).LengthSquared()), 0f, 1f);

    // --- Roads ----------------------------------------------------------------------------------

    /// <summary>Whether a road could go along there without anything in its way.</summary>
    private bool Clear(IReadOnlyList<Vector2> points, float wide, Plot? but = null)
    {
        for (int i = 1; i < points.Count; i++)
        {
            var piece = new Plot((points[i - 1] + points[i]) / 2f, new Vector2(wide / 2f, Vector2.Distance(points[i - 1], points[i]) / 2f), AngleOf(points[i] - points[i - 1]));
            foreach (var plot in _plots)
                if (plot != but ? plot.Meets(piece, 0.1f) : i > 1 && plot.Meets(piece, -0.1f) || i == 1 && Vector2.Dot(points[1] - points[0], Toward(plot.Yaw)) < 0f)
                    return false;
        }
        return true;
    }

    /// <summary>Places along all roads, always as far apart.</summary>
    private List<(Vector2 At, float Yaw)> Marks(float each)
    {
        var marks = new List<(Vector2, float)>();
        float left = each / 2f;
        foreach (var (from, to, _) in _roads)
        {
            float length = Vector2.Distance(from, to);
            for (; left < length; left += each)
                marks.Add((Vector2.Lerp(from, to, left / length), AngleOf(to - from)));
            left -= length;
        }
        return marks;
    }

    private void Lead(IReadOnlyList<Vector2> points, float wide)
    {
        for (int i = 1; i < points.Count; i++)
            Road(points[i - 1], points[i], wide);
    }

    private Vector2 Kept(Vector2 at, float edge = 3f) => at - Mid is var off && off.Length() > _full - edge ? Mid + Vector2.Normalize(off) * (_full - edge) : at;

    /// <summary>A way between two places, in a few straight parts.</summary>
    private List<Vector2> Path(Vector2 from, Vector2 to, Approach kind, float strength = 1f)
    {
        Vector2 along = to - from, aside = new(-along.Y, along.X);
        float length = along.Length(), side = _dice.Next(2) * 2 - 1;
        int parts = kind switch { Approach.Straight => 1, Approach.Zigzag => 2 + _dice.Next(3), Approach.Arc => 7, _ => 5 };
        float bend = side * strength * kind switch { Approach.Winding => _dice.Between(0.06f, 0.22f), Approach.Arc or Approach.Fork => _dice.Between(0.24f, 0.46f), Approach.Trail => _dice.Between(0f, 0.15f), _ => 0.17f };
        var points = new List<Vector2> { from };
        for (int i = 1; i < parts; i++)
        {
            float t = (float)i / parts;
            float off = kind switch
            {
                Approach.Zigzag => (i % 2 == 0 ? 1f : -1f) * MathF.Min(0.24f, 9f / length) * side * strength,
                Approach.Wander => _dice.Between(-1f, 1f) * MathF.Min(0.17f, 6f / length) * strength,
                Approach.Winding => bend * MathF.Sin(t * MathF.Tau),
                _ => bend * MathF.Sin(t * MathF.PI),
            };
            points.Add(Kept(from + along * t + aside * off));
        }
        points.Add(to);
        return points;
    }

    /// <summary>The way from a place to where people arrive.</summary>
    /// <param name="ahead">Which way it leaves that place.</param>
    /// <param name="bend">How much it bends where there is no <see cref="Towns.Lay"/>.</param>
    /// <param name="gate">How far from the middle it goes straight, because of a gate.</param>
    private void Arrive(Vector2 from, Vector2 ahead, float wide, float bend = 0f, float gate = 0f)
    {
        if (_lay == null)
        {
            if (bend == 0f)
                Road(from, _landing - ahead * 4.8f, wide);
            else
                Winding(from, _landing - ahead * 4.8f, wide, bend);
            return;
        }
        if (gate > 0f)
        {
            var before = Center + ahead * gate;
            Road(from, before, wide);
            from = before;
        }
        if (Vector2.Distance(from, _landing) < 5.5f)
            return;
        var to = _landing + Vector2.Normalize(from - _landing) * 4.8f;
        for (int tries = 0; tries < 12; tries++)
        {
            var points = Path(from, to, tries < 8 ? _lay.Approach : (Approach)_dice.Next(5), gate > 0f ? 0.3f : 1f - tries * 0.05f);
            if (!Clear(points, wide))
                continue;
            if (_lay.Approach == Approach.Trail && tries < 8 && gate == 0f)
            {
                // Nothing but room to walk
                for (int i = 1; i < points.Count; i++)
                    _ways.Add(new Plot((points[i - 1] + points[i]) / 2f, new Vector2(wide / 2f, Vector2.Distance(points[i - 1], points[i]) / 2f), AngleOf(points[i] - points[i - 1])));
                return;
            }
            Lead(points, wide);
            if (_lay.Approach == Approach.Fork && gate == 0f)
            {
                // The other one goes around the other side.
                var middle = (from + to) / 2f;
                List<Vector2> other = [.. points.Select(p => Closest(from, to, p) is var on ? Kept(on * 2f - p) : middle)];
                if (Clear(other, wide * 0.7f))
                    Lead(other, wide * 0.7f);
            }
            return;
        }
        Road(from, to, wide);
    }

    private (Stuff Stuff, Vector3 Tint)? _paving;
    private int _laid;

    private void Drape(Vector2 at, float wide, float deep, float yaw, Stuff stuff, Vector3 tint, float high, bool round = false, float hole = 0f)
    {
        Vector3 center = new(MathF.Round(at.X * 256f) / 256f, MathF.Round(GroundAt(at) * 256f) / 256f, MathF.Round(at.Y * 256f) / 256f);
        _yard.Parts.Add(new Part(Form.Drape, center, new Vector3(wide, high * 2f, deep), Mason.Yaw(yaw), stuff, tint, round ? hole > 0f ? hole / wide : 1f : 0f));
    }

    /// <summary>Covers all roads that aren't covered yet. They follow the ground.</summary>
    private void Lay(Stuff stuff, Vector3 tint)
    {
        _paving = (stuff, tint);
        bool whole = _roads.Sum(r => Vector2.Distance(r.From, r.To)) > 260f || _lay!.Paving == Paving.Whole;
        var dice = new Dice((uint)_roads.Count * 7919u + 5u);
        for (; _laid < _roads.Count; _laid++)
        {
            var (from, to, wide) = _roads[_laid];
            float length = Vector2.Distance(from, to), yaw = AngleOf(to - from);
            var way = (to - from) / length;
            if (whole)
            {
                // An edge of darker stone, below all roads so that it never crosses one
                if (_crafted && stuff == Stuff.Cobbles)
                    Drape((from + to) / 2f, wide + 0.4f, length, yaw, Stuff.Carved, tint * 0.72f, 0.02f);
                Drape((from + to) / 2f, wide, length, yaw, stuff, tint, 0.035f + 0.003f * (_laid % 4));
                Drape(to, wide, wide, yaw, stuff, tint, 0.034f, round: true);
            }
            else if (_lay!.Paving == Paving.Slabs)
                for (float along = 0.7f; along < length; along += 1.55f)
                    Drape(from + way * along, wide * dice.Between(0.7f, 0.95f), 1.2f, yaw + dice.Between(-0.08f, 0.08f), stuff, tint * dice.Between(0.88f, 1.05f), 0.04f);
            else
                for (float along = 0.5f; along < length; along += 1.05f)
                    for (int s = wide > 2.4f ? -1 : 0; s <= 1; s += wide > 2.4f ? 2 : 3)
                    {
                        float size = dice.Between(0.8f, 1.25f);
                        Drape(from + way * (along + dice.Between(-0.15f, 0.15f)) + new Vector2(way.Y, -way.X) * (s * wide * 0.25f + dice.Between(-0.12f, 0.12f)), size, size * 0.9f, yaw + dice.Between(-0.5f, 0.5f), stuff, tint * dice.Between(0.85f, 1.05f), 0.04f, round: true);
                    }
        }
    }

    /// <summary>Covers an open place in the shape that all of them have on this island.</summary>
    private void Spread(Vector2 at, float radius, Stuff stuff, Vector3 tint)
    {
        _squares.Add((at, radius));
        const float high = 0.055f;
        float yaw = _lay!.Grain;
        Vector2 along = Toward(yaw), across = new(along.Y, -along.X);
        if (_crafted)
        {
            Floored(at, radius, yaw, stuff, tint);
            return;
        }
        switch (_lay.Court)
        {
            case Court.Square: Drape(at, radius * 1.8f, radius * 1.8f, yaw, stuff, tint, high); break;
            case Court.Long: Drape(at, radius * 1.3f, radius * 2.3f, yaw, stuff, tint, high); break;
            case Court.Cross:
                Drape(at, radius * 0.95f, radius * 2.2f, yaw, stuff, tint, high);
                Drape(at, radius * 2.2f, radius * 0.95f, yaw, stuff, tint, high + 0.004f);
                break;
            case Court.Patches:
                for (int i = 0; i < 5; i++)
                {
                    float size = radius * _dice.Between(0.8f, 1.3f);
                    Drape(at + (i == 0 ? default : _dice.InDisc(radius * 0.75f)), size, size * _dice.Between(0.7f, 1f), _dice.Between(0f, 3f), stuff, tint, high + 0.003f * i, round: true);
                }
                break;
            case Court.Wedge:
                // Wide on one side and narrow on the other
                for (int i = 0; i < 4; i++)
                    Drape(at + along * radius * ((i + 0.5f) / 2f - 1f), radius * (0.7f + i * 0.42f), radius * 0.52f, yaw, stuff, tint, high + 0.002f * i);
                break;
            default: Drape(at, radius * 2f, radius * 2f, yaw, stuff, tint, high, round: true); break;
        }
    }

    /// <summary>An open place that looks laid by someone: with an edge, and with a pattern around its middle.</summary>
    private void Floored(Vector2 at, float radius, float yaw, Stuff stuff, Vector3 tint)
    {
        if (stuff != Stuff.Cobbles)
        {
            Drape(at, radius * 2.1f, radius * 2.1f, yaw, stuff, tint * 0.86f, 0.045f, round: true, hole: radius * 1.78f);
            Drape(at, radius * 1.8f, radius * 1.8f, yaw, stuff, tint, 0.065f, round: true);
            return;
        }
        var (edge, light) = (tint * 0.72f, Vector3.Lerp(tint, _style.WallTint, 0.25f) * 1.05f);
        if (_lay!.Court is Court.Round or Court.Patches)
            Ring(at, radius, stuff, tint, radius * 1.24f - 0.05f);
        else
        {
            var (wide, deep) = _lay.Court == Court.Long ? (radius * 1.3f, radius * 2.3f) : (radius * 1.85f, radius * 1.85f);
            Drape(at, wide + 0.6f, deep + 0.6f, yaw, Stuff.Carved, edge, 0.028f);
            Drape(at, wide, deep, yaw, stuff, tint, 0.07f);
            // On uneven ground what lies on top would sink into it here and there.
            if (_lay.LevelAt(at - Mid, radius) == null)
                return;
        }
        // Rings around whatever stands in its middle
        float inner = radius * 0.62f;
        Drape(at, inner * 2f, inner * 2f, yaw, Stuff.Carved, edge, 0.085f, round: true, hole: inner * 2f - 0.65f);
        Drape(at, inner * 2f - 0.6f, inner * 2f - 0.6f, yaw, stuff, light, 0.1f, round: true, hole: inner - 0.05f);
        Drape(at, inner, inner, yaw, Stuff.Carved, edge * 1.15f, 0.115f, round: true);
    }

    // --- Homes ----------------------------------------------------------------------------------

    /// <summary>Homes in whichever pattern this island has, and ways that lead to them.</summary>
    private void Dwell(int many, Vector2 to, float from, Style? style, HouseRule[] rules)
    {
        float turn = _lay!.Grain, side = _dice.Between(0f, MathF.Tau), row = _dice.Between(12f, 16f);
        var groups = Enumerable.Range(0, 2 + many / 6).Select(_ => Kept(Mid + Toward(_dice.Between(0f, MathF.Tau)) * _full * _dice.Between(0.5f, 0.8f), 9f)).ToArray();
        for (int i = 0; i < many; i++)
            for (int tries = 0; tries < 60; tries++)
            {
                Vector2 at;
                float yaw;
                switch (tries < 40 ? _lay.Grouping : Grouping.Loose)
                {
                    case Grouping.Rows:
                    {
                        // Straight rows that all look the same way
                        Vector2 along = Toward(turn), across = new(along.Y, -along.X);
                        int which = _dice.Next(5) - 2;
                        (at, yaw) = (Center + along * which * row + across * _dice.Between(-1f, 1f) * _full, turn);
                        break;
                    }
                    case Grouping.Clusters:
                    {
                        var group = groups[i % groups.Length];
                        at = group + Toward(_dice.Between(0f, MathF.Tau)) * _dice.Between(5.5f, 9f + tries * 0.25f);
                        yaw = AngleOf(group - at);
                        break;
                    }
                    case Grouping.Arc:
                    {
                        float angle = side + (i - many / 2f) * 9.5f / (from + 5f) + _dice.Between(-0.05f, 0.05f) * tries;
                        at = to + Toward(angle) * (from + 3f + tries * 0.2f);
                        yaw = angle + MathF.PI;
                        break;
                    }
                    case Grouping.Along when _roads.Count > 0:
                    {
                        var (a, b, wide) = _roads[_dice.Next(_roads.Count)];
                        var way = Vector2.Normalize(b - a);
                        var aside = new Vector2(way.Y, -way.X) * (_dice.Next(2) * 2 - 1);
                        at = Vector2.Lerp(a, b, _dice.Between(0f, 1f)) + aside * (wide / 2f + _dice.Between(4f, 6.5f));
                        yaw = AngleOf(-aside);
                        break;
                    }
                    case Grouping.Rim:
                    {
                        float angle = side + i * MathF.Tau / many + _dice.Between(-0.03f, 0.03f) * tries;
                        at = Mid + Toward(angle) * (_full - 5.5f - tries * 0.1f);
                        yaw = angle + (i % 3 == 0 ? 0f : MathF.PI);
                        break;
                    }
                    case Grouping.Uphill:
                    {
                        // The highest of a few places, looking down
                        at = Enumerable.Range(0, 5).Select(_ => Mid + _dice.InDisc(_full - 5f)).MaxBy(p => _ground(p.X, p.Y));
                        var down = new Vector2(_ground(at.X - 1f, at.Y) - _ground(at.X + 1f, at.Y), _ground(at.X, at.Y - 1f) - _ground(at.X, at.Y + 1f));
                        yaw = AngleOf(down.Length() > 0.05f ? down : to - at);
                        break;
                    }
                    case Grouping.OneSide:
                        at = Mid + Toward(side + _dice.Between(-0.8f, 0.8f)) * _full * _dice.Between(0.35f, 0.92f);
                        yaw = AngleOf(to - at);
                        break;
                    default:
                        at = Mid + _dice.InDisc(_full - 4f);
                        yaw = AngleOf(to - at) + _dice.Between(-0.8f, 0.8f);
                        break;
                }
                // A small place stays together.
                if (_crafted && Near(MathF.Min(from, _room * 0.45f), many) is var near && Vector2.Distance(at, to) is var out1 && out1 > near)
                    at = to + (at - to) / out1 * near * _dice.Between(0.72f, 1f);
                if (Vector2.Distance(at, to) < MathF.Min(from, _room * 0.45f) || !TryHouse(tries < 40 ? rules[i % rules.Length] : HouseRule.Cottage, style ?? Theirs(), half => new Plot(at, half, yaw), 1.2f))
                    continue;
                if (_lay.Lanes && !_crafted)
                    Lane(_homes[^1].Plot);
                break;
            }
    }
}
