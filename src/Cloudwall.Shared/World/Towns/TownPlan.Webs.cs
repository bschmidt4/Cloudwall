using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>Villages and cities whose roads follow one of many patterns, with houses along them.</summary>
public sealed partial class TownPlan
{
    /// <summary>How far from the middle roads may go inside of a wall, or 0 if there is none.</summary>
    private float _within;

    private bool Roomy(Vector2 at) => _within > 0f ? Vector2.Distance(at, Center) < _within - 4f : Vector2.Distance(at, Mid) < _full - 4f;

    /// <summary>A road that starts in a direction and goes on until it is long enough or the land ends.</summary>
    /// <param name="curve">How much it turns, in radians a meter.</param>
    private Vector2 Walk(Vector2 from, float angle, float length, float wide, float curve = 0f, float sway = 0f)
    {
        const float each = 9f;
        for (float gone = 0f; gone < length; gone += each)
        {
            angle += curve * each + (sway > 0f ? _dice.Between(-sway, sway) : 0f);
            var next = from + Toward(angle) * MathF.Min(each, length - gone);
            if (!Roomy(next))
                break;
            Road(from, next, wide);
            from = next;
        }
        return from;
    }

    private void Weave(bool city, float wide)
    {
        var (middle, square) = _lay!.Courts[0];
        float grain = _lay.Grain, block = city ? _dice.Between(18f, 25f) : _dice.Between(20f, 29f), curve = _dice.Between(-0.018f, 0.018f), sway = _dice.Between(0f, 0.22f), narrow = wide * 0.8f;
        Vector2 along = Toward(grain), across = new(along.Y, -along.X);
        Vector2 Out(float angle) => middle + Toward(angle) * square * 0.85f;
        switch (_lay.Web)
        {
            case Web.Star:
            {
                int arms = 3 + _dice.Next(city ? 5 : 4);
                float angle = grain;
                for (int i = 0; i < arms; i++, angle += MathF.Tau / arms * _dice.Between(0.65f, 1.35f))
                    Walk(Out(angle), angle, _full * _dice.Between(0.4f, 1.6f), wide, curve, sway);
                // A part of a ring, off to one side
                if (_dice.Next(2) == 0 && _full > 34f)
                    Walk(middle + Toward(grain) * block * 1.1f, grain + MathF.PI / 2f, _full * _dice.Between(0.8f, 2.4f), narrow, 1f / (block * 1.1f));
                break;
            }
            case Web.Street:
                for (int s = 0; s < 2; s++)
                {
                    int first = _roads.Count;
                    Walk(Out(grain + s * MathF.PI), grain + s * MathF.PI, _full * 2f, wide * 1.15f, s == 0 ? curve : -curve * _dice.Between(-1f, 1f), sway * 0.6f);
                    foreach (var (from, to, _) in _roads.Skip(first).ToList())
                        if (_dice.Next(3) == 0)
                            Walk(to, AngleOf(to - from) + (_dice.Next(2) * 2 - 1) * _dice.Between(1.1f, 1.7f), _dice.Between(12f, 26f), narrow, curve);
                }
                break;
            case Web.Grid:
            {
                float other = block * _dice.Between(0.8f, 1.5f);
                int most = (int)(_full * 2f / block) + 1;
                Vector2 Corner(int x, int z) => middle + across * ((x + 0.5f) * other) + along * ((z + 0.5f) * block);
                for (int x = -most; x <= most; x++)
                    for (int z = -most; z <= most; z++)
                    {
                        if (!Roomy(Corner(x, z)))
                            continue;
                        if (Roomy(Corner(x + 1, z)) && _dice.Next(7) != 0)
                            Road(Corner(x, z), Corner(x + 1, z), x % 2 == 0 ? wide : narrow);
                        if (Roomy(Corner(x, z + 1)) && _dice.Next(7) != 0)
                            Road(Corner(x, z), Corner(x, z + 1), narrow);
                    }
                break;
            }
            case Web.Ladder:
            {
                float half = _dice.Between(10f, 15f);
                for (int s = -1; s <= 1; s += 2)
                    for (int q = 0; q < 2; q++)
                        Walk(middle + across * s * half, grain + q * MathF.PI, _full * _dice.Between(0.7f, 1.6f), wide, q == 0 ? curve : -curve);
                for (float at = -_full; at < _full; at += block)
                    if (Roomy(middle + along * at + across * half) && Roomy(middle + along * at - across * half) && _dice.Next(5) != 0)
                        Road(middle + along * at + across * half, middle + along * (at + _dice.Between(-4f, 4f)) - across * half, narrow);
                break;
            }
            case Web.Crooked:
            {
                // Grows like a tree does, wherever there is room, without any plan
                var ends = new List<(Vector2 At, float Way)> { (Out(grain), grain), (Out(grain + 2.4f), grain + 2.4f), (Out(grain - 2f), grain - 2f) };
                for (int tries = 0, most = (int)(_full * (city ? 0.95f : 0.55f)); tries < 260 && _roads.Count < most; tries++)
                {
                    var (at, way) = ends[_dice.Next(ends.Count)];
                    float turned = way + (_dice.Next(3) == 0 ? (_dice.Next(2) * 2 - 1) * _dice.Between(0.9f, 1.7f) : _dice.Between(-0.55f, 0.55f));
                    var next = at + Toward(turned) * _dice.Between(8f, 14f);
                    if (!Roomy(next) || Vector2.Distance(next, middle) < square + 6f || ends.Exists(e => e.At != at && Vector2.Distance(e.At, next) < 11.5f))
                        continue;
                    Road(at, next, _roads.Count < 8 ? wide : narrow);
                    ends.Add((next, turned));
                }
                break;
            }
            case Web.Crescent:
            {
                // Curved streets around a place that is off to the side
                var hub = middle + along * _full * _dice.Between(0.5f, 1f);
                float first = Vector2.Distance(hub, middle);
                for (float r = first % block + 6f; r < first + _full * 1.4f; r += block)
                {
                    Vector2? last = null;
                    for (float a = 0f; a <= MathF.Tau + 0.01f; a += 9f / r)
                    {
                        var at = hub + Toward(grain + a) * r;
                        if (last is { } before && Roomy(at) && Vector2.Distance((before + at) / 2f, middle) > square * 0.7f)
                            Road(before, at, narrow);
                        last = Roomy(at) ? at : null;
                    }
                }
                Walk(Out(grain + MathF.PI), grain + MathF.PI, _full * 1.6f, wide);
                Walk(Out(grain), grain, _full * _dice.Between(0.2f, 1f), wide);
                break;
            }
            case Web.Spiral:
            {
                float r = square + 1f, angle = grain, side = _dice.Next(2) * 2 - 1;
                var last = Out(grain);
                while (r < _full * 1.5f)
                {
                    float step = 8.5f / MathF.Max(8f, r);
                    (angle, r) = (angle + side * step, r + step * block * 0.9f / MathF.Tau);
                    var next = middle + Toward(angle) * r;
                    if (Roomy(next) && Roomy(last))
                        Road(last, next, wide);
                    last = next;
                }
                break;
            }
            case Web.Switchback:
            {
                // To and fro, a little further up each time
                float half = _full * _dice.Between(0.4f, 0.7f), side = _dice.Next(2) * 2 - 1;
                Vector2? last = null;
                for (float at = -_full; at < _full; at += block * 0.8f, side = -side)
                {
                    var next = Mid + along * at + across * side * half;
                    for (int i = 0; i < 12 && !Roomy(next); i++)
                        next -= across * side * half / 6f;
                    if (!Roomy(next))
                        continue;
                    if (last is { } before)
                    {
                        // Not across the square
                        if (Vector2.Distance(Closest(before, next, middle), middle) is var near && near < square)
                            next += along * (square - near + 1f);
                        if (Roomy(next))
                            Lead([before, Vector2.Lerp(before, next, 0.35f), Vector2.Lerp(before, next, 0.7f), next], wide);
                        else
                            continue;
                    }
                    last = next;
                }
                break;
            }
            case Web.Rim:
            {
                float r = _within > 0f ? _within - 8f : _full * _dice.Between(0.6f, 0.78f), part = _dice.Between(0.55f, 1f) * MathF.Tau;
                var hub = _within > 0f ? Center : Mid;
                Vector2? last = null;
                for (float a = 0f; a < part; a += 9f / r)
                {
                    var next = hub + Toward(grain + a) * (r + 3f * MathF.Sin(a * 3f + grain));
                    if (last is { } before && Roomy(next))
                        Road(before, next, wide);
                    last = Roomy(next) ? next : null;
                }
                foreach (float a in (ReadOnlySpan<float>)[grain + part * 0.2f, grain + part * 0.7f])
                    if (hub + Toward(a) * r is var to && Vector2.Distance(to, middle) > square + 5f)
                        Lead(Path(middle + Vector2.Normalize(to - middle) * square * 0.85f, to, Approach.Winding), narrow);
                break;
            }
            case Web.Fork:
            {
                void Grow(Vector2 at, float way, float length, int left)
                {
                    var end = Walk(at, way, length, left > 1 ? wide : narrow, 0f, sway);
                    if (left <= 0 || Vector2.Distance(end, at) < 4f)
                        return;
                    float open = _dice.Between(0.45f, 0.95f);
                    Grow(end, way + open, length * _dice.Between(0.6f, 0.95f), left - 1);
                    Grow(end, way - open * _dice.Between(0.6f, 1.2f), length * _dice.Between(0.6f, 0.95f), left - 1);
                }
                Grow(Out(grain), grain, _full * 0.42f, 3);
                Grow(Out(grain + MathF.PI), grain + MathF.PI, _full * 0.42f, 2);
                break;
            }
            case Web.Cross:
            {
                float open = _dice.Between(0.9f, MathF.PI / 2f);
                int without = _dice.Next(5);
                for (int i = 0; i < 4; i++)
                    if (i != without && grain + i / 2 * open + i % 2 * MathF.PI is var way)
                        Walk(Out(way), way, _full * _dice.Between(0.5f, 1.8f), i < 2 ? wide * 1.2f : narrow, curve * 0.5f);
                break;
            }
            case Web.Hamlets or Web.Twin:
                // From each of them to the nearest that is already joined
                for (int i = 1; i < _lay.Courts.Count; i++)
                {
                    var (at, size) = _lay.Courts[i];
                    var (near, far) = _lay.Courts.Take(i).MinBy(c => Vector2.Distance(c.At, at));
                    var way = Vector2.Normalize(at - near);
                    Lead(Path(near + way * far * 0.85f, at - way * size * 0.85f, _lay.Web == Web.Twin ? Approach.Straight : (Approach)(1 + _dice.Next(4))), _lay.Web == Web.Twin ? wide * 1.4f : narrow);
                }
                foreach (var (at, size) in _lay.Courts)
                    for (int i = _lay.Web == Web.Twin ? 2 : 1; i > 0; i--)
                        if (_dice.Between(0f, MathF.Tau) is var way)
                            Walk(at + Toward(way) * size * 0.85f, way, _dice.Between(14f, 32f), narrow, curve, sway);
                break;
        }
    }

    /// <summary>A village or a city. Where the roads go comes first, then houses along them, and then what is on the open places.</summary>
    private void Settle(bool city)
    {
        float wide = city ? 4.2f : 3.2f, start = Start;
        var (_, square) = _lay!.Courts[0];
        foreach (var (at, size) in _lay.Courts)
            _ways.Add(new Plot(at, new Vector2(size * 0.92f), _lay.Grain));
        if (_lay.Walled)
        {
            int sides = 5 + _dice.Next(4);
            // The gate must stay clear of those who arrive.
            _within = MathF.Min(_room - 12f, (_room - 12.5f) / MathF.Cos(MathF.PI / sides) - 3.4f);
            Arrive(Center + Toward(start) * square * 0.85f, Toward(start), wide, gate: _within + 9f);
            Curtain(_within + 3.4f, sides, start, [0], 0f, Tower.LeastForStairs, _style.InStone);
        }
        Weave(city, wide);
        if (!_lay.Walled)
        {
            // From the closest road to where people arrive
            var near = Center + Vector2.Normalize(_landing - Center) * square * 0.85f;
            foreach (var (from, to, _) in _roads)
                if (Closest(from, to, _landing) is var on && Vector2.Distance(on, _landing) < Vector2.Distance(near, _landing))
                    near = on;
            Arrive(near, Vector2.Normalize(_landing - near), wide);
        }

        var special = new Queue<HouseRule>(city ? [HouseRule.Manor, HouseRule.Chapel, HouseRule.Tavern, HouseRule.Bakery, HouseRule.Storehouse, HouseRule.Smithy, HouseRule.Library, HouseRule.Tavern, HouseRule.Barracks, HouseRule.Bakery] : [HouseRule.Tavern, HouseRule.Chapel, HouseRule.Smithy, HouseRule.Bakery, HouseRule.Barn, HouseRule.Storehouse]);
        int most = _decay > 0f ? 40 : city ? 66 : 14 + (int)(_full * 0.5f);
        HouseRule Any() => city ? Pick((HouseRule.Townhouse, 6), (HouseRule.Tenement, _far ? 3 : 1), (HouseRule.House, 3), (HouseRule.Storehouse, 1)) : Pick((HouseRule.House, 5), (HouseRule.Cottage, 5), (HouseRule.Barn, 1));
        HouseRule Next() => special.Count > 0 ? special.Dequeue() : Any();

        // The best places are at the squares, but not on all sides of all of them.
        for (int i = 0; i < _lay.Courts.Count; i++)
            Surround(_lay.Courts[i].At, _lay.Courts[i].Radius + 0.8f, Next, city ? 0.6f : 1.6f, i == 0 ? 0.35f + 0.65f * _lay.Loose : 0.8f);
        Raise(start);
        float apart = city ? 0.3f : 0.4f + 4f * _lay.Loose, back = city ? 0.5f : 0.6f + 2.4f * _lay.Loose;
        bool oneSided = _dice.Next(5) == 0;
        foreach (var (from, to, broad) in _roads.ToList())
            for (int s = -1; s <= 1; s += 2)
            {
                if (oneSided && s > 0)
                    continue;
                Vector2 way = Vector2.Normalize(to - from), side = new Vector2(way.Y, -way.X) * s;
                float length = Vector2.Distance(from, to), yaw = AngleOf(-side);
                for (float along = 0.3f; along < length && _houses < most;)
                {
                    var rule = special.Count > 0 && _dice.Next(3) == 0 ? special.Peek() : Any();
                    float used = 0f, off = back * _dice.Between(0.5f, 1.4f), crooked = city ? 0f : _dice.Between(-0.12f, 0.12f) * _lay.Loose;
                    if (TryHouse(rule, half => new Plot(from + way * (along + (used = half.X)) + side * (broad / 2f + off + half.Y), half, yaw + crooked), MathF.Min(apart, 1.4f)))
                    {
                        if (special.Count > 0 && special.Peek() == rule)
                            special.Dequeue();
                        along += used * 2f + apart * _dice.Between(0.6f, 1.4f);
                    }
                    else
                        along += 1.8f;
                }
            }
        if (_lay.Web == Web.Scattered || _houses < 7)
            Dwell(_lay.Web == Web.Scattered ? 8 + (int)(_full * (city ? 0.6f : 0.35f)) : 8 - _houses, Center, square + 5f, null, [.. special, Any(), Any(), Any(), Any()]);
        for (int i = 0; i < 160 && city && _houses < most; i++)
        {
            var at = _within > 0f ? Center + _dice.InDisc(_within) : Mid + _dice.InDisc(_full - 3f);
            float yaw = _roads.Count == 0 ? ToMiddle(at) : AngleOf(_roads.Select(r => Closest(r.From, r.To, at)).MinBy(p => Vector2.Distance(p, at)) - at);
            TryHouse(Any(), half => new Plot(at, half, yaw), 0.6f);
        }

        var stone = _style.InStone.Rock;
        bool laid = city || _dice.Next(2) == 0;
        foreach (var (at, size) in _lay.Courts)
        {
            Square(at, size, laid ? Stuff.Cobbles : Stuff.Soil, laid ? stone : new Vector3(1.25f));
            Adorned(new Plot(at, new Vector2(MathF.Min(2f, size * 0.4f)), start), size);
        }
        Pave(laid ? Stuff.Cobbles : Stuff.Soil, laid ? stone * 0.92f : new Vector3(1.25f));
        int stalls = city ? Math.Clamp((int)(square * 0.75f), 4, 10) : 1 + _dice.Next(4);
        var stood = new List<Plot>();
        for (int i = 0; i < stalls; i++)
            for (int tries = 0; tries < 20; tries++)
            {
                var (at, size) = _lay.Courts[i % _lay.Courts.Count];
                float angle = _dice.Between(0f, MathF.Tau);
                var stall = new Plot(at + Toward(angle) * MathF.Max(size * 0.68f, 3.6f), new Vector2(1.7f, 1.4f), angle + MathF.PI);
                if (_roads.Exists(r => Vector2.Distance(Closest(r.From, r.To, stall.At), stall.At) < 2.6f + r.Wide / 2f) || Meets(stall, stood, 0.7f) || Meets(stall, _plots, 0.3f) || Meets(stall, _doors, 0f))
                    continue;
                stood.Add(stall);
                Stall(stall);
                break;
            }
        if (!city && _dice.Next(3) == 0)
            Scatter(new Vector2(5.2f), 1.5f, m => Tower.Mill(m, _style), from: 0.5f, faces: at => AngleOf(at - Center));
        Tend();
        Clutter(city);
    }

    /// <summary>What stands in the middle of an open place, if anything does.</summary>
    private void Adorned(in Plot plot, float size)
    {
        switch (_dice.Next(size > 4.6f ? 7 : 4))
        {
            case 0: Goods.Well(On(plot), _style); break;
            case 1: Goods.Statue(On(plot), _style); break;
            case 2: Obelisk(On(plot), _style.InStone); break;
            case 3:
                var at = new Vector2(MathF.Round(plot.At.X * 4f) / 4f, MathF.Round(plot.At.Y * 4f) / 4f);
                _plots.Add(new Plot(at, new Vector2(0.6f), 0f));
                _trees.Add(at);
                break;
            case 4 or 5: Goods.Fountain(On(plot), _style); break;
        }
    }

    /// <summary>Houses along the sides of an open place that look at it.</summary>
    /// <param name="part">How likely there is one at each spot.</param>
    private void Surround(Vector2 at, float radius, Func<HouseRule> next, float gap, float part)
    {
        if (_lay!.Court is Court.Round or Court.Patches)
        {
            for (float angle = _lay.Grain, end = angle + MathF.Tau; angle < end;)
            {
                float used = 0f, facing = angle;
                if (_dice.Between(0f, 1f) > part)
                    angle += 7f / radius;
                else
                {
                    var rule = next();
                    bool done = false;
                    for (int i = 0; i < 6 && !done; i++, facing += 0.09f)
                        done = TryHouse(rule, half => new Plot(at + Toward(facing) * (radius + (used = half.Y)), half, facing + MathF.PI), gap);
                    angle = facing + 0.1f;
                }
            }
            return;
        }
        // In straight rows
        var (wide, deep) = _lay.Court == Court.Long ? (radius * 0.68f, radius * 1.2f) : (radius * 0.95f, radius * 0.95f);
        for (int side = 0; side < 4; side++)
        {
            float yaw = _lay.Grain + side * MathF.PI / 2f, away = side % 2 == 0 ? deep : wide, half = side % 2 == 0 ? wide : deep;
            Vector2 ahead = Toward(yaw), aside = new(ahead.Y, -ahead.X);
            for (float along = -half - 2f; along < half - 1f;)
            {
                float used = 0f;
                if (_dice.Between(0f, 1f) > part)
                    along += 7f;
                else if (TryHouse(next(), size => new Plot(at + ahead * (away + size.Y) + aside * (along + (used = size.X)), size, yaw + MathF.PI), gap))
                    along += used * 2f + gap + 0.1f;
                else
                    along += 1.6f;
            }
        }
    }
}
