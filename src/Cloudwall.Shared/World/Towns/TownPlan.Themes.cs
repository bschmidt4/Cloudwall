using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>The plans of all kinds of places that a <see cref="ThemeRule"/> describes: first what the place is known for, then where people live, then what lies around.</summary>
public sealed partial class TownPlan
{
    private readonly List<(Vector2 At, float Reach)> _pens = [];
    private readonly List<(Vector2 At, float Yaw)> _works = [];
    /// <summary>The way from the middle to where people arrive, and to the left of that.</summary>
    private Vector2 _ahead, _aside;
    private float _start;

    private void Special(IslandTheme theme)
    {
        _start = Start;
        _ahead = Toward(_start);
        _aside = new Vector2(_ahead.Y, -_ahead.X);
        switch (theme)
        {
            case IslandTheme.Harbor: Harbor(); break;
            case IslandTheme.Mine: Mine(); break;
            case IslandTheme.Sawmill: Sawmill(); break;
            case IslandTheme.Vineyard: Vineyard(); break;
            case IslandTheme.Orchard: Orchard(); break;
            case IslandTheme.Foundry: Foundry(); break;
            case IslandTheme.Monastery: Monastery(); break;
            case IslandTheme.Fair: Fair(); break;
            case IslandTheme.Menagerie: Menagerie(); break;
            case IslandTheme.Prison: Prison(); break;
            case IslandTheme.Stockade: Stockade(); break;
            case IslandTheme.Baths: Baths(); break;
            case IslandTheme.Mushrooms: Huts(ice: false); break;
            case IslandTheme.Igloos: Huts(ice: true); break;
            case IslandTheme.Pyramid: Pyramid(); break;
            case IslandTheme.Henge: Henge(); break;
            case IslandTheme.Boneyard: Boneyard(); break;
            case IslandTheme.Giants: Giants(); break;
            case IslandTheme.Chess: Chess(); break;
            case IslandTheme.Toys: Toys(); break;
            case IslandTheme.Wreck: Wreck(); break;
            case IslandTheme.Battlefield: Battlefield(); break;
            case IslandTheme.Archive: Archive(); break;
            case IslandTheme.Theatre: Theatre(); break;
            case IslandTheme.Shrine: Shrine(); break;
            case IslandTheme.Nests: Nests(); break;
            case IslandTheme.Sweets: Sweets(); break;
            case IslandTheme.Spiral: Spiral(); break;
            case IslandTheme.Ranch: Ranch(); break;
            case IslandTheme.Alchemy: Alchemy(); break;
            case IslandTheme.Clockwork: Clockwork(); break;
            case IslandTheme.Petrified: Petrified(); break;
            case IslandTheme.Bazaar: Bazaar(); break;
            case IslandTheme.Quarry: Quarry(); break;
            case IslandTheme.Fortress: Fortress(); break;
        }
    }

    // --- What all of them need --------------------------------------------------------------------

    /// <summary>A place on the island, as seen from its middle when looking at where people arrive.</summary>
    private Vector2 At(float ahead, float aside = 0f) => Center + _ahead * ahead + _aside * aside;

    /// <summary>An open place, and the way there from where people arrive.</summary>
    private void Open(Vector2 at, float radius, float wide = 3.2f, bool straight = false)
    {
        _ways.Add(new Plot(at, new Vector2(radius * 0.92f), _start));
        if (straight)
            Arrive(at + _ahead * radius * 0.85f, _ahead, wide);
        else
            Arrive(at + _ahead * radius * 0.85f, _ahead, wide, 0.06f);
    }

    private void Floor(Vector2 at, float radius, Stuff stuff, Vector3? tint = null)
    {
        var its = tint ?? (stuff == Stuff.Soil ? new Vector3(1.2f) : _style.InStone.Rock);
        Square(at, radius, stuff, its);
        Pave(stuff, its * 0.95f);
    }

    /// <summary>A house that looks at a place, in a certain direction from it.</summary>
    private bool Stead(HouseRule rule, Vector2 around, float angle, float from, Style? style = null, float gap = 1f)
    {
        // Not always right at the edge
        if (_lay is { Loose: > 0.6f } && _dice.Next(2) == 0)
            from += _dice.Between(2f, _crafted ? 4f : _room * 0.25f);
        for (int i = 0; i < 16; i++)
            if (angle + (i + 1) / 2 * (i % 2 == 0 ? 0.11f : -0.11f) is var a && TryHouse(rule, style ?? _style, half => new Plot(around + Toward(a) * (from + half.Y + i * 0.35f), half, a + MathF.PI), gap))
                return true;
        return false;
    }

    /// <summary>Houses anywhere further out, that look at a place.</summary>
    private void Homes(int many, Vector2 to, float from, Style? style, params HouseRule[] rules)
    {
        if (_lay != null)
        {
            Dwell(many, to, from, style, rules);
            return;
        }
        for (int i = 0; i < many; i++)
            for (int tries = 0; tries < 45; tries++)
            {
                var at = Center + Toward(_dice.Between(0f, MathF.Tau)) * _dice.Between(from, _room - 3f);
                if (TryHouse(tries < 30 ? rules[i % rules.Length] : HouseRule.Cottage, style ?? _style, half => new Plot(at, half, AngleOf(to - at)), 1.4f))
                    break;
            }
    }

    private bool Pitch(Vector2 at, float reach, Style style, bool chest)
    {
        var plot = new Plot(at, new Vector2(reach * 1.08f), ToMiddle(at));
        var door = new Plot(at + Toward(plot.Yaw) * (reach * 1.08f + 0.7f), new Vector2(0.9f, 0.65f), plot.Yaw);
        if (_plots.Exists(p => p.Meets(door, 0f)) || !Take(plot, 1f))
            return false;
        _ways.Add(door);
        Tent.Round(On(plot), reach, style, chest);
        _houses++;
        return true;
    }

    private void Tents(int many, float from, bool chest = true)
    {
        for (int i = 0; i < many; i++)
            for (int tries = 0; tries < 30; tries++)
                if (Pitch(Center + Toward(_dice.Between(0f, MathF.Tau)) * _dice.Between(from, _room - 4f), _dice.Between(2.7f, 3.8f), Bright(), chest))
                    break;
    }

    /// <summary>The same style with any other color, where the place isn't known for one.</summary>
    private Style Bright() => _style.Strict && _dice.Next(3) != 0 ? _style.Next(ref _dice) : _style with { Accent = Style.Hue(_dice.Between(0f, 1f), 0.75f, 0.95f) };

    /// <summary>A place where someone works, who looks at what they work on.</summary>
    private void Work(Mason m, float x, float z)
    {
        var at = m.Place(new Vector3(x, 0f, z));
        _works.Add((new Vector2(at.X, at.Z), AngleOf(new Vector2(m.Place(Vector3.Zero).X - at.X, m.Place(Vector3.Zero).Z - at.Z))));
    }

    private void Light(Mason m, float x, float y, float z, float reach) => _yard.Fires.Add((m.Place(new Vector3(x, y, z)), reach));

    /// <summary>What lies around wherever people work or live.</summary>
    private void Litter(int many, float from, bool green = true)
    {
        for (; many > 0; many--)
            switch (_dice.Next(green ? 7 : 5))
            {
                case 0: Scatter(new Vector2(1f, 0.6f), 0.5f, m => Goods.Crates(m, _style, true), 10, from); break;
                case 1: Scatter(new Vector2(0.8f, 0.5f), 0.5f, m => { Goods.Barrel(m, -0.4f, 0f, _style); Goods.Barrel(m, 0.4f, 0.1f, _style); }, 10, from); break;
                case 2: Scatter(new Vector2(1.1f, 0.6f), 0.5f, m => Goods.Woodpile(m, _style), 10, from); break;
                case 3: Scatter(new Vector2(1f, 2.7f), 0.6f, m => Goods.Cart(m, _style), 10, from); break;
                case 4: Scatter(new Vector2(0.4f), 0.6f, m => Goods.Lamp(m, _style), 10, from, faces: ToMiddle); break;
                case 5: Garden(); break;
                default: Tree(1.5f); break;
            }
    }

    private void Trees(int many, float room = 1.4f)
    {
        for (; many > 0; many--)
            Tree(room);
    }

    /// <summary>Lamps on both sides of all roads.</summary>
    private void Lamps(float each, Action<Mason> lamp)
    {
        foreach (var (from, to, wide) in _roads.ToList())
            for (float along = each / 2f; along < Vector2.Distance(from, to); along += each)
                for (int s = -1; s <= 1; s += 2)
                {
                    var way = Vector2.Normalize(to - from);
                    var plot = new Plot(from + way * along + new Vector2(way.Y, -way.X) * s * (wide / 2f + 0.65f), new Vector2(0.4f), AngleOf(new Vector2(-way.Y, way.X)) + (s < 0 ? MathF.PI : 0f));
                    if (Vector2.Distance(plot.At, _landing) > 7f && Take(plot, 0.05f))
                        lamp(On(plot));
                }
    }

    /// <summary>Water behind a low edge that one can step over.</summary>
    private static void Basin(Mason m, float wide, float deep, Style style, Vector3? tint = null)
    {
        m = Whole(m);
        const float rim = 0.7f, high = 0.34f;
        for (int s = -1; s <= 1; s += 2)
        {
            m.Box(s * (wide - rim) / 2f, -0.3f, 0f, rim, high + 0.3f, deep, Stuff.Carved, style.Rock);
            m.Box(0f, -0.3f, s * (deep - rim) / 2f, wide - rim * 2f, high + 0.3f, rim, Stuff.Carved, style.Rock);
        }
        m.Box(0f, -0.3f, 0f, wide - rim * 2f, 0.5f, deep - rim * 2f, Stuff.Water, tint, solid: false);
    }

    private static void RoundPool(Mason m, float reach, Style style)
    {
        const int sides = 16;
        m = Whole(m);
        for (int i = 0; i < sides; i++)
            if (i * MathF.Tau / sides is var a)
                m.Box(MathF.Sin(a) * (reach - 0.35f), -0.3f, MathF.Cos(a) * (reach - 0.35f), 2f * reach * MathF.Tan(MathF.PI / sides) + 0.05f, 0.64f, 0.7f, Stuff.Carved, style.Rock * (i % 2 == 0 ? 1f : 0.93f), a);
        m.Drum(0f, -0.3f, 0f, (reach - 0.4f) * 2f, 0.5f, Stuff.Water, solid: false);
    }

    /// <summary>A roof on posts, open on all sides.</summary>
    private static void Shed(Mason m, float wide, float deep, Style style)
    {
        const float tall = 3.2f, angle = 0.42f;
        int along = Math.Max(1, (int)MathF.Round(wide / 4.5f));
        for (int i = 0; i <= along; i++)
            for (int s = -1; s <= 1; s += 2)
                m.Box(((float)i / along - 0.5f) * (wide - 0.4f), -0.3f, s * (deep / 2f - 0.2f), 0.28f, tall + 0.3f, 0.28f, Stuff.Timber, style.Wood);
        for (int s = -1; s <= 1; s += 2)
            m.Box(0f, tall, s * (deep / 2f - 0.2f), wide, 0.24f, 0.24f, Stuff.Timber, style.Wood);
        float half = deep / 2f + 0.5f, length = half / MathF.Cos(angle);
        for (int s = -1; s <= 1; s += 2)
            m.Slope(new Vector3(0f, tall + 0.2f + MathF.Tan(angle) * (deep / 2f) / 2f, s * half / 2f), wide + 0.8f, 0.14f, length, s * angle, style.Roof, style.RoofTint);
        for (int s = -1; s <= 1; s += 2)
            m.Gable(s * (wide / 2f - 0.2f), tall + 0.2f, 0f, deep, MathF.Tan(angle) * deep / 2f, 0.12f, Stuff.Planks, style.Wood, MathF.PI / 2f);
    }

    /// <summary>A wall in a ring around the middle, open where the road is.</summary>
    /// <param name="wall">Builds a piece that is so long, with Z pointing outward.</param>
    private void Ring(float far, int sides, float gate, Action<Mason, float> wall, Action<Mason>? corner)
    {
        float length = 2f * far * MathF.Tan(MathF.PI / sides);
        for (int i = 0; i < sides; i++)
        {
            float a = _start + i * MathF.Tau / sides, b = a + MathF.PI / sides;
            var plot = new Plot(Center + Toward(a) * far, new Vector2(length / 2f, 0.7f), a);
            _plots.Add(plot);
            if (i == 0)
                for (int s = -1; s <= 1; s += 2)
                    wall(On(plot with { At = plot.At + _aside * s * (length + gate) / 4f, Half = new Vector2((length - gate) / 4f, 0.7f) }), (length - gate) / 2f);
            else
                wall(On(plot), length);
            if (corner == null)
                continue;
            var post = new Plot(Center + Toward(b) * (far / MathF.Cos(MathF.PI / sides) - 0.4f), new Vector2(1.9f), b + MathF.PI);
            _plots.Add(post);
            corner(On(post));
        }
    }

    /// <summary>Steps toward -Z, solid down to the ground.</summary>
    private static void Flight(Mason m, float x, float from, float z, int steps, float rise, float run, float wide, Stuff stuff, Vector3 tint)
    {
        for (int i = 0; i < steps; i++)
            m.Box(x, from - (from == 0f ? 0.4f : 0f), z - (i + 0.5f) * run, wide, (i + 1) * rise + (from == 0f ? 0.4f : 0f), run, stuff, tint * (i % 2 == 0 ? 1f : 0.92f));
    }

    // --- Work -------------------------------------------------------------------------------------

    /// <summary>A basin with piers and boats that wait for wind, storehouses, and a crane.</summary>
    private void Harbor()
    {
        if (_lay?.Cove is { } cove)
        {
            Harbor(cove);
            return;
        }
        float square = Math.Clamp(_room * 0.17f, 4.6f, 8f);
        var quay = At(_room * 0.14f);
        var half = new Vector2(Math.Clamp(_room * 0.46f, 11f, 26f), Math.Clamp(_room * 0.26f, 6.5f, 14f));
        var basin = new Plot(quay - _ahead * (square + half.Y + 0.6f), half, _start);
        _plots.Add(basin);
        Open(quay, square, 3.8f);
        var m = On(basin);
        Basin(m, half.X * 2f, half.Y * 2f, _style.InStone, new Vector3(0.75f, 0.95f, 1.15f));
        int piers = half.X > 15f ? 3 : 2;
        for (int i = 0; i < piers; i++)
        {
            float x = ((i + 0.5f) / piers - 0.5f) * half.X * 1.75f, length = half.Y * 2f - 3f;
            var pier = Whole(m.Within(x, 0f, half.Y - 0.35f - length / 2f));
            pier.Box(0f, 0.2f, 0f, 2.3f, 0.14f, length, Stuff.Planks, _style.Wood);
            for (float z = -length / 2f + 0.3f; z < length / 2f; z += 2.6f)
                for (int s = -1; s <= 1; s += 2)
                    pier.Box(s * 1.2f, -0.3f, z, 0.22f, 1.2f, 0.22f, Stuff.Timber, _style.Wood * 0.8f);
            if (i == piers / 2)
                Prize(pier, 0f, 0.34f, -length / 2f + 1f);
            for (int s = -1; s <= 1; s += 2)
                if (_dice.Next(5) != 0 && MathF.Abs(x + s * 2.75f) < half.X - 1.9f)
                    Set(pier.Within(s * 2.75f, -0.12f, _dice.Between(-0.12f, 0.12f) * length, _dice.Between(-0.08f, 0.08f) + _dice.Next(2) * MathF.PI), Kit.Skiff, Bright());
            Work(pier, 0f, 0.8f);
        }
        for (int s = -1; s <= 1; s += 2)
            if (new Plot(quay + _aside * s * (square + 2.4f) - _ahead * (square - 3.6f), HalfOf(Kit.Crane), _start + MathF.PI) is var crane && Take(crane, 0.2f))
            {
                Set(On(crane), Kit.Crane, _style);
                Work(On(crane), s * 1.9f, 0f);
                break;
            }
        Raise(_start);
        Stead(HouseRule.Tavern, quay, _start + 1.2f, square + 0.8f);
        Stead(HouseRule.Storehouse, quay, _start - 1.2f, square + 0.8f);
        Homes(1 + (int)(_room / 9f), quay, _room * 0.45f, null, HouseRule.Storehouse, HouseRule.House, HouseRule.Smithy, HouseRule.House, HouseRule.Townhouse);
        Floor(quay, square, Stuff.Cobbles);
        for (int i = 0; i < 2; i++)
            Stall(new Plot(quay + Toward(_start + (i == 0 ? 0.9f : -0.9f)) * square * 0.68f, new Vector2(1.7f, 1.4f), _start + (i == 0 ? 0.9f : -0.9f) + MathF.PI));
        Strew(Kit.Skiff, 1 + (int)(_room / 16f), 0.5f, style: Bright);
        Litter((int)(_room * 0.5f), 0.2f);
    }

    /// <summary>The same around real water: a quay of stone along one side, piers from there, boats on the water and others on the shore.</summary>
    private void Harbor(Cove cove)
    {
        float square = Math.Clamp(_room * 0.17f, 4.6f, 8f), long1 = cove.Half.X * 1.5f, half = cove.Half.Y;
        var quay = At(_room * 0.2f);
        var basin = new Plot(cove.At + Mid, cove.Half + new Vector2(0.5f), cove.Yaw);
        _plots.Add(basin);
        _soft.Add(basin);
        Open(quay, square, 3.8f);
        // Measured from the level ground behind the quay, along the water and away from it
        var m = Whole(On(new Plot(quay, new Vector2(2f), cove.Yaw))).Within(0f, 0f, -(square + 2.2f + half));
        var stone = _style.InStone;
        float water = -Cove.Under, front = half - 2.4f;
        m.Box(0f, -3.2f, front + 1.9f, long1, 3.2f, 3.8f, Stuff.Stone, stone.Rock);
        m.Box(0f, 0f, front + 1.9f, long1, 0.1f, 3.8f, Stuff.Cobbles, stone.Rock);
        m.Box(0f, 0.02f, front + 0.25f, long1 + 0.2f, 0.16f, 0.7f, Stuff.Carved, stone.Rock);
        for (float x = -long1 / 2f + 1.2f; x < long1 / 2f; x += 3.4f)
            m.Drum(x, 0.18f, front + 0.35f, 0.34f, 0.5f, Stuff.Iron, fine: true);
        _ways.Add(new Plot(quay - _ahead * (square + 2.2f + half - front - 1.9f), new Vector2(long1 / 2f, 1.9f), cove.Yaw));
        int piers = cove.Half.X > 17f ? 3 : 2;
        for (int i = 0; i < piers; i++)
        {
            float x = ((i + 0.5f) / piers - 0.5f) * long1 * 0.95f, length = half * (i % 2 == 0 ? 1.15f : 1.4f);
            var pier = m.Within(x, 0f, front - length / 2f);
            pier.Box(0f, 0f, 0f, 2.3f, 0.14f, length, Stuff.Planks, _style.Wood);
            for (float z = -length / 2f + 0.3f; z < length / 2f; z += 2.6f)
                for (int s = -1; s <= 1; s += 2)
                    pier.Box(s * 1.2f, -3f, z, 0.22f, 3.7f, 0.22f, Stuff.Timber, _style.Wood * 0.8f);
            if (i == piers / 2)
                Prize(pier, 0f, 0.14f, -length / 2f + 1f);
            else
                pier.Show(Kit.Barrel, _style, 0.6f, 0.14f, -length / 2f + 0.7f).Box(0.6f, 0.14f, -length / 2f + 0.7f, 0.6f, 0.85f, 0.6f, Stuff.Planks, _style.Wood, fine: true);
            for (int s = -1; s <= 1; s += 2)
                if (_dice.Next(5) != 0)
                    Set(pier.Within(s * 2.75f, water - 0.3f, _dice.Between(-0.2f, 0.12f) * length, _dice.Between(-0.08f, 0.08f) + _dice.Next(2) * MathF.PI), Kit.Skiff, Bright());
        }
        // One that is out fishing
        Set(m.Within(_dice.Between(-0.3f, 0.3f) * cove.Half.X, water - 0.3f, -half * 0.45f, _dice.Between(1f, 2f)), Kit.Skiff, Bright());
        for (int s = -1; s <= 1; s += 2)
            if (new Plot(quay + _aside * s * (square + 2.8f) - _ahead * (square - 3.6f), HalfOf(Kit.Crane), _start + MathF.PI) is var crane && Take(crane, 0.2f))
            {
                Set(On(crane), Kit.Crane, _style);
                Work(On(crane), s * 1.9f, 0f);
                break;
            }
        // Boats pulled up on the shore, with their fronts to the water, and racks of fish between them
        for (int i = 0; i < 14; i++)
        {
            float around = _start + MathF.PI + _dice.Between(-1.7f, 1.7f), far = 4f;
            while (far < 40f && cove.Outside(cove.At + Toward(around) * far) < (i % 3 == 0 ? 2.4f : 3.6f))
                far += 0.5f;
            var at = basin.At + Toward(around) * far;
            TrySet(i % 3 == 0 ? Kit.Fishrack : Kit.Skiff, at, around + MathF.PI + _dice.Between(-0.25f, 0.25f), gap: 0.3f, style: i % 3 == 0 ? _style : Bright());
        }
        Raise(_start);
        Stead(HouseRule.Tavern, quay, _start + 1.2f, square + 0.8f);
        Stead(HouseRule.Storehouse, quay, _start - 1.2f, square + 0.8f);
        Homes(1 + (int)(_room / 9f), quay, _room * 0.45f, null, HouseRule.Storehouse, HouseRule.House, HouseRule.Smithy, HouseRule.House, HouseRule.Townhouse);
        Floor(quay, square, Stuff.Cobbles);
        for (int i = 0; i < 2; i++)
            Stall(new Plot(quay + Toward(_start + (i == 0 ? 0.9f : -0.9f)) * square * 0.68f, new Vector2(1.7f, 1.4f), _start + (i == 0 ? 0.9f : -0.9f) + MathF.PI));
        Litter((int)(_room * 0.4f), 0.2f);
    }

    /// <summary>A shaft, rails that lead away from it, heaps of ore, and an older way into the rock with something at its end.</summary>
    private void Mine()
    {
        float square = Math.Clamp(_room * 0.2f, 5.4f, 9f);
        var gem = _style with { Accent = Vector3.Max(_style.Accent, new Vector3(0.3f)), Rock = _style.Rock * 0.85f };
        Open(Center, square);
        var head = new Plot(At(-square - 2.6f), new Vector2(2f), _start);
        _plots.Add(head);
        _houses++;
        var m = Set(On(head), Kit.Headframe, gem);
        Work(m, 2.6f, 0.6f);
        Adit(gem);
        for (int s = -1; s <= 1; s += 2)
        {
            // Rails from the shaft to where the ore is
            float turn = _start + MathF.PI + s * MathF.PI / 2f;
            int parts = (int)((_room * 0.72f - 3f) / 3f);
            for (int i = 0; i < parts; i++)
            {
                var plot = new Plot(head.At + Toward(turn) * (3.6f + i * 3f), new Vector2(0.65f, 1.45f), turn);
                if (!Take(plot, 0f))
                    break;
                var rail = Set(On(plot), Kit.Track, gem);
                if (_dice.Next(3) == 0 || i == parts - 1)
                {
                    Set(rail, Kit.Minecart, gem);
                    Work(rail, s * 1.3f, 0f);
                }
            }
        }
        Raise(_start);
        Stead(HouseRule.Storehouse, Center, _start + MathF.PI / 2f, square + 0.8f);
        Stead(HouseRule.Smithy, Center, _start - MathF.PI / 2f, square + 0.8f);
        Homes(1 + (int)(_room / 14f), Center, _room * 0.5f, null, HouseRule.Cottage, HouseRule.Barracks);
        Floor(Center, square, Stuff.Soil, _style.Rock * 0.9f);
        for (int i = 3 + (int)(_room / 9f); i > 0; i--)
            Scatter(HalfOf(Kit.Ore), 0.7f, o => { Set(o, Kit.Ore, gem); Work(o, 1.9f, 0f); }, 20, 0.2f);
        Strew(Kit.Minecart, 2, 0.2f, 0.7f, style: () => gem);
        Strew(Kit.Crystal, (int)(_room * 0.25f), 0.4f, least: 0.5f, most: 1.4f, style: () => gem);
        Litter((int)(_room * 0.35f), 0.2f, green: false);
        Trees((int)(_room * 0.15f));
    }

    /// <summary>A way into a heap of rock, with a room at its end.</summary>
    private void Adit(Style style)
    {
        var half = new Vector2(4.4f, 6f);
        for (int i = 0; i < 60; i++)
        {
            var at = Center + Toward(_start + MathF.PI + _dice.Between(-2.2f, 2.2f)) * _room * _dice.Between(0.5f, 0.78f);
            var plot = new Plot(at, half, ToMiddle(at));
            var front = new Plot(at + Toward(plot.Yaw) * (half.Y + 1f), new Vector2(1.5f, 0.9f), plot.Yaw);
            if (_plots.Exists(p => p.Meets(front, 0f)) || !Take(plot, 0.8f))
                continue;
            _ways.Add(front);
            var m = Whole(On(plot));
            Vector3 rock = style.Rock * 0.8f;
            const float wide = 2.4f, tall = 2.6f;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Box(s * (wide / 2f + 1.3f), -0.4f, 0f, 2.6f, tall + 1.2f, 11.4f, Stuff.Stone, rock);
                m.Box(s * (wide / 2f + 0.9f), tall + 0.8f, -0.8f, 1.9f, 1.3f, 8.4f, Stuff.Stone, rock * 0.9f, s * 0.06f);
                // What holds the roof up
                for (int k = 0; k < 3; k++)
                    m.Box(s * (wide / 2f - 0.1f), 0f, 5.2f - k * 3.4f, 0.24f, tall, 0.3f, Stuff.Timber, style.Wood);
            }
            m.Box(0f, -0.4f, -5f, wide, tall + 1.2f, 1.6f, Stuff.Stone, rock);
            m.Box(0f, tall, -0.2f, wide + 0.2f, 1.1f, 10.8f, Stuff.Stone, rock * 0.85f);
            m.Box(0f, tall + 1.1f, -1.4f, 3f, 1.4f, 6.6f, Stuff.Stone, rock * 0.95f, 0.08f);
            for (int k = 0; k < 3; k++)
                m.Box(0f, tall - 0.28f, 5.2f - k * 3.4f, wide, 0.28f, 0.3f, Stuff.Timber, style.Wood);
            for (int k = 0; k < 3; k++)
                Set(m.Within(0f, 0f, 4f - k * 3f), Kit.Track, style);
            m.Show(Kit.Crystal, style, 0.95f, 0f, -2.6f, 1f, new Vector3(0.45f));
            m.Show(Kit.Crystal, style, -0.95f, 0f, -1.2f, 2f, new Vector3(0.35f));
            Light(m, 0f, 2f, -2.4f, 7f);
            Prize(m, 0f, 0f, -3.7f);
            return;
        }
    }

    /// <summary>Trunks in piles, a hall where they become planks, and what is left of a forest.</summary>
    private void Sawmill()
    {
        float square = Math.Clamp(_room * 0.2f, 5.4f, 9f);
        Open(Center, square);
        float wide = _room > 34f ? 14f : 10f;
        var hall = new Plot(At(-square - 4.6f), new Vector2(wide / 2f + 0.5f, 4f), _start);
        _plots.Add(hall);
        _houses++;
        var m = On(hall);
        Shed(m, wide, 7f, _style);
        for (int i = 0, many = wide > 12f ? 2 : 1; i < many; i++)
        {
            var bench = m.Within((i - (many - 1) / 2f) * 6.2f, 0f, 0f);
            Set(bench, Kit.Sawbench, _style);
            Work(bench, 0.6f, 1.6f);
            Work(bench, -0.6f, -1.4f);
        }
        Prize(Whole(m), wide / 2f - 1.3f, 0f, -2.4f, -0.5f);
        Raise(_start);
        Stead(HouseRule.Storehouse, Center, _start + MathF.PI / 2f, square + 0.8f);
        Stead(HouseRule.Cottage, Center, _start - MathF.PI / 2f, square + 0.8f);
        Homes((int)(_room / 13f), Center, _room * 0.5f, null, HouseRule.Cottage, HouseRule.House, HouseRule.Barn);
        Floor(Center, square, Stuff.Soil);
        for (int i = 3 + (int)(_room / 6f); i > 0; i--)
            Scatter(HalfOf(Kit.Logs), 0.8f, o => { Set(o, Kit.Logs, _style); Work(o, 0f, 2.2f); }, 20, 0.2f);
        for (int i = 2 + (int)(_room / 14f); i > 0; i--)
            Scatter(new Vector2(1.6f, 1.2f), 0.6f, o =>
            {
                // Planks that dry
                for (int k = 0; k < 6; k++)
                    o.Box(0f, k * 0.3f, 0f, k % 2 == 0 ? 3f : 0.3f, 0.12f, k % 2 == 0 ? 2.2f : 2.2f, Stuff.Planks, new Vector3(1.15f, 0.95f, 0.7f) * (1f - 0.04f * k), solid: false);
                o.Box(0f, 0f, 0f, 3f, 1.6f, 2.2f, Stuff.Planks, drawn: false);
            }, 20, 0.2f);
        Strew(Kit.Stump, (int)(_room * 0.9f), 0.35f, gap: 0.8f);
        Strew(Kit.Crane, 1, 0.3f, 0.8f);
        Litter((int)(_room * 0.2f), 0.2f, green: false);
        Trees((int)(_room * 0.7f), 1f);
    }

    /// <summary>Rows of vines around a manor, and a hall with vats.</summary>
    private void Vineyard()
    {
        float square = Math.Clamp(_room * 0.17f, 4.8f, 8f);
        Open(Center, square);
        for (int i = 0; i < 2 && _houses == 0; i++)
            Stead(i == 0 && _room > 30f ? HouseRule.Manor : HouseRule.House, Center, _start + MathF.PI, square + 0.8f);
        var wine = _style with { Accent = new Vector3(0.42f, 0.12f, 0.5f) };
        for (int s = 1; s >= -1; s -= 2)
            for (int tries = 0; tries < 10; tries++)
                if (new Plot(Center + _aside * s * (square + 4.6f + tries * 0.4f), new Vector2(6.4f, 3.6f), AngleOf(-_aside * s)) is var hall && Take(hall, 0.8f))
                {
                    var m = On(hall);
                    Shed(m, 12f, 6.2f, _style);
                    for (int i = 0; i < 3; i++)
                    {
                        Set(m.Within((i - 1) * 3.7f, 0f, -0.7f), Kit.Vat, wine);
                        Work(m.Within((i - 1) * 3.7f, 0f, -0.7f), 0f, 2.7f);
                    }
                    Prize(Whole(m), 1.85f, 0f, 2f, 0f);
                    (s, tries) = (-1, 10);
                }
        Raise(_start);
        float turn = _start + _dice.Next(2) * MathF.PI / 2f;
        var grapes = _style with { Accent = _dice.Next(3) == 0 ? new Vector3(0.7f, 0.85f, 0.2f) : new Vector3(0.35f, 0.1f, 0.5f) };
        for (int i = _crafted ? 46 : 0; i < 46; i++)
        {
            int across = i < 24 ? 3 + _dice.Next(2) : 2, rows = i < 24 ? 3 + _dice.Next(3) : 2;
            var half = new Vector2(across * 1.5f + 0.2f, rows * 1.1f + 0.1f);
            Scatter(half, 1f, m =>
            {
                m.Box(0f, -0.3f, 0f, half.X * 2f, 0.33f, half.Y * 2f, Stuff.Soil, solid: false);
                for (int z = 0; z < rows; z++)
                    for (int x = 0; x < across; x++)
                        if (!(_withered && m.Its.Dice.Next(3) == 0))
                            Set(m.Within((x - (across - 1) / 2f) * 3f, 0f, (z - (rows - 1) / 2f) * 2.2f), Kit.Vines, grapes);
                Work(m, 0f, half.Y + 0.5f);
            }, 4, 0.2f, faces: _ => turn);
        }
        Homes((int)(_room / 18f), Center, _room * 0.5f, null, HouseRule.Cottage);
        Floor(Center, square, Stuff.Soil);
        Goods.Well(On(new Plot(Center + Toward(_start + 2.4f) * square * 0.45f, new Vector2(1.2f), _start)), _style);
        _stands.Add((Center + Toward(_start - 1.8f) * square * 0.6f, _start - 0.4f));
        Litter((int)(_room * 0.3f), 0.2f);
    }

    /// <summary>Fruit trees in straight lines, with hives between them.</summary>
    private void Orchard()
    {
        float square = Math.Clamp(_room * 0.17f, 4.6f, 8f);
        Open(Center, square);
        Stead(HouseRule.House, Center, _start + MathF.PI, square + 0.8f);
        Stead(HouseRule.Barn, Center, _start + MathF.PI / 2f, square + 0.8f);
        Homes(1 + (int)(_room / 20f), Center, _room * 0.45f, null, HouseRule.Cottage);
        Raise(_start);
        // Whoever keeps bees keeps what they earn among them.
        Scatter(new Vector2(3f, 2.4f), 1f, m =>
        {
            for (int i = 0; i < 4; i++)
                Set(m.Within((i - 1.5f) * 1.5f, 0f, -1.5f), Kit.Hive, _style);
            Prize(m, 0f, 0f, 0.6f);
            Work(m, 1.4f, 0f);
        }, 80, 0.35f, faces: ToMiddle);
        float each = _dice.Between(4.6f, 5.4f), turn = _start + 0.0001f;
        int far = _crafted ? -1 : (int)(_room / each) + 1;
        for (int x = -far; x <= far; x++)
            for (int z = -far; z <= far; z++)
            {
                var at = Center + Toward(turn) * (z + 0.5f) * each + Toward(turn + MathF.PI / 2f) * (x + 0.5f) * each;
                at = new Vector2(MathF.Round(at.X * 4f) / 4f, MathF.Round(at.Y * 4f) / 4f);
                if (_dice.Next(10) != 0 && Take(new Plot(at, new Vector2(0.6f), 0f), 1.1f))
                    _trees.Add(at);
            }
        Floor(Center, square, Stuff.Soil);
        Goods.Well(On(new Plot(Center + Toward(_start + 2.4f) * square * 0.45f, new Vector2(1.2f), _start)), _style);
        for (int i = 2 + (int)(_room / 7f); i > 0; i--)
            Scatter(HalfOf(Kit.Hive), 0.5f, m => { Set(m, Kit.Hive, _style); Work(m, 0f, 1.3f); }, 20, 0.2f);
        _stands.Add((Center + Toward(_start - 1.8f) * square * 0.6f, _start - 0.4f));
        Litter((int)(_room * 0.25f), 0.2f);
    }

    /// <summary>Furnaces that never go out, chimneys, and smiths.</summary>
    private void Foundry()
    {
        float square = Math.Clamp(_room * 0.21f, 5.4f, 9.5f);
        Open(Center, square, 3.6f);
        int many = _room > 38f ? 4 : _room > 30f ? 3 : 2;
        for (int i = 0; i < many; i++)
        {
            float angle = _start + MathF.PI + (i - (many - 1) / 2f) * 0.72f;
            var plot = new Plot(Center + Toward(angle) * (square + 4.6f), HalfOf(Kit.Furnace), angle + MathF.PI);
            if (!Take(plot, 0.1f))
                continue;
            var m = Set(On(plot), Kit.Furnace, _style);
            Light(m, 0f, 2.4f, 2.8f, 16f);
            Work(m, 1.6f, 3.2f);
            _houses++;
        }
        for (int i = many; i > 0; i--)
            Scatter(HalfOf(Kit.Smokestack), 0.8f, m => { Set(m, Kit.Smokestack, _style, m.Its.Dice.Between(0.85f, 1.35f)); }, 40, 0.5f, 0.85f);
        Raise(_start);
        Stead(HouseRule.Smithy, Center, _start + 1.35f, square + 0.8f);
        Stead(HouseRule.Smithy, Center, _start - 1.35f, square + 0.8f);
        Homes(1 + (int)(_room / 12f), Center, _room * 0.5f, null, HouseRule.Storehouse, HouseRule.Smithy, HouseRule.House, HouseRule.Barracks);
        Floor(Center, square, Stuff.Cobbles, _style.InStone.Rock * 0.7f);
        // A hammer that is as large as a man
        var anvil = Whole(On(new Plot(Center - _ahead * square * 0.3f, new Vector2(1.6f), _start)));
        anvil.Show(Kit.Anvil, _style, size: new Vector3(2.4f)).Box(0f, 0f, 0f, 1.7f, 2f, 1.1f, Stuff.Iron);
        Work(anvil, 1.7f, 0f);
        Work(anvil, -1.7f, 0f);
        Prize(On(new Plot(Center + Toward(_start + 2.1f) * square * 0.68f, new Vector2(0.6f), _start + 2.1f + MathF.PI)), 0f, 0f, 0f);
        Strew(Kit.Ore, 2 + (int)(_room / 12f), 0.3f);
        Strew(Kit.Logs, 1 + (int)(_room / 18f), 0.4f);
        Strew(Kit.Minecart, 1 + (int)(_room / 15f), 0.25f);
        Litter((int)(_room * 0.4f), 0.2f, green: false);
        _stands.Add((Center + Toward(_start - 1.1f) * square * 0.62f, _start - 1.1f + MathF.PI));
    }

    // --- Faith and order --------------------------------------------------------------------------

    /// <summary>A quiet court between columns, with a chapel, a bell, and cells for those who pray.</summary>
    private void Monastery()
    {
        var stone = _style.InStone;
        float court = Math.Clamp(_room * 0.28f, 7.4f, 12.5f);
        _ways.Add(new Plot(Center, new Vector2(court - 0.9f), _start));
        Arrive(At(court - 1f), _ahead, 3.4f);
        int each = (int)((court * 2f + 1f) / 8.8f);
        for (int side = 0; side < 4; side++)
            for (int i = 0; i < Math.Max(1, each); i++)
            {
                float a = _start + side * MathF.PI / 2f;
                var plot = new Plot(Center + Toward(a) * court + Toward(a + MathF.PI / 2f) * (i - (Math.Max(1, each) - 1) / 2f) * 8.8f, new Vector2(4.3f, 0.45f), a);
                if (side == 0 && each % 2 == 1)
                    // The road goes through there.
                    for (int s = -1; s <= 1; s += 2)
                    {
                        var pole = new Plot(plot.At + _aside * s * 2.6f, new Vector2(0.6f), a + MathF.PI);
                        if (Take(pole, 0f))
                            Goods.Statue(On(pole), stone);
                    }
                else if (Take(plot, 0f))
                    Arcade(On(plot), stone);
            }
        Stead(HouseRule.Chapel, Center, _start + MathF.PI, court + 1.4f, stone);
        Stead(HouseRule.Library with { Wide = (8f, 11f), Deep = (6.5f, 7.5f) }, Center, _start + MathF.PI / 2f, court + 1.4f, stone);
        Stead(HouseRule.Barracks, Center, _start - MathF.PI / 2f, court + 1.4f, stone);
        var tower = new Plot(At(-court * 0.52f), HalfOf(Kit.Bell), _start);
        Set(On(tower), Kit.Bell, stone);
        Prize(On(tower), 0f, 0f, 1.9f);
        Raise(_start);
        Homes(1 + (int)(_room / 13f), Center, _room * 0.55f, stone, HouseRule.Cottage, HouseRule.Study, HouseRule.Bakery);
        Square(Center, court * 0.62f, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        for (int i = 0; i < 4; i++)
        {
            float a = _start + (i + 0.5f) * MathF.PI / 2f;
            Goods.Flowers(On(new Plot(Center + Toward(a) * court * 0.92f, new Vector2(1.6f, 0.9f), a)), 3.2f, 1.8f, _style, _dice.Between(0f, 1f));
        }
        Goods.Well(On(new Plot(At(court * 0.1f), new Vector2(1.2f), _start)), stone);
        for (int i = 3 + (int)(_room / 9f); i > 0; i--)
        {
            // Herbs and greens
            var half = new Vector2(_dice.Between(2.4f, 4.2f), _dice.Between(2f, 3f));
            Scatter(half, 0.9f, m => { Goods.Field(m, half.X * 2f, half.Y * 2f, _style, _withered); Work(m, 0f, half.Y + 0.5f); }, 16, 0.4f, faces: _ => _start);
        }
        _stands.Add((Center + Toward(_start + 0.8f) * court * 0.6f, _start));
        Strew(Kit.StoneLamp, (int)(_room / 6f), 0.4f, style: () => stone);
        Litter((int)(_room * 0.3f), 0.4f);
    }

    /// <summary>A high wall with a watchtower at each corner, and rows of cells.</summary>
    private void Prison()
    {
        var stone = _style.InStone;
        float far = _room - 12f, square = Math.Clamp(far * 0.36f, 4.2f, 8f);
        Open(Center, square, 3.4f, straight: true);
        Ring(far, 8, 4.2f, (m, length) =>
        {
            m.Its.Tall = 6f;
            m.Box(0f, -House.Deep, 0f, length, House.Deep + 4.8f, 0.7f, stone.Wall, stone.WallTint);
            m.Box(0f, 4.8f, 0f, length, 0.25f, 1f, Stuff.Carved, stone.Rock);
            for (float x = -length / 2f + 0.5f; x < length / 2f; x += 1f)
                m.Box(x, 5.05f, 0f, 0.07f, 0.7f, 0.07f, Stuff.Iron, solid: false, fine: true);
        }, m => Set(m, Kit.Watchtower, _style));
        for (int side = 0; side < (far > 20f ? 3 : 2); side++)
        {
            // At the back first, then to the sides
            float a = _start + MathF.PI + side switch { 0 => 0f, 1 => 1.35f, _ => -1.35f };
            int cells = Math.Clamp((int)(far * 0.24f), 3, 7);
            for (int tries = 0; tries < 8; tries++)
                if (new Plot(Center + Toward(a) * (square + 2.6f + tries * 0.5f), new Vector2(cells * 1.5f + 0.3f, 1.9f), a + MathF.PI) is var plot && Take(plot, 0.6f))
                {
                    Cells(On(plot), cells, stone);
                    _houses++;
                    break;
                }
        }
        Raise(_start);
        for (int i = 0; i < 1 + (int)(far / 10f); i++)
            for (int tries = 0; tries < 40; tries++)
            {
                var at = Center + Toward(_start + _dice.Between(0.4f, MathF.Tau - 0.4f)) * _dice.Between(square + 3f, far - 3f);
                if (TryHouse(i == 0 ? HouseRule.Barracks with { Wide = (7f, 9f) } : HouseRule.Storehouse with { Wide = (6f, 7f) }, stone, half => new Plot(at, half, ToMiddle(at)), 1.2f))
                    break;
            }
        Floor(Center, square, Stuff.Cobbles, stone.Rock * 0.85f);
        // Where everyone could see them
        var stocks = Whole(On(new Plot(Center, new Vector2(1.4f), _start)));
        stocks.Drum(0f, -0.3f, 0f, 3.4f, 0.6f, Stuff.Planks, _style.Wood);
        for (int s = -1; s <= 1; s += 2)
            stocks.Box(s * 0.8f, 0.3f, 0f, 0.18f, 1.6f, 0.18f, Stuff.Timber, _style.Wood);
        stocks.Box(0f, 1.15f, 0f, 1.6f, 0.5f, 0.12f, Stuff.Planks, _style.Wood * 0.8f);
        Work(stocks, 2.5f, 0f);
        Strew(Kit.Cage, 1 + (int)(far / 9f), 0.2f, far / _room * 0.85f);
        Litter((int)(far * 0.4f), 0f, green: false);
        _stands.Add((Center + Toward(_start + 1.1f) * square * 0.7f, _start));
    }

    /// <summary>Small rooms side by side, closed with bars. The doors of some stand open.</summary>
    private void Cells(Mason m, int many, Style style)
    {
        const float wide = 3f, deep = 3.4f, tall = 2.7f;
        m.Its.Tall = 5f;
        float x0 = -many * wide / 2f;
        m.Box(0f, -0.4f, -deep / 2f + 0.15f, many * wide + 0.3f, tall + 0.4f, 0.3f, style.Wall, style.WallTint);
        m.Box(0f, tall, 0f, many * wide + 0.6f, 0.3f, deep + 0.5f, Stuff.Carved, style.Rock);
        for (int i = 0; i <= many; i++)
            m.Box(x0 + i * wide, -0.4f, 0.1f, 0.3f, tall + 0.4f, deep - 0.2f, style.Wall, style.WallTint);
        int treasure = m.Its.Dice.Next(many);
        for (int i = 0; i < many; i++)
        {
            float x = x0 + (i + 0.5f) * wide;
            bool open = i == treasure || m.Its.Dice.Next(2) == 0;
            for (int k = 0; k < 9; k++)
                if (x - 1.2f + k * 0.3f is var at && !(open && k is > 1 and < 7))
                    m.Box(at, 0f, deep / 2f - 0.1f, 0.06f, tall, 0.06f, Stuff.Iron, solid: false);
            if (open)
            {
                for (int s = -1; s <= 1; s += 2)
                    m.Box(x + s * 1.1f, 0f, deep / 2f - 0.1f, 0.6f, tall, 0.1f, Stuff.Iron, drawn: false);
                // The door, turned outward
                for (int k = 0; k < 5; k++)
                    m.Box(x + 0.78f, 0.1f, deep / 2f + 0.05f + k * 0.26f, 0.06f, tall - 0.4f, 0.06f, Stuff.Iron, solid: false);
            }
            else
                m.Box(x, 0f, deep / 2f - 0.1f, wide, tall, 0.1f, Stuff.Iron, drawn: false);
            if (i == treasure)
                Prize(m, x, 0f, -0.8f);
            else
                m.Within(x - 0.8f, 0f, -0.3f).Show(Kit.Bed, style, fine: true).Box(0f, 0f, 0f, 1f, 0.5f, 2f, Stuff.Planks, style.Wood, fine: true);
        }
    }

    /// <summary>Pointed trunks around tents and watchtowers.</summary>
    private void Stockade()
    {
        float far = _room - (_lay == null ? 12f : 13.2f), square = Math.Clamp(far * 0.34f, 4.4f, 8f);
        Open(Center, square, 3.4f, straight: true);
        Ring(far, 8, 4f, (m, length) =>
        {
            int parts = Math.Max(1, (int)MathF.Round(length / 2f));
            for (int i = 0; i < parts; i++)
                Set(m.Within(((i + 0.5f) / parts - 0.5f) * length, 0f, 0f), Kit.Palisade, _style, 1f);
        }, m => { if (m.Its.Dice.Next(3) != 0) Set(m, Kit.Watchtower, _style); });
        if (!Stead(HouseRule.Barracks with { Wide = (8f, far > 16f ? 11f : 9f) }, Center, _start + MathF.PI, square + 0.6f))
            for (int i = 0; i < 80 && !Pitch(Center + Toward(_start + MathF.PI + (i % 40 + 1) / 2 * (i % 2 == 0 ? 0.15f : -0.15f)) * (square + (i < 40 ? 4.2f : 5f)), i < 6 ? 2.8f : i < 40 ? 2.4f : 2f, _style, chest: true); i++) { }
        Raise(_start);
        for (int i = 0; i < 2 + (int)(far / 5f); i++)
            for (int tries = 0; tries < 30; tries++)
                if (Pitch(Center + Toward(_dice.Between(0f, MathF.Tau)) * _dice.Between(square + 3f, far - 3.4f), 2.8f, _style.Next(ref _dice), chest: true))
                    break;
        Floor(Center, square, Stuff.Soil);
        Fire(Center, 1.3f);
        Prize(On(new Plot(Center + Toward(_start + 2.2f) * square * 0.7f, new Vector2(0.6f), _start + 2.2f + MathF.PI)), 0f, 0f, 0f);
        for (int i = 0; i < 4; i++)
        {
            float a = _start + 0.8f + i * MathF.PI / 2f;
            On(new Plot(Center + Toward(a) * 2.8f, default, a)).Show(Kit.Log, _style).Box(0f, 0f, 0f, 1.7f, 0.42f, 0.4f, Stuff.Timber, _style.Wood);
        }
        for (int i = 1 + (int)(far / 8f); i > 0; i--)
            Scatter(new Vector2(0.6f), 0.7f, m =>
            {
                // A man of straw to practise on
                m.Show(Kit.Scarecrow, _style).Box(0f, 0f, 0f, 0.5f, 1.9f, 0.3f, Stuff.Straw);
                Work(m, 0f, 1.3f);
            }, 20, 0.1f, far / _room * 0.85f, ToMiddle);
        Strew(Kit.Catapult, 1, 0.2f, far / _room * 0.8f);
        // Outside, against whoever comes
        for (int i = (int)(_room * 0.3f); i > 0; i--)
            Scatter(new Vector2(1.6f, 0.7f), 0.8f, m => Goods.Barricade(m, _style), 10, (far + 2f) / _room, faces: at => AngleOf(at - Center));
        Litter((int)(far * 0.5f), 0f);
        _stands.Add((Center + Toward(_start - 1.2f) * square * 0.66f, _start));
    }

    /// <summary>Warm water between columns. The largest pool heals.</summary>
    private void Baths()
    {
        var stone = _style.InStone;
        float pool = Math.Clamp(_room * 0.13f, 3.6f, 4.4f), court = pool + 4.4f;
        Open(Center, court, 3.6f);
        RoundPool(On(new Plot(Center, new Vector2(pool), _start)), pool, stone);
        var middle = Whole(On(new Plot(Center, new Vector2(1f), _start)));
        middle.Drum(0f, -0.2f, 0f, 1.4f, 0.9f, Stuff.Carved, stone.Rock);
        middle.Show(Kit.Statue, stone, y: 0.4f, size: new Vector3(0.8f)).Box(0f, 0.7f, 0f, 1f, 2.6f, 1f, Stuff.Carved, stone.Rock);
        _spring = Center;
        for (int i = 0; i < 12; i++)
        {
            float a = _start + (i + 0.5f) * MathF.Tau / 12f;
            var plot = new Plot(Center + Toward(a) * court, new Vector2(0.55f), a);
            _plots.Add(plot);
            var column = On(plot);
            column.Its.Tall = 5f;
            column.Show(Kit.Column, stone, tall: 4f).Drum(0f, 0f, 0f, 0.8f, 4f, Stuff.Carved, stone.Rock);
        }
        var half = new Vector2(MathF.Min(8f, _room * 0.24f), MathF.Min(8f, _room * 0.24f));
        var house = new Plot(At(-court - half.Y - 1f), half, _start);
        _plots.Add(house);
        _houses++;
        _ways.Add(new Plot(At(-court - 0.2f), new Vector2(1.4f, 0.8f), _start));
        Temple(On(house), half * 2f - new Vector2(1f), stone, chest: true);
        for (int s = -1; s <= 1; s += 2)
            for (int tries = 0; tries < 8; tries++)
                if (new Plot(Center + _aside * s * (court + 4.4f + tries * 0.4f), new Vector2(3f, 3.4f), _start) is var side && Take(side, 0.7f))
                {
                    Basin(On(side), 6f, 6.8f, stone, s > 0 ? new Vector3(0.7f, 1.15f, 1f) : null);
                    break;
                }
        // It has its spring already.
        (_landmark, var known) = (IslandLandmark.None, _landmark);
        Raise(_start);
        _landmark = known;
        Homes(1 + (int)(_room / 14f), Center, _room * 0.55f, stone, HouseRule.House, HouseRule.Tavern, HouseRule.Cottage);
        Square(Center, court, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        for (int i = 2 + (int)(_room / 14f); i > 0; i--)
            Scatter(new Vector2(2.3f), 0.9f, m => RoundPool(m, 2.2f, stone), 30, 0.4f);
        for (int i = 2 + (int)(_room / 12f); i > 0; i--)
            Scatter(new Vector2(1.2f, 0.5f), 0.8f, m => m.Box(0f, -0.2f, 0f, 2.2f, 0.65f, 0.7f, Stuff.Carved, stone.Rock), 14, 0.2f, faces: ToMiddle);
        for (int i = (int)(_room * 0.35f); i > 0; i--)
            switch (_dice.Next(4))
            {
                case 0: Scatter(new Vector2(1.2f), 0.9f, m => Goods.Statue(m, stone), 12, 0.3f, faces: ToMiddle); break;
                case 1: Scatter(new Vector2(0.55f), 0.7f, m => Bush(m, stone), 12); break;
                case 2: Garden(); break;
                default: Tree(1.4f); break;
            }
        _stands.Add((Center + Toward(_start + 0.55f) * (court - 1.4f), _start + 0.55f));
    }

    /// <summary>Red gates one after another, up to a small temple, and lamps of stone.</summary>
    private void Shrine()
    {
        var stone = _style.InStone;
        var half = new Vector2(MathF.Min(6.5f, _room * 0.2f), MathF.Min(7.5f, _room * 0.23f));
        var main = new Plot(At(-_room * 0.42f), half, _start);
        _plots.Add(main);
        _houses++;
        Temple(On(main), half * 2f - new Vector2(1f), stone, chest: true);
        var front = main.At + _ahead * (half.Y + 3.8f);
        Open(front, 4.2f, 3f, straight: true);
        Road(main.At + _ahead * half.Y, front, 3f);
        if (_lay != null)
            foreach (var (at, yaw) in Marks(_dice.Between(2.4f, 4f)))
                if (Vector2.Distance(at, front) > 4.6f && Vector2.Distance(at, _landing) > 6.5f && Vector2.Distance(at, main.At) > half.Y + 3f)
                    Set(On(new Plot(at, HalfOf(Kit.Torii), yaw)), Kit.Torii, stone);
        float length = Vector2.Distance(front, _landing) - 9f;
        int gates = Math.Max(3, (int)(length / _dice.Between(2f, 3.2f)));
        for (int i = 0; i < gates && _lay == null; i++)
            Set(On(new Plot(front + _ahead * (4.4f + i * (length - 4.4f) / (gates - 1)), HalfOf(Kit.Torii), _start)), Kit.Torii, stone);
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < 3; i++)
                TrySet(Kit.StoneLamp, front + _ahead * (5f + i * length / 3f) + _aside * s * 3.4f, _start, style: stone, gap: 0.1f);
        for (int s = -1; s <= 1; s += 2)
            for (int tries = 0; tries < 8; tries++)
                if (new Plot(front + _aside * s * (8f + tries * 0.4f), new Vector2(3f, 2.6f), _start) is var pond && Take(pond, 0.8f))
                {
                    Basin(On(pond), 6f, 5.2f, stone, new Vector3(0.7f, 1f, 0.9f));
                    break;
                }
        Raise(_start);
        for (int i = 1 + (int)(_room / 16f); i > 0; i--)
            Scatter(new Vector2(3.2f, 4f), 1.2f, m => Temple(m, new Vector2(5.6f, 7.2f), stone, chest: true), 60, 0.35f, faces: at => AngleOf(front - at));
        Homes(1 + (int)(_room / 16f), front, _room * 0.45f, null, HouseRule.House, HouseRule.Cottage);
        Scatter(HalfOf(Kit.Bell), 1f, m => Set(m, Kit.Bell, stone), 60, 0.2f, 0.8f, at => AngleOf(front - at));
        Square(front, 4.2f, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.9f);
        Strew(Kit.StoneLamp, (int)(_room * 0.3f), 0.25f, style: () => stone);
        Strew(Kit.Torii, (int)(_room / 14f), 0.4f, least: 0.7f, most: 1.1f, faces: ToMiddle, style: () => stone);
        Trees((int)(_room * 0.7f), 1f);
        for (int i = (int)(_room * 0.2f); i > 0; i--)
            Garden();
        _stands.Add((front + _aside * 2.8f, _start));
    }

    // --- For fun ----------------------------------------------------------------------------------

    /// <summary>A carousel, a wheel, a large tent, and things to buy.</summary>
    private void Fair()
    {
        float square = Math.Clamp(_room * 0.26f, 7.4f, 11.5f);
        Open(Center, square, 3.8f);
        for (int i = 0; i < 10 && !Pitch(Center + Toward(_start + MathF.PI + (i + 1) / 2 * (i % 2 == 0 ? 0.13f : -0.13f)) * (square + 6.4f), _room > 34f ? 5.4f : 4.4f, Bright(), chest: true); i++) { }
        float size = _room > 40f ? 1.6f : _room > 32f ? 1.3f : 1f;
        for (int i = 0; i < 40; i++)
            if (_start + (i % 2 == 0 ? 1f : -1f) * _dice.Between(0.9f, 2.4f) is var a && TrySet(Kit.Wheel, Center + Toward(a) * _dice.Between(square + 3f, _room - 5f * size), a + MathF.PI, size, 0.8f))
                break;
        Raise(_start);
        Tents(2 + (int)(_room / 9f), square + 4f);
        Homes((int)(_room / 22f), Center, _room * 0.6f, null, HouseRule.Tavern);
        Floor(Center, square, Stuff.Cobbles);
        Set(On(new Plot(Center, new Vector2(3.9f), _start)), Kit.Carousel, _style);
        for (int i = 0; i < 4; i++)
        {
            float a = _start + MathF.PI / 4f + i * MathF.PI / 2f;
            Stall(new Plot(Center + Toward(a) * (square - 1.2f), new Vector2(1.7f, 1.4f), a + MathF.PI));
        }
        for (int i = 2 + (int)(_room / 8f); i > 0; i--)
            Scatter(new Vector2(1.7f, 1.4f), 0.8f, m => Goods.Stall(m, Bright()), 20, 0.3f, faces: ToMiddle);
        foreach (var (from, to, wide) in _roads.ToList())
            if (Vector2.Distance((from + to) / 2f, _landing) > 9f)
                Hang((from, to, wide), 0.8f);
        Strew(Kit.Ball, (int)(_room / 9f), 0.3f, least: 0.8f, most: 1.5f, style: Bright);
        for (int i = (int)(_room * 0.35f); i > 0; i--)
            Scatter(new Vector2(0.5f), 0.8f, m => Goods.Pole(m, Bright()), 10, 0.3f, faces: ToMiddle);
        Litter((int)(_room * 0.3f), 0.3f);
    }

    /// <summary>Cages and pens with animals from everywhere.</summary>
    private void Menagerie()
    {
        float square = Math.Clamp(_room * 0.2f, 5.4f, 9f);
        Open(Center, square, 3.6f);
        Stead(HouseRule.Manor with { Wing = 0f, Wide = (8f, 11f), Deep = (6.5f, 8f) }, Center, _start + MathF.PI, square + 0.8f);
        for (int i = 0; i < (int)(_room / 4.4f); i++)
        {
            var half = new Vector2(_dice.Between(3.6f, 5.4f), _dice.Between(3.2f, 4.4f)) * (_room < 32f ? 0.85f : 1f);
            Scatter(half, 1.2f, m =>
            {
                Goods.Pen(Whole(m), half.X * 2f, half.Y * 2f, _style);
                m.Box(half.X * 0.55f, 0f, -half.Y * 0.6f, 1.6f, 0.4f, 0.6f, Stuff.Planks, _style.Wood);
                if (m.Its.Dice.Next(2) == 0)
                    Goods.Haystack(m.Within(-half.X * 0.55f, 0f, -half.Y * 0.45f));
                _pens.Add((new Vector2(m.Its.Middle.X, m.Its.Middle.Z), MathF.Min(half.X, half.Y) - 1.3f));
                Work(m, 0f, half.Y + 1f);
            }, 40, 0.3f, faces: ToMiddle);
        }
        for (int i = 3 + (int)(_room / 9f); i > 0; i--)
            Scatter(HalfOf(Kit.Cage), 0.9f, m =>
            {
                Set(m, Kit.Cage, _style);
                _pens.Add((new Vector2(m.Its.Middle.X, m.Its.Middle.Z), 0.4f));
            }, 40, 0.2f, 0.9f, ToMiddle);
        Raise(_start);
        Homes(1 + (int)(_room / 18f), Center, _room * 0.5f, null, HouseRule.Cottage, HouseRule.Barn);
        Floor(Center, square, Stuff.Cobbles);
        Goods.Fountain(On(new Plot(Center, new Vector2(2.4f), _start)), _style.InStone);
        for (int s = -1; s <= 1; s += 2)
            Stall(new Plot(Center + Toward(_start + s * 1.1f) * (square - 1.3f), new Vector2(1.7f, 1.4f), _start + s * 1.1f + MathF.PI));
        Prize(On(new Plot(Center + Toward(_start + 2.6f) * (square - 0.8f), new Vector2(0.6f), _start + 2.6f + MathF.PI)), 0f, 0f, 0f);
        Litter((int)(_room * 0.4f), 0.2f);
    }

    /// <summary>Rows of seats in half a ring, and a stage with a wall of columns behind it.</summary>
    private void Theatre()
    {
        const int sides = 12;
        const float rise = 0.36f, deep = 0.9f;
        var stone = _style.InStone;
        float ring = Math.Clamp(_room * 0.24f, 5.6f, 10f), tan = MathF.Tan(MathF.PI / sides);
        int tiers = Math.Clamp((int)((_room - 11.5f - ring) / deep) - 1, 3, 9);
        float back = ring + tiers * deep;
        _plots.Add(new Plot(Center, new Vector2(back + 0.8f), _start));
        Arrive(At(ring * 0.7f), _ahead, 3.2f);
        var m = On(Rounded(new Plot(Center, new Vector2(back), _start)));
        m.Its.Tall = tiers * rise + 3f;
        for (int i = -3; i <= 3; i++)
        {
            float a = i * MathF.Tau / sides;
            for (int k = 0; k < tiers && i != 0; k++)
                if (ring + (k + 0.5f) * deep is var far)
                    m.Within(MathF.Sin(a) * far, 0f, MathF.Cos(a) * far, a).Box(0f, -0.4f, 0f, 2f * (far + deep / 2f) * tan, 0.4f + (k + 1) * rise, deep, Stuff.Carved, stone.Rock * (k % 2 == 0 ? 1f : 0.9f));
            if (i == 0)
                continue;
            var on = m.Within(MathF.Sin(a) * (back + 0.3f), 0f, MathF.Cos(a) * (back + 0.3f), a);
            on.Box(0f, -0.4f, 0f, 2f * (back + 0.6f) * tan, tiers * rise + 1.5f, 0.6f, stone.Wall, stone.WallTint);
            Goods.Flag(on, 0f, tiers * rise + 1.1f, 0f, stone);
        }
        // Whoever sits highest has the best view, and what someone forgot there.
        Prize(m.Within(MathF.Sin(MathF.PI / 3f) * (back - deep / 2f), 0f, MathF.Cos(MathF.PI / 3f) * (back - deep / 2f), MathF.PI / 3f + MathF.PI), 0f, tiers * rise, 0f);
        // The stage, two steps high
        float wide = ring * 2f - 0.5f, stage = MathF.Min(5.4f, ring * 0.8f);
        var play = Whole(m.Within(0f, 0f, -ring * 0.35f - stage / 2f));
        play.Box(0f, -0.4f, 0f, wide, 0.96f, stage, Stuff.Planks, _style.Wood);
        play.Box(0f, -0.4f, stage / 2f + 0.3f, wide * 0.5f, 0.68f, 0.6f, Stuff.Planks, _style.Wood * 0.85f);
        var wall = m.Within(0f, 0f, -ring * 0.35f - stage - 0.5f);
        wall.Wall(wide, -0.4f, 6f, 0.7f, stone.Wall, stone.WallTint, [new Mason.Gap(-wide * 0.3f, 1.5f, 0f, 3.4f), new Mason.Gap(0f, 2f, 0f, 3.9f), new Mason.Gap(wide * 0.3f, 1.5f, 0f, 3.4f)]);
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < 2; i++)
                play.Show(Kit.Column, stone, s * wide * (0.16f + i * 0.28f), 0.56f, -stage / 2f + 0.5f).Drum(s * wide * (0.16f + i * 0.28f), 0.56f, -stage / 2f + 0.5f, 0.75f, 4f, Stuff.Carved, stone.Rock);
        play.Box(0f, 4.56f, -stage / 2f + 0.5f, wide, 0.6f, 0.9f, Stuff.Carved, stone.Rock);
        for (int s = -1; s <= 1; s += 2)
            Goods.Banner(play, s * wide * 0.3f, 4.5f, -stage / 2f + 1f, 3.4f, _style with { Accent = _style.Strict ? _style.Accent : new Vector3(0.85f, 0.1f, 0.15f) });
        Goods.Statue(play.Within(wide * 0.36f, 0.56f, 0f), stone);
        _houses++;
        _squares.Add((Center + _ahead * ring * 0.25f, ring * 0.55f));
        On(new Plot(At(ring * 0.1f), default, _start + MathF.PI / 8f), 0f).Drum(0f, -0.3f, 0f, ring * 1.6f, 0.33f, Stuff.Cobbles, stone.Rock, solid: false);
        Work(play, -wide * 0.2f, 0.3f);
        Raise(_start);
        Homes(2 + (int)(_room / 14f), Center, back + 3f, null, HouseRule.Tavern, HouseRule.House, HouseRule.Storehouse);
        Tents((int)(_room / 18f), back + 4f);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        Scatter(new Vector2(1.7f, 1.4f), 0.8f, o =>
        {
            Goods.Stall(o, _style, sells: true);
            _stands.Add(Stand.Behind(o));
        }, 60, (back + 1f) / _room, faces: ToMiddle);
        Litter((int)(_room * 0.35f), (back + 1f) / _room);
    }

    /// <summary>More stalls than anywhere else, under strings of flags.</summary>
    private void Bazaar()
    {
        float square = Math.Clamp(_room * 0.2f, 5.6f, 9f);
        Open(Center, square, 4f);
        for (int i = 1; i < 5; i++)
            Winding(Center + Toward(_start + i * MathF.Tau / 5f) * square * 0.85f, Center + Toward(_start + i * MathF.Tau / 5f) * (_room - 3f), 3.4f, 0.08f);
        Raise(_start);
        // On both sides of each lane
        int most = 14 + (int)(_room * 0.6f), stalls = 0;
        foreach (var (from, to, wide) in _roads.ToList())
            for (int s = -1; s <= 1; s += 2)
            {
                Vector2 way = Vector2.Normalize(to - from), side = new Vector2(way.Y, -way.X) * s;
                for (float along = 1.8f; along < Vector2.Distance(from, to) - 0.5f; along += 3.9f)
                    if (new Plot(from + way * along + side * (wide / 2f + 1.7f), new Vector2(1.7f, 1.4f), AngleOf(-side)) is var plot && stalls < most && _dice.Next(7) != 0 && Take(plot, 0.12f))
                        if (stalls++ % 3 == 0)
                            Stall(plot);
                        else
                            Goods.Stall(On(plot), Bright());
            }
        Tents(3 + (int)(_room / 8f), square + 4f);
        Homes(1 + (int)(_room / 14f), Center, _room * 0.45f, null, HouseRule.Storehouse, HouseRule.Tavern, HouseRule.House);
        foreach (var (from, to, wide) in _roads.ToList())
            if (Vector2.Distance((from + to) / 2f, _landing) > 9f)
                Hang((from, to, wide), 0.6f);
        Floor(Center, square, Stuff.Cobbles);
        Goods.Fountain(On(new Plot(Center, new Vector2(2.4f), _start)), _style.InStone);
        Prize(On(new Plot(Center + Toward(_start + 1f) * square * 0.75f, new Vector2(0.6f), _start + 1f + MathF.PI)), 0f, 0f, 0f);
        for (int i = (int)(_room * 0.5f); i > 0; i--)
            Scatter(new Vector2(1.1f, 0.9f), 0.5f, m =>
            {
                // Carpets on the ground, with things on them
                m.Show(Kit.Rug, Bright(), 0f, 0.01f, 0f, size: new Vector3(1f, 1f, 0.7f));
                if (m.Its.Dice.Next(2) == 0)
                    m.Show(Kit.Jars, _style, -0.4f, 0.04f, 0f, fine: true);
                m.Show(Kit.Bolts, _style, 0.4f, 0.04f, 0f, fine: true);
            }, 10, 0.2f, faces: ToMiddle);
        Litter((int)(_room * 0.5f), 0.2f);
    }

    // --- Strange homes ------------------------------------------------------------------------------

    /// <summary>Round homes under the caps of mushrooms, or of blocks of snow.</summary>
    private void Huts(bool ice)
    {
        float square = Math.Clamp(_room * 0.2f, 5f, 9f);
        Open(Center, square);
        Style Hers()
        {
            var hers = _style.Next(ref _dice);
            return ice ? hers with { Wall = Stuff.Plaster, WallTint = new Vector3(1.1f, 1.18f, 1.28f), Rock = new Vector3(1.1f, 1.2f, 1.35f), Crown = Kit.IceDome }
                : hers with { Wall = Stuff.Plaster, WallTint = new Vector3(1.15f, 1.05f, 0.85f), Crown = Kit.Cap, Accent = _style.Strict ? hers.Accent : _dice.Next(3) == 0 ? Style.Hue(_dice.Between(0f, 1f), 0.75f, 0.95f) : new Vector3(0.9f, 0.12f, 0.1f) };
        }
        bool Build(Vector2 at, float reach, bool tower)
        {
            var plot = new Plot(at, new Vector2(reach + (ice ? 0.7f : 0.9f)), ToMiddle(at));
            var door = new Plot(at + Toward(plot.Yaw) * (plot.Half.Y + 0.9f), new Vector2(0.95f, 0.8f), plot.Yaw);
            if (_plots.Exists(p => p.Meets(door, 0f)) || !Take(plot, 0.9f))
                return false;
            _ways.Add(door);
            _houses++;
            if (tower)
                Tower.Build(On(plot), 8, reach, 2 + _dice.Next(_far ? 3 : 2), [new(0, 0)], Hers(), stairs: true, pointed: true, chest: true);
            else
                Hut(On(plot), reach, Hers(), chest: _houses % 2 == 1);
            return true;
        }
        _hut = at => Build(at, _dice.Between(2.7f, 3.7f), false);
        for (int i = 0; i < 9 && !Build(Center + Toward(_start + MathF.PI + (i + 1) / 2 * (i % 2 == 0 ? 0.12f : -0.12f)) * (square + 5.4f), ice ? 4.2f : 3.8f, !ice); i++) { }
        Raise(_start);
        for (int i = 0, many = 5 + (int)(_room / 4.5f); i < many; i++)
            for (int tries = 0; tries < 25; tries++)
                if ((!ice && _dice.Next(4) == 0) is var tower && Build(Center + Toward(_dice.Between(0f, MathF.Tau)) * _dice.Between(square + 3.8f, _room - 4f), tower ? 3.6f : _dice.Between(2.7f, 3.7f), tower))
                    break;
        Floor(Center, square, ice ? Stuff.Plaster : Stuff.Soil, ice ? new Vector3(1.05f, 1.15f, 1.3f) : null);
        if (ice)
        {
            Fire(Center, 1.3f);
            // Where they fish through the ice
            Scatter(new Vector2(3.4f), 1f, m => { RoundPool(m, 3.2f, _style with { Rock = new Vector3(1.1f, 1.2f, 1.35f) }); Work(m, 0f, 3.9f); Work(m, 3.9f, 0f); }, 60, 0.3f);
            for (int i = 2 + (int)(_room / 9f); i > 0; i--)
                Scatter(new Vector2(0.8f), 0.7f, m => m.Show(Kit.Snowman, Bright()).Box(0f, 0f, 0f, 0.8f, 2.2f, 0.8f, Stuff.Plaster), 14, 0.2f, faces: ToMiddle);
            for (int i = (int)(_room * 0.35f); i > 0; i--)
            {
                float size = _dice.Between(0.7f, 2.2f);
                var cold = _style with { Accent = new Vector3(0.6f, 1.1f, 1.7f) };
                Scatter(new Vector2(0.65f * size), 0.5f, m => Set(m, Kit.Crystal, cold, size), 12, 0.4f);
            }
            Strew(Kit.Skiff, 1, 0.4f, style: Bright);
        }
        else
        {
            Goods.Well(On(new Plot(Center + Toward(_start + 2.4f) * square * 0.4f, new Vector2(1.2f), _start)), _style);
            Strew(Kit.Toadstool, (int)(_room * 0.8f), 0.2f, least: 0.5f, most: 2.6f, gap: 0.6f, style: () => _style.Strict || _dice.Next(3) != 0 ? _style.Next(ref _dice) : Bright());
            for (int i = 2 + (int)(_room / 12f); i > 0; i--)
                Scatter(new Vector2(3f, 2.4f), 0.9f, m => { Goods.Field(m, 6f, 4.8f, _style, _withered); Work(m, 0f, 2.9f); }, 16, 0.3f);
            for (int i = (int)(_room * 0.25f); i > 0; i--)
                Garden();
        }
        _stands.Add((Center + Toward(_start - 1.7f) * square * 0.62f, _start - 0.5f));
        Litter((int)(_room * 0.3f), 0.2f, green: !ice);
    }

    /// <summary>One round room under a crown of its own, with someone's things in it.</summary>
    private static void Hut(Mason m, float reach, Style style, bool chest)
    {
        const int sides = 8;
        const float tall = 2.45f, thick = 0.4f;
        float half = reach * MathF.Tan(MathF.PI / sides);
        m.Its.Tall = tall + 1f;
        m.Its.Half = new Vector2(reach);
        for (int side = 0; side < sides; side++)
        {
            float a = side * MathF.Tau / sides;
            var wall = m.Within(MathF.Sin(a) * (reach - thick / 2f), 0f, MathF.Cos(a) * (reach - thick / 2f), a);
            wall.Wall(half * 2f, -0.4f, tall + 0.4f, thick, style.Wall, style.WallTint, side == 0 ? [new Mason.Gap(0f, 1.3f, 0f, 2.65f)] : side is 2 or 6 ? [new Mason.Gap(0f, 0.7f, 1.5f, 2.2f)] : []);
            if (side == 0 && !m.Decays)
                for (int s = -1; s <= 1; s += 2)
                    wall.Box(s * 0.78f, -0.2f, 0.35f, 0.3f, 2.5f, 0.9f, style.Wall, style.WallTint * 0.95f);
        }
        float broad = (reach + (style.Crown == Kit.Cap ? 0.35f : 0.2f)) / 4f;
        if (!m.Decays)
        {
            m.Show(style.Crown, style, 0f, tall - 0.05f, 0f, size: new Vector3(broad, broad * 0.85f, broad)).Drum(0f, tall, 0f, reach * 2.1f, reach * 0.95f, style.Wall, cone: true);
            // Over the door
            m.Box(0f, 2.3f, reach + 0.3f, 1.9f, 0.3f, 1f, style.Wall, style.WallTint * 0.95f);
        }
        m.Show(Kit.Rug, style, 0f, 0.01f, 0f, size: new Vector3(reach * 0.45f, 1f, reach * 0.5f), fine: true).Box(0f, 0f, 0f, 1f, 0.03f, 1f, Stuff.Canvas, style.Accent, solid: false, fine: true);
        float back = reach - 1.15f;
        m.Within(-back, 0f, 0f).Show(Kit.Bed, style, fine: true).Box(0f, 0f, 0f, 1f, 0.5f, 2f, Stuff.Planks, style.Wood, fine: true);
        if (reach > 3.2f)
            m.Within(back - 0.15f, 0f, 0f, MathF.PI / 2f).Show(Kit.Shelf, style, fine: true).Box(0f, 0f, 0f, 1.3f, 1.9f, 0.45f, Stuff.Planks, style.Wood, fine: true);
        if (chest)
            m.Yard.Nooks.Add(new ChestSpot(m.Place(new Vector3(0f, 0f, -reach + 1f)), m.Facing));
    }

    /// <summary>Houses of gingerbread, and everything around them can be eaten, or looks like it.</summary>
    private void Sweets()
    {
        float square = Math.Clamp(_room * 0.21f, 5.4f, 9f);
        Open(Center, square);
        Style Hers() => _style.Next(ref _dice) with
        {
            Wall = Stuff.Plaster, WallTint = _dice.Next(3) == 0 ? new Vector3(0.5f, 0.27f, 0.14f) : new Vector3(0.95f, 0.58f, 0.3f), Roof = Stuff.Tiles, RoofTint = _dice.Next(3) switch { 0 => new Vector3(2f, 1.8f, 1.9f), 1 => new Vector3(1.9f, 0.7f, 1.2f), _ => new Vector3(0.7f, 1.6f, 1.3f) },
            Rock = new Vector3(1.6f, 1.35f, 1.4f), Wood = new Vector3(1.7f, 1.55f, 1.5f), Accent = Style.Hue(_dice.Between(0.8f, 1.1f), 0.7f, 1f), Framed = true, FlatRoofs = false, Vines = 0f,
        };
        _theirs = Hers;
        Style Candy() => _style with { Accent = Style.Hue(_dice.Between(0f, 1f), 0.8f, 1f) };
        // A cake as high as a house
        float cake = Math.Clamp(_room * 0.1f, 2.8f, 4.4f);
        var plate = new Plot(At(-square - cake - 1f), new Vector2(cake + 0.4f), _start);
        _plots.Add(plate);
        var m = Whole(On(plate));
        for (int i = 0; i < 3; i++)
        {
            float wide = cake * 2f * (1f - i * 0.28f), y = i * 1.5f;
            m.Drum(0f, y - (i == 0 ? 0.3f : 0f), 0f, wide, 1.2f + (i == 0 ? 0.3f : 0f), Stuff.Plaster, new Vector3(0.95f, 0.62f, 0.34f));
            m.Drum(0f, y + 1.1f, 0f, wide + 0.25f, 0.4f, Stuff.Plaster, i % 2 == 0 ? new Vector3(1.2f, 0.62f, 0.85f) : new Vector3(1.25f, 1.2f, 1.1f));
            for (int k = 0; k < 8 && i < 2; k++)
                if (k * MathF.Tau / 8f + 0.2f is var a && wide / 2f - cake * 0.13f is var r)
                    m.Show(Kit.Gumdrop, Candy(), MathF.Sin(a) * r, y + 1.5f, MathF.Cos(a) * r, size: new Vector3(0.7f));
        }
        for (int k = 0; k < 5; k++)
            if (k * MathF.Tau / 5f is var a)
                m.Show(Kit.Candle, _style, MathF.Sin(a) * cake * 0.27f, 4.5f, MathF.Cos(a) * cake * 0.27f, size: new Vector3(0.42f));
        Light(m, 0f, 6.2f, 0f, 18f);
        Prize(m, 0f, 0f, cake + 0.9f);
        _ways.Add(new Plot(plate.At + _ahead * (cake + 1f), new Vector2(1.4f, 0.8f), _start));
        Raise(_start);
        for (int i = 0; i < 2; i++)
            Stead(HouseRule.Cottage, Center, _start + (i == 0 ? 1.45f : -1.45f), square + 0.8f, Hers());
        for (int i = 0; i < 2 + (int)(_room / 8f); i++)
            Homes(1, Center, _room * 0.45f, Hers(), i % 3 == 0 ? HouseRule.House : HouseRule.Cottage);
        Floor(Center, square, Stuff.Cobbles, new Vector3(1.5f, 1.1f, 1.2f));
        var pool = On(new Plot(Center, new Vector2(2.4f), _start));
        RoundPool(pool, 2.2f, _style with { Rock = new Vector3(1.3f, 1.1f, 1f) });
        // Of chocolate
        Whole(pool).Drum(0f, -0.3f, 0f, 3.4f, 0.55f, Stuff.Plaster, new Vector3(0.13f, 0.045f, 0.018f), solid: false);
        Lamps(3.4f, lamp => Set(lamp, Kit.CandyCane, Candy(), lamp.Its.Dice.Between(0.8f, 1.2f)));
        Strew(Kit.Lollipop, (int)(_room * 0.6f), 0.2f, least: 0.9f, most: 2.4f, style: Candy);
        Strew(Kit.Gumdrop, (int)(_room * 0.6f), 0.2f, least: 0.6f, most: 2.2f, style: Candy);
        Strew(Kit.CandyCane, (int)(_room * 0.25f), 0.2f, least: 0.9f, most: 2f, style: Candy);
        _stands.Add((Center + Toward(_start - 1.7f) * square * 0.7f, _start - 0.5f));
    }

    // --- Old and large ------------------------------------------------------------------------------

    /// <summary>Steps up to the sky, with a chest on top and another one deep inside.</summary>
    private void Pyramid()
    {
        const float high = 1.4f, back = 1.85f;
        const int steps = 5;
        float half = Math.Clamp(_room * 0.4f, 9.6f, 17.5f);
        int levels = (int)((half - 2.4f) / back);
        var stone = _style.InStone;
        var plot = new Plot(At(-MathF.Max(0f, _room * 0.96f - half * 1.414f) * 0.6f), new Vector2(half), _start);
        _plots.Add(plot);
        _houses++;
        var m = Whole(On(plot));
        for (int i = 0; i < levels; i++)
        {
            float h = half - back * (i + 1), y = i * high, foot = i == 0 ? 0.6f : 0f;
            var tint = stone.Rock * (i % 2 == 0 ? 1f : 0.92f);
            if (i < 2)
            {
                // A way in from behind, which ends below the middle
                m.Fill(-h, -1.1f, y - foot, y + high, -h, h, Stuff.Carved, tint);
                m.Fill(1.1f, h, y - foot, y + high, -h, h, Stuff.Carved, tint);
                m.Fill(-1.1f, 1.1f, y - foot, y + high, 1.4f, h, Stuff.Carved, tint);
            }
            else
                m.Box(0f, y, 0f, h * 2f, high, h * 2f, Stuff.Carved, tint);
            Flight(m.Within(0f, y, 0f), 0f, 0f, h + back, steps, high / steps, back / steps, 3f, Stuff.Carved, stone.Rock * 1.05f);
            for (int s = -1; s <= 1; s += 2)
                m.Box(s * 1.75f, y - foot, h + back / 2f, 0.5f, high * 0.7f + foot, back, Stuff.Carved, tint);
        }
        float top = levels * high, last = half - back * levels;
        for (int i = 0; i < 4; i++)
            m.Box((i % 2 * 2 - 1) * (last - 0.4f), top, (i / 2 * 2 - 1) * (last - 0.4f), 0.5f, 3f, 0.5f, Stuff.Carved, stone.Rock);
        m.Box(0f, top + 3f, 0f, last * 2f, 0.4f, last * 2f, Stuff.Carved, stone.Rock);
        m.Show(Kit.Crystal, stone with { Accent = Vector3.Max(stone.Accent, new Vector3(0.3f)) }, 0f, top + 3.4f, 0f);
        _yard.Levels.Add((m.Place(new Vector3(0f, top, 0f)), last - 0.3f));
        Prize(m, 0f, top, -last + 1.1f);
        Prize(m, 0f, 0f, 0.6f, MathF.PI);
        Light(m, 0f, 1.9f, -0.8f, 6f);
        Set(m.Within(-0.75f, 0f, -0.4f), Kit.StoneLamp, stone, 0.5f);
        // Room to go in behind it
        _ways.Add(new Plot(plot.At - _ahead * (half + 0.9f), new Vector2(1.6f, 0.9f), _start));
        float front = Vector2.Dot(plot.At - Center, _ahead) + half;
        Open(At(front + 2.4f), 2.6f, 3.4f, straight: true);
        Raise(_start);
        for (int s = -1; s <= 1; s += 2)
            if (new Plot(At(front + 1.6f, s * 3.6f), new Vector2(1f), _start) is var guard && Take(guard, 0f))
                Obelisk(On(guard), stone);
        Homes(1 + (int)(_room / 13f), Center, _room * 0.6f, null, HouseRule.Cottage, HouseRule.House);
        Tents((int)(_room / 20f), _room * 0.6f);
        Square(At(front + 2.4f), 2.6f, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        for (int i = (int)(_room * 0.35f); i > 0; i--)
            switch (_dice.Next(5))
            {
                case 0: Scatter(new Vector2(0.9f), 0.9f, o => Obelisk(o, stone), 12, 0.5f); break;
                case 1: Scatter(new Vector2(1.2f), 0.9f, o => Goods.Statue(o, stone), 12, 0.5f, faces: ToMiddle); break;
                case 2: Scatter(new Vector2(0.8f), 0.7f, o => Fallen(Whole(o), stone), 12, 0.5f); break;
                default: Tree(1.4f); break;
            }
    }

    /// <summary>Two rings of stones as tall as houses, some with another one across.</summary>
    private void Henge()
    {
        var stone = _style.InStone with { Rock = _style.InStone.Rock * 0.95f };
        float wide = Math.Clamp(_room * 0.36f, 9f, 15f);
        _ways.Add(new Plot(Center, new Vector2(wide * 0.6f), _start));
        Arrive(At(wide * 0.5f), _ahead, 3.2f);
        int pairs = (int)(wide * MathF.Tau / 6.6f);
        for (int i = 0; i < pairs; i++)
        {
            float a = _start + i * MathF.Tau / pairs + MathF.PI / pairs * (pairs % 2 == 0 ? 0f : 0f), size = 1.25f;
            var gate = new Plot(Center + Toward(a) * wide, new Vector2(2.6f, 0.7f), a);
            _plots.Add(gate);
            var m = Whole(On(gate));
            bool fell = i != 0 && _dice.Next(4) == 0;
            for (int s = -1; s <= 1; s += 2)
                if (!fell || s < 0)
                    Set(m.Within(s * 1.85f, 0f, 0f, s > 0 ? MathF.PI : 0f), Kit.Menhir, stone, size);
            if (!fell)
                m.Box(0f, 4.3f, 0f, 5.6f, 0.95f, 1.2f, Stuff.Stone, stone.Rock);
            else if (m.Its.Dice.Next(2) == 0 && m.Place(new Vector3(1.8f, 0f, 1.6f)) is var lies)
            {
                m.Box(1.8f, -0.3f, 1.6f, 1.2f, 1.1f, 4.6f, Stuff.Stone, stone.Rock * 0.9f, 0.4f);
                _plots.Add(new Plot(new Vector2(lies.X, lies.Z), new Vector2(0.7f, 2.4f), a + 0.4f));
            }
        }
        _houses++;
        int inner = 7;
        for (int i = 0; i < inner; i++)
        {
            // Open toward those who arrive
            float a = _start + MathF.PI + (i - (inner - 1) / 2f) * 0.62f;
            var at = Center + Toward(a) * wide * 0.55f;
            Set(On(new Plot(at, new Vector2(0.8f), a + MathF.PI)), Kit.Menhir, stone, 0.8f + 0.13f * (3 - Math.Abs(i - 3)));
        }
        var altar = Whole(On(new Plot(Center, new Vector2(1.4f), _start)));
        altar.Box(0f, -0.4f, 0f, 2.8f, 1.2f, 1.4f, Stuff.Carved, stone.Rock * 1.05f);
        for (int s = -1; s <= 1; s += 2)
            altar.Show(Kit.Candle, stone, s * 1.1f, 0.8f, 0f, size: new Vector3(0.22f));
        Light(altar, 0f, 1.9f, 0f, 14f);
        Prize(altar, 0f, 0f, -1.5f, MathF.PI);
        // The whole ring is free of everything else.
        _plots.Add(new Plot(Center, new Vector2(wide * 0.98f), _start));
        Square(Center, wide * 0.5f, Stuff.Cobbles, stone.Rock * 0.8f);
        Pave(Stuff.Cobbles, stone.Rock * 0.8f);
        Raise(_start);
        Homes(1 + (int)(_room / 16f), Center, wide + 4f, null, HouseRule.Cottage);
        Tents((int)(_room / 20f), wide + 4f);
        Strew(Kit.Menhir, (int)(_room * 0.3f), (wide + 2f) / _room, least: 0.4f, most: 1f, gap: 0.9f, style: () => stone);
        Strew(Kit.StoneLamp, (int)(_room / 9f), (wide + 2f) / _room, style: () => stone);
        Trees((int)(_room * 0.35f));
        _stands.Add((At(wide * 0.4f, wide * 0.25f), _start));
    }

    /// <summary>What is left of something that was as long as a street.</summary>
    private void Boneyard()
    {
        float turn = _start + MathF.PI / 2f + _dice.Between(-0.25f, 0.25f), size = Math.Clamp(_room / 34f, 0.8f, 1.35f);
        var along = Toward(turn);
        var across = Toward(turn + MathF.PI / 2f);
        // Between its back and those who arrive there is room.
        int ribs = 6 + (int)(_room / 14f);
        float each = 2.7f * size, length = (ribs - 1) * each;
        var spine = Center - _ahead * _room * 0.12f;
        for (int i = 0; i < ribs; i++)
        {
            float part = size * (0.72f + 0.4f * MathF.Sin((i + 1f) / ribs * MathF.PI));
            var at = spine + along * (length / 2f - i * each) + across * MathF.Sin(i * 0.5f) * 0.8f;
            Set(On(new Plot(at, HalfOf(Kit.Ribs) * part, turn + MathF.Cos(i * 0.5f) * 0.12f)), Kit.Ribs, _style, part);
        }
        // One can walk through all of it.
        _plots.Add(new Plot(spine, new Vector2(4.5f * size, length / 2f + 1.8f * size), turn));
        _houses++;
        var middle = On(new Plot(spine - along * each * 0.5f, new Vector2(1f), turn));
        Prize(middle, 0f, 0f, 0f, MathF.PI / 2f);
        for (int i = 0; i < 10; i++)
            if (TrySet(Kit.Skull, spine + along * (length / 2f + (5.4f + i * 0.3f) * size) + across * _dice.Between(-0.8f, 0.8f), turn + _dice.Between(-0.2f, 0.2f), size * 1.15f, 0f))
                break;
        for (int i = 0; i < 6; i++)
            TrySet(Kit.Bone, spine - along * (length / 2f + 2.6f * size + i * 1.6f) + across * MathF.Sin(i * 0.9f) * 1.4f, turn, 0.75f - 0.07f * i, 0.05f);
        Arrive(spine + _ahead * 4.8f * size, _ahead, 2.8f, 0.1f);
        Raise(_start);
        Tents(1 + (int)(_room / 14f), _room * 0.4f);
        Square(At(_room * 0.24f), 4f, Stuff.Soil, new Vector3(1.1f));
        Pave(Stuff.Soil, new Vector3(1.1f));
        Scatter(new Vector2(2.2f), 0.8f, m => Fire(new Vector2(m.Its.Middle.X, m.Its.Middle.Z), 1.1f), 40, 0.2f, 0.7f);
        Strew(Kit.Bone, (int)(_room * 0.7f), 0.2f, least: 0.6f, most: 1.7f);
        Strew(Kit.Skull, 1 + (int)(_room / 12f), 0.35f, least: 0.3f, most: 0.65f, faces: ToMiddle);
        Strew(Kit.Ribs, (int)(_room / 14f), 0.5f, least: 0.35f, most: 0.6f);
        Litter((int)(_room * 0.12f), 0.3f, green: false);
        Trees((int)(_room * 0.2f));
    }

    /// <summary>Someone very large had breakfast here, and very small people moved in.</summary>
    private void Giants()
    {
        float size = Math.Clamp(_room * 0.165f, 4.4f, 6.4f);
        Open(At(_room * 0.2f), 4.4f);
        var table = new Plot(At(-_room * 0.22f), new Vector2(0.95f, 0.95f) * size, _start);
        _plots.Add(table);
        _houses++;
        var m = Whole(On(table));
        var wood = m.Show(Kit.Table, _style, size: new Vector3(size));
        wood.Box(0f, 0.72f * size, 0f, 1.5f * size, 0.066f * size, 0.82f * size, Stuff.Planks);
        for (int s = -1; s <= 1; s += 2)
        {
            wood.Box(0f, 0.37f * size, s * 0.68f * size, 1.3f * size, 0.055f * size, 0.28f * size, Stuff.Planks);
            for (int q = -1; q <= 1; q += 2)
            {
                wood.Box(s * 0.55f * size, 0f, q * 0.2f * size, 0.1f * size, 0.72f * size, 0.16f * size, Stuff.Planks);
                wood.Box(q * 0.52f * size, 0f, s * 0.68f * size, 0.08f * size, 0.37f * size, 0.24f * size, Stuff.Planks);
            }
        }
        var top = m.Within(0f, 0.785f * size, 0f);
        Set(top.Within(-0.3f * size, 0f, 0.15f * size, 0.6f), Kit.Mug, _style, size * 0.17f);
        Set(top.Within(0.05f * size, 0f, -0.05f * size, 0.3f), Kit.Book, Bright(), size * 0.14f);
        Set(top.Within(0.5f * size, 0f, -0.2f * size), Kit.Candle, _style, size * 0.13f);
        Light(top, 0.5f * size, 0.55f * size, -0.2f * size, 22f);
        Prize(m, 0f, 0f, 0f);
        // Under the table there is always a way out.
        _ways.Add(new Plot(table.At + _ahead * (size + 0.8f), new Vector2(2f, 0.8f), _start));
        Raise(_start);
        for (int i = 0; i < 30; i++)
            if (new Plot(Center + Toward(_start + _dice.Between(1.2f, 5.1f)) * _dice.Between(_room * 0.4f, _room * 0.8f), new Vector2(0.62f, 1.15f) * size * 0.8f, _start + _dice.Next(4) * MathF.PI / 2f) is var bed && Take(bed, 0.8f))
            {
                float large = size * 0.8f;
                Whole(On(bed)).Show(Kit.Bed, _style, size: new Vector3(large)).Box(0f, 0f, 0f, 1f * large, 0.5f * large, 2f * large, Stuff.Planks);
                break;
            }
        Homes(2 + (int)(_room / 9f), At(_room * 0.2f), _room * 0.35f, null, HouseRule.Cottage);
        Floor(At(_room * 0.2f), 4.4f, Stuff.Soil);
        Strew(Kit.Mug, 1 + (int)(_room / 14f), 0.25f, least: 0.9f, most: 1.7f, style: Bright);
        Strew(Kit.Book, 2 + (int)(_room / 9f), 0.25f, least: 0.7f, most: 1.7f, style: Bright);
        Strew(Kit.Candle, 2 + (int)(_room / 10f), 0.25f, least: 0.7f, most: 1.5f);
        for (int i = 2 + (int)(_room / 9f); i > 0; i--)
        {
            // Crumbs, and apples as large as a horse
            float big = _dice.Between(1.4f, 3f);
            if (i % 2 == 0)
                Scatter(new Vector2(big * 0.55f), 0.7f, o => o.Show(Kit.Pumpkin, _style with { Accent = Style.Hue(o.Its.Dice.Between(0f, 0.3f), 0.8f, 0.95f) }, size: new Vector3(big * 0.9f)).Box(0f, 0f, 0f, big * 0.85f, big * 0.5f, big * 0.7f, Stuff.Plaster), 14, 0.25f);
            else
                Scatter(new Vector2(big * 0.4f), 0.7f, o => Whole(o).Box(0f, -0.15f, 0f, big * 0.6f, big * 0.45f, big * 0.5f, Stuff.Straw, new Vector3(1.1f, 0.85f, 0.5f), o.Its.Dice.Between(0f, 1f)), 14, 0.25f);
        }
        _stands.Add((At(_room * 0.2f, 2.8f), _start));
        Litter((int)(_room * 0.25f), 0.25f);
    }

    /// <summary>A board as large as a square, and a game that nobody finished.</summary>
    private void Chess()
    {
        float cell = Math.Clamp((_room - 12f) / 4f, 2.6f, 3.7f), half = cell * 4f, size = cell / 1.75f;
        var light = _style.InStone with { Rock = new Vector3(1.75f, 1.68f, 1.5f), Accent = _style.Accent };
        var dark = _style.InStone with { Rock = Vector3.Lerp(new Vector3(0.22f, 0.2f, 0.26f), _style.Accent * 0.5f, 0.55f), Accent = _style.Accent };
        _plots.Add(new Plot(Center, new Vector2(half + 0.5f), _start));
        Arrive(At(half + 0.4f), _ahead, 3f);
        var m = Whole(On(new Plot(Center, new Vector2(half), _start)));
        for (int s = -1; s <= 1; s += 2)
        {
            m.Box(s * (half + 0.25f), -0.3f, 0f, 0.5f, 0.42f, half * 2f + 1f, Stuff.Carved, _style.InStone.Rock);
            m.Box(0f, -0.3f, s * (half + 0.25f), half * 2f, 0.42f, 0.5f, Stuff.Carved, _style.InStone.Rock);
        }
        for (int x = 0; x < 8; x++)
            for (int z = 0; z < 8; z++)
                m.Box((x - 3.5f) * cell, -0.3f, (z - 3.5f) * cell, cell, 0.36f, cell, Stuff.Plaster, (x + z) % 2 == 0 ? new Vector3(1.05f, 1.02f, 0.94f) : Vector3.Lerp(new Vector3(0.2f, 0.18f, 0.22f), _style.Accent * 0.6f, 0.6f), solid: false);
        // Everyone starts where they belong, and then some moved and some are gone.
        var taken = new HashSet<(int X, int Z)> { (3, 3), (4, 3), (3, 4) };
        Kit[] officers = [Kit.Rook, Kit.Knight, Kit.Bishop, Kit.Queen, Kit.King, Kit.Bishop, Kit.Knight, Kit.Rook];
        for (int side = 0; side < 2; side++)
            for (int i = 0; i < 16; i++)
            {
                var kit = i < 8 ? officers[i] : Kit.Pawn;
                if (kit != Kit.King && _dice.Next(4) == 0)
                    continue;
                int x = i % 8, step = i < 8 ? _dice.Next(4) == 0 ? _dice.Next(6) : 0 : 1 + _dice.Next(3), z = side == 0 ? step : 7 - step;
                if (kit != Kit.Pawn && step > 0)
                    x = _dice.Next(8);
                if (!taken.Add((x, z)))
                    continue;
                Set(m.Within((x - 3.5f) * cell, 0.06f, (z - 3.5f) * cell, side * MathF.PI), kit, side == 0 ? dark : light, size);
            }
        _houses++;
        Prize(m, -0.5f * cell, 0.06f, -0.5f * cell);
        _squares.Add((m.Its.Middle is var at ? new Vector2(at.X, at.Z) : Center, cell));
        Raise(_start);
        Homes(1 + (int)((_room - 20f) / 9f), Center, half + 3f, null, HouseRule.Study with { Floors = (1, 2) }, HouseRule.Cottage, HouseRule.Tavern);
        Tents((int)(_room / 24f), half + 3f);
        // Those who are out of the game
        for (int i = 3 + (int)(_room / 8f); i > 0; i--)
        {
            var kit = _dice.Next(3) == 0 ? officers[_dice.Next(8)] : Kit.Pawn;
            Strew(kit, 1, (half + 1f) / _room, least: size * 0.8f, most: size * 0.8f, style: () => _dice.Next(2) == 0 ? light : dark);
        }
        Pave(Stuff.Cobbles, _style.InStone.Rock);
        for (int i = (int)(_room * 0.3f); i > 0; i--)
            if (i % 2 == 0)
                Scatter(new Vector2(0.55f), 0.7f, o => Bush(o, _style), 10, half / _room);
            else
                Tree(1.4f);
    }

    /// <summary>What a child left lying about, if children were as large as houses.</summary>
    private void Toys()
    {
        float square = Math.Clamp(_room * 0.2f, 5.4f, 8.5f);
        Open(Center, square);
        // A castle of blocks, with towers that someone was proud of
        const float block = 1.5f;
        var castle = new Plot(At(-square - 5.6f), new Vector2(5.1f, 4.6f), _start);
        _plots.Add(castle);
        _houses++;
        var m = Whole(On(castle));
        void Stack(float x, float z, int high)
        {
            for (int i = 0; i < high; i++)
                Set(m.Within(x, i * block * 0.96f, z, _dice.Between(-0.12f, 0.12f)), Kit.Block, Bright(), block);
        }
        for (int i = -3; i <= 3; i++)
            for (int k = -2; k <= 2; k++)
                if ((Math.Abs(i) == 3 || Math.Abs(k) == 2) && !(k == 2 && Math.Abs(i) < 1))
                    Stack(i * block, k * block, Math.Abs(i) == 3 && Math.Abs(k) == 2 ? 3 + _dice.Next(4) : 1 + _dice.Next(2));
        m.Box(0f, block * 2f, 2f * block, block * 3f, 0.5f, block * 0.9f, Stuff.Planks, Style.Hue(_dice.Between(0f, 1f), 0.8f, 1f));
        for (int s = -1; s <= 1; s += 2)
            Stack(s * block, 2f * block, 2);
        Prize(m, 0f, 0f, -block * 0.8f);
        Raise(_start);
        _theirs = () => _style.Next(ref _dice) with { WallTint = Style.Hue(_dice.Between(0f, 1f), 0.6f, 1.15f), Wall = Stuff.Plaster, RoofTint = Style.Hue(_dice.Between(0f, 1f), 0.8f, 1.7f), Roof = Stuff.Tiles, Framed = false };
        for (int i = 0; i < 2 + (int)(_room / 13f); i++)
            Homes(1, Center, _room * 0.45f, _theirs(), HouseRule.Cottage);
        Floor(Center, square, Stuff.Canvas, Style.Hue(_dice.Between(0f, 1f), 0.45f, 1f));
        // Not on the steps to the castle, which are long on a slope
        if (new Plot(Center, new Vector2(1.8f), _start + _dice.Between(-0.6f, 0.6f)) is var duck && !Meets(duck, _doors, 0.6f))
            Set(On(duck), Kit.Duck, _style, 2.3f);
        Strew(Kit.Duck, 1 + (int)(_room / 14f), 0.25f, least: 1f, most: 3f, style: Bright);
        Strew(Kit.Ball, 3 + (int)(_room / 6f), 0.25f, least: 0.8f, most: 4f, style: Bright);
        for (int i = 3 + (int)(_room / 5f); i > 0; i--)
        {
            float size = _dice.Between(0.9f, 2.2f);
            int high = 1 + _dice.Next(4);
            Scatter(HalfOf(Kit.Block) * size * 1.15f, 0.7f, o =>
            {
                for (int k = 0; k < high; k++)
                    Set(o.Within(0f, k * size * 0.96f, 0f, o.Its.Dice.Between(-0.25f, 0.25f)), Kit.Block, Bright(), size);
            }, 14, 0.25f);
        }
        Strew(Kit.Carousel, 1, 0.4f, 0.9f, 0.7f, 0.7f, style: Bright);
        Strew(Kit.Pawn, (int)(_room / 9f), 0.25f, least: 0.7f, most: 1.3f, style: () => _style with { Rock = Style.Hue(_dice.Between(0f, 1f), 0.8f, 1.3f) });
        _stands.Add((Center + Toward(_start + 1.7f) * square * 0.75f, _start));
        for (int i = (int)(_room * 0.2f); i > 0; i--)
            Garden();
    }

    /// <summary>A ship that didn't stay in the air, and all that fell out of it.</summary>
    private void Wreck()
    {
        float size = Math.Clamp(_room / 26f, 1f, 1.7f), turn = _start + MathF.PI + _dice.Between(-0.5f, 0.5f);
        var half = new Vector2(2.7f, 5.4f) * size;
        var hull = new Plot(At(-_room * 0.25f), half, turn);
        _plots.Add(hull);
        _houses++;
        // It broke at the back, so whatever it lies on has its steps there.
        var m = Whole(On(hull with { Yaw = turn + MathF.PI })).Within(0f, 0f, 0f, MathF.PI);
        var of = m.Show(Kit.Hull, _style, z: -0.7f * size, size: new Vector3(size));
        for (int i = 0; i < 6; i++)
        {
            float z = -3.9f + i * 1.5f, t = (z + 4f) / 9f, w = 2.3f * (1f - MathF.Pow(MathF.Max(0f, t - 0.35f), 2f) * 2.2f) * 0.9f;
            for (int s = -1; s <= 1; s += 2)
                of.Box(s * w * size, -0.3f, z * size, 0.5f * size, 3.4f * size, 1.52f * size, Stuff.Planks);
        }
        of.Box(0f, -0.3f, 4.2f * size, 2.6f * size, 4f * size, 1.4f * size, Stuff.Planks);
        // Whoever comes in from where it broke finds what it carried.
        Prize(m, 0f, 0f, 0.6f * size, MathF.PI);
        Light(m, 0f, 1.8f, 0f, 8f);
        var behind = hull.At - Toward(turn) * (half.Y + 1.6f);
        _ways.Add(new Plot(behind, new Vector2(2f, 1.6f), turn));
        Arrive(behind - Toward(turn) * 1f, _ahead, 2.6f, 0.08f);
        _squares.Add((Vector2.Lerp(behind, _landing, 0.35f), 4f));
        _ways.Add(new Plot(_squares[0].At, new Vector2(3.6f), _start));
        Raise(_start);
        for (int i = 0; i < 20; i++)
            if (TrySet(Kit.Mast, Center + Toward(_start + _dice.Between(0.6f, 5.6f)) * _room * _dice.Between(0.3f, 0.8f), _dice.Between(0f, MathF.Tau), size, 0.6f))
                break;
        Tents(1 + (int)(_room / 12f), _room * 0.4f);
        Homes((int)(_room / 24f), Center, _room * 0.5f, null, HouseRule.Cottage);
        Pave(Stuff.Soil, new Vector3(1.15f));
        Fire(_squares[0].At, 1.2f);
        for (int i = (int)(_room * 0.6f); i > 0; i--)
            switch (_dice.Next(5))
            {
                case 0: Scatter(new Vector2(1f, 0.6f), 0.5f, o => Goods.Crates(o, _style, false), 12, 0.15f); break;
                case 1: Scatter(new Vector2(0.5f), 0.5f, o => Goods.Barrel(o, 0f, 0f, _style), 12, 0.15f); break;
                case 2: Scatter(new Vector2(1.3f, 0.5f), 0.4f, o => Whole(o).Box(0f, 0f, 0f, 2.4f, 0.1f, 0.4f, Stuff.Planks, _style.Wood, 0.2f, solid: false), 12, 0.15f); break;
                case 3: Scatter(new Vector2(0.9f, 0.4f), 0.4f, o => Whole(o).Slope(new Vector3(0f, 0.5f, 0f), 0.35f, 0.1f, 1.8f, 0.7f, Stuff.Planks, _style.Wood * 0.85f), 12, 0.15f); break;
                default: Tree(1.3f); break;
            }
        Strew(Kit.Skiff, 1, 0.4f, style: Bright);
        _stands.Add((_squares[0].At + _aside * 2.8f, _start));
    }

    /// <summary>Catapults, a broken tower, and blades that nobody came back for.</summary>
    private void Battlefield()
    {
        var stone = _style.InStone;
        float square = Math.Clamp(_room * 0.17f, 4.4f, 7f);
        Open(Center, square);
        var fort = new Plot(At(-square - 5f), new Vector2(4.3f), _start);
        _plots.Add(fort);
        _houses++;
        _ways.Add(new Plot(fort.At + _ahead * 5.1f, new Vector2(0.95f, 0.8f), _start));
        Tower.Build(On(fort, 0.55f), 8, 3.9f, 3, [new(0, 0)], stone, stairs: false, pointed: false, chest: true);
        // Whoever fell defending it did it for this.
        Prize(On(new Plot(Center - _ahead * square * 0.55f, new Vector2(0.6f), _start)), 0f, 0f, 0f);
        Raise(_start);
        Homes(1 + (int)(_room / 18f), Center, _room * 0.45f, stone, HouseRule.Barracks);
        Tents(1 + (int)(_room / 13f), _room * 0.4f);
        Floor(Center, square, Stuff.Soil, new Vector3(0.95f, 0.85f, 0.8f));
        var foe = _style with { Accent = Vector3.One - _style.Accent * 0.8f };
        // Two sides, on both sides of the road
        Style Side(Vector2 at) => Vector2.Dot(at - Center, _aside) > 0f ? _style : foe;
        for (int i = 2 + (int)(_room / 9f); i > 0; i--)
            Scatter(HalfOf(Kit.Catapult), 0.9f, m => Set(m, Kit.Catapult, Side(new Vector2(m.Its.Middle.X, m.Its.Middle.Z))), 20, 0.4f, faces: ToMiddle);
        for (int i = (int)(_room * 0.5f); i > 0; i--)
            Scatter(new Vector2(1.6f, 0.7f), 0.7f, m => Goods.Barricade(m, _style), 10, 0.25f, faces: ToMiddle);
        for (int i = (int)(_room * 1.1f); i > 0; i--)
            Scatter(HalfOf(Kit.Swords), 0.2f, m => Set(m, Kit.Swords, Side(new Vector2(m.Its.Middle.X, m.Its.Middle.Z))), 10, 0.15f);
        for (int i = (int)(_room * 0.3f); i > 0; i--)
            Scatter(new Vector2(0.5f), 0.6f, m => Goods.Pole(m, Side(new Vector2(m.Its.Middle.X, m.Its.Middle.Z))), 10, 0.25f, faces: ToMiddle);
        Strew(Kit.Tombstone, (int)(_room * 0.5f), 0.5f, faces: _ => _start, style: () => stone);
        for (int i = 2 + (int)(_room / 14f); i > 0; i--)
            Scatter(new Vector2(1.6f), 0.8f, m => Fire(new Vector2(m.Its.Middle.X, m.Its.Middle.Z), m.Its.Dice.Between(0.8f, 1.5f)), 20, 0.3f);
        Strew(Kit.Bone, (int)(_room / 6f), 0.3f, least: 0.4f, most: 0.6f);
        Trees((int)(_room * 0.15f));
    }

    /// <summary>Books under the open sky, in rows that one can get lost between.</summary>
    private void Archive()
    {
        var stone = _style.InStone;
        float square = Math.Clamp(_room * 0.17f, 4.8f, 8f);
        var court = At(-_room * 0.1f);
        Open(court, square, 4f, straight: true);
        for (int i = 0; i < 3 && _houses == 0; i++)
            Stead(_room > 32f && i == 0 ? HouseRule.Library : HouseRule.Library with { Wide = (8f, 10f), Deep = (6.5f, 7.5f), Floors = (2, 2) }, court, _start + MathF.PI, square + 0.8f, stone);
        // The rows stand across the way in, on both sides of it.
        int treasure = 0;
        for (float along = -_room; along < _room; along += 3.7f)
            for (int s = -1; s <= 1; s += 2)
            {
                float first = _dice.Between(3.6f, 4.4f);
                int gap = 2 + _dice.Next(3);
                for (int i = 0; first + i * 2.56f < _room; i++)
                    if (i % (gap + 1) != gap && _dice.Next(14) != 0)
                        TrySet(Kit.Bookcase, At(along, s * (first + i * 2.56f)), _start + (_dice.Next(2) * MathF.PI), gap: 0f, style: Bright());
                    else if (treasure < 2 && Take(new Plot(At(along, s * (first + i * 2.56f)), new Vector2(0.9f, 0.5f), _start), 0f))
                    {
                        // Where a case is missing someone put something else.
                        treasure++;
                        Prize(On(new Plot(At(along, s * (first + i * 2.56f)), new Vector2(0.9f, 0.5f), _start)), 0f, 0f, 0f);
                    }
            }
        Raise(_start);
        Homes(1 + (int)(_room / 16f), court, _room * 0.4f, stone, HouseRule.Study, HouseRule.House);
        Square(court, square, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        Whole(On(new Plot(court, new Vector2(1.5f), _start))).Show(Kit.Globe, stone, size: new Vector3(1.6f)).Drum(0f, 0f, 0f, 2f, 2f, Stuff.Carved, stone.Rock);
        Strew(Kit.Book, 2 + (int)(_room / 12f), 0.2f, least: 0.4f, most: 1f, gap: 0.8f, style: Bright);
        for (int i = 2 + (int)(_room / 9f); i > 0; i--)
            Scatter(new Vector2(1.1f, 1.1f), 0.8f, m => { m.Show(Kit.Table, _style).Box(0f, 0f, 0f, 1.5f, 0.8f, 0.8f, Stuff.Planks, _style.Wood); Work(m, 0f, 1.4f); }, 24, 0.15f);
        Lamps(7f, lamp => Goods.Lamp(lamp, _style));
        _stands.Add((court + (_aside + _ahead) * square * 0.5f, _start + 0.8f));
        Litter((int)(_room * 0.15f), 0.3f);
        Trees((int)(_room * 0.2f));
    }

    /// <summary>Nests that something could come back to at any time.</summary>
    private void Nests()
    {
        float size = Math.Clamp(_room / 26f, 1f, 1.7f);
        void Brood(Mason m, float large)
        {
            Set(m, Kit.Nest, _style, large);
            int eggs = 2 + m.Its.Dice.Next(4);
            for (int i = 0; i < eggs; i++)
                if (i * MathF.Tau / eggs + 0.4f is var a)
                    m.Show(Kit.Egg, _style, MathF.Sin(a) * 0.62f * large, 0.25f * large, MathF.Cos(a) * 0.62f * large, a, new Vector3(large * m.Its.Dice.Between(0.75f, 1f)), roll: m.Its.Dice.Between(-0.25f, 0.25f)).Box(MathF.Sin(a) * 0.62f * large, 0.25f * large, MathF.Cos(a) * 0.62f * large, 0.8f * large, 1.2f * large, 0.8f * large, Stuff.Plaster);
            _houses++;
        }
        var main = new Plot(At(-_room * 0.16f), new Vector2(2.7f * size * 1.3f), _start);
        _plots.Add(main);
        var first = Whole(On(main));
        Brood(first, size * 1.3f);
        Prize(first, 0f, 0f, 2.7f * size * 1.3f + 0.9f);
        var before = main.At + _ahead * (main.Half.Y + 2.4f);
        _ways.Add(new Plot(before, new Vector2(2.6f), _start));
        _squares.Add((before, 3f));
        Arrive(before + _ahead * 2f, _ahead, 2.2f, 0.12f);
        Raise(_start);
        for (int i = 2 + (int)(_room / 9f); i > 0; i--)
        {
            float large = size * _dice.Between(0.6f, 1f);
            Scatter(HalfOf(Kit.Nest) * large, 1f, m => Brood(m, large), 30, 0.3f);
        }
        if (_dice.Next(2) == 0)
            Homes(1, Center, _room * 0.5f, null, HouseRule.Cottage);
        Strew(Kit.Menhir, (int)(_room * 0.3f), 0.3f, least: 0.4f, most: 1.5f, gap: 0.8f);
        Strew(Kit.Egg, (int)(_room / 8f), 0.2f, least: 0.7f, most: 1.2f);
        Strew(Kit.Bone, (int)(_room / 7f), 0.2f, least: 0.4f, most: 0.9f);
        Trees((int)(_room * 0.5f), 1.2f);
    }

    /// <summary>A stair around a pillar that leads to nothing but the view, and a chest.</summary>
    private void Spiral()
    {
        const int round = 20, flat = 9;
        const float rise = 0.26f;
        var stone = _style.InStone;
        float size = 4.4f;
        int steps = (int)(round * _dice.Between(1.6f, _far ? 4.2f : 2.6f));
        var plot = new Plot(At(-_room * 0.18f), new Vector2(size + 0.6f), _start);
        _plots.Add(plot);
        _houses++;
        var m = Whole(On(plot));
        float top = steps * rise;
        m.Drum(0f, -0.6f, 0f, 3.6f, top + 0.6f, Stuff.Carved, stone.Rock);
        for (int i = 1; i <= steps + flat; i++)
        {
            // The first one is before those who arrive.
            float a = i * MathF.Tau / round, y = Math.Min(i, steps) * rise;
            m.Within(MathF.Sin(a) * 2.95f, 0f, MathF.Cos(a) * 2.95f, a).Box(0f, i < 3 ? -0.3f : y - 0.34f, 0f, 1.42f, i < 3 ? y + 0.3f : 0.34f, 2.7f, Stuff.Carved, stone.Rock * (i % 2 == 0 ? 1.04f : 0.92f));
        }
        for (int i = 6; i < steps; i += 10)
            if (i * MathF.Tau / round is var a)
                m.Within(MathF.Sin(a) * 1.62f, i * rise + 2.2f, MathF.Cos(a) * 1.62f, a).Show(Kit.Lamp, _style, y: -2.4f, size: new Vector3(0.6f), fine: true);
        _yard.Levels.Add((m.Place(new Vector3(0f, top, 0f)), 1.4f));
        Prize(m, 0f, top, 0f, (steps + flat) * MathF.Tau / round + MathF.PI);
        m.Show(Kit.Flag, stone, 0f, top, -1f);
        Light(m, 0f, top + 1.4f, 0f, 20f);
        float turn = MathF.Tau / round;
        var before = plot.At + Toward(_start + turn) * (size + 2.4f);
        Open(before, 3f, 2.8f);
        Raise(_start);
        Homes(1 + (int)(_room / 18f), Center, _room * 0.45f, null, HouseRule.Cottage);
        Square(before, 3f, Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.95f);
        // Others that lead even less far
        for (int i = 2 + (int)(_room / 11f); i > 0; i--)
        {
            int many = 4 + _dice.Next(12);
            Scatter(new Vector2(1.2f, many * 0.19f + 0.3f), 1f, o =>
            {
                for (int k = 0; k < many; k++)
                    o.Box(0f, k < many - 3 ? -0.3f : k * rise - 0.5f, (many / 2f - k) * 0.38f, 1.9f, k < many - 3 ? (k + 1) * rise + 0.3f : rise + 0.5f, 0.38f, Stuff.Carved, stone.Rock * (k % 2 == 0 ? 1f : 0.92f));
            }, 30, 0.35f);
        }
        for (int i = (int)(_room * 0.4f); i > 0; i--)
            switch (_dice.Next(4))
            {
                case 0: Scatter(new Vector2(0.8f), 0.7f, o => Fallen(Whole(o), stone), 12, 0.3f); break;
                case 1: Scatter(new Vector2(4.5f, 0.7f), 0.9f, o => Arcade(o, stone), 8, 0.4f); break;
                case 2: Garden(); break;
                default: Tree(1.4f); break;
            }
    }

    // --- Animals and crafts ----------------------------------------------------------------------

    /// <summary>Wide pens with whatever lives on the island, and people who keep it.</summary>
    private void Ranch()
    {
        float square = Math.Clamp(_room * 0.18f, 5f, 8.5f);
        Open(Center, square);
        Stead(HouseRule.House, Center, _start + MathF.PI, square + 0.8f);
        Stead(HouseRule.Barn, Center, _start + MathF.PI / 2f, square + 0.8f);
        for (int i = 0; i < 3 + (int)(_room / 11f); i++)
        {
            var half = i < 2 ? new Vector2(Math.Clamp(_room * 0.2f, 5.4f, 9f), Math.Clamp(_room * 0.16f, 4.4f, 7f)) : new Vector2(4.4f, 3.6f);
            Scatter(half, 1.2f, m =>
            {
                Goods.Pen(Whole(m), half.X * 2f, half.Y * 2f, _style);
                m.Box(half.X * 0.5f, 0f, -half.Y * 0.65f, 2f, 0.4f, 0.6f, Stuff.Planks, _style.Wood);
                Goods.Haystack(m.Within(-half.X * 0.6f, 0f, -half.Y * 0.5f));
                _pens.Add((new Vector2(m.Its.Middle.X, m.Its.Middle.Z), MathF.Min(half.X, half.Y) - 1.3f));
                Work(m, 0f, half.Y + 1f);
            }, 80, 0.25f, faces: ToMiddle);
        }
        Raise(_start);
        Stead(HouseRule.Barn, Center, _start - MathF.PI / 2f, square + 0.8f);
        Homes((int)(_room / 15f), Center, _room * 0.45f, null, HouseRule.Cottage, HouseRule.Barn);
        if (_dice.Next(2) == 0)
            Scatter(new Vector2(5.2f), 1.5f, m => Tower.Mill(m, _style), 40, 0.4f, faces: at => AngleOf(at - Center));
        Floor(Center, square, Stuff.Soil);
        Goods.Well(On(new Plot(Center + Toward(_start + 2.4f) * square * 0.42f, new Vector2(1.2f), _start)), _style);
        Prize(On(new Plot(Center + Toward(_start - 2.3f) * square * 0.7f, new Vector2(0.6f), _start - 2.3f + MathF.PI)), 0f, 0f, 0f);
        for (int i = (int)(_room * 0.3f); i > 0; i--)
            if (i % 3 == 0)
                Scatter(new Vector2(1f, 2.7f), 0.7f, m => Goods.Cart(m, _style), 12, 0.2f);
            else
                Scatter(new Vector2(1.4f), 0.7f, m => { Goods.Haystack(m); Work(m, 0f, 1.9f); }, 12, 0.2f);
        Litter((int)(_room * 0.3f), 0.2f);
        _stands.Add((Center + Toward(_start + 1f) * square * 0.6f, _start));
    }

    /// <summary>Something bubbles everywhere.</summary>
    private void Alchemy()
    {
        var stone = _style.InStone;
        float square = Math.Clamp(_room * 0.21f, 5.4f, 9f);
        Style Brew() => _style with { Accent = Style.Hue(_dice.Between(0f, 1f), 0.85f, 1.3f) };
        Open(Center, square);
        Stead(HouseRule.Study, Center, _start + MathF.PI, square + 0.8f, stone);
        for (int s = -1; s <= 1; s += 2)
            Stead(HouseRule.Study with { Floors = (1, 2) }, Center, _start + s * MathF.PI / 2f, square + 0.8f, stone);
        for (int i = 1 + (int)(_room / 20f); i > 0; i--)
            Scatter(new Vector2(3.9f), 1.3f, m => Tower.Build(m, 8, 3.5f, 3 + _dice.Next(3), [new(0, 0)], stone, stairs: true, pointed: true, chest: true), 60, 0.45f, faces: ToMiddle);
        Raise(_start);
        Homes((int)(_room / 15f), Center, _room * 0.5f, null, HouseRule.Cottage, HouseRule.Storehouse);
        Floor(Center, square, Stuff.Cobbles);
        var large = Set(On(new Plot(Center, new Vector2(2f), _start)), Kit.Cauldron, Brew(), 1.7f);
        Light(large, 0f, 1f, 0f, 16f);
        for (int s = -1; s <= 1; s += 2)
            Work(large, s * 2.6f, 0f);
        for (int i = 0; i < 4; i++)
        {
            float a = _start + MathF.PI / 4f + i * MathF.PI / 2f;
            Set(On(new Plot(Center + Toward(a) * (square - 0.6f), new Vector2(1f), a)), Kit.Flask, Brew(), 1.05f);
        }
        Prize(On(new Plot(Center + Toward(_start + 2.7f) * square * 0.72f, new Vector2(0.6f), _start + 2.7f + MathF.PI)), 0f, 0f, 0f);
        for (int i = 2 + (int)(_room / 8f); i > 0; i--)
            Scatter(HalfOf(Kit.Cauldron), 0.9f, m => { Set(m, Kit.Cauldron, Brew()); Light(m, 0f, 0.8f, 0f, 9f); Work(m, 0f, 1.7f); }, 24, 0.25f);
        Strew(Kit.Flask, 2 + (int)(_room / 6f), 0.25f, least: 0.4f, most: 1.6f, style: Brew);
        Strew(Kit.Toadstool, (int)(_room / 5f), 0.3f, least: 0.4f, most: 1.2f, style: Brew);
        for (int i = (int)(_room * 0.4f); i > 0; i--)
            Garden();
        _stands.Add((Center + Toward(_start - 1.6f) * square * 0.62f, _start));
        Litter((int)(_room * 0.2f), 0.3f);
    }

    /// <summary>A tower with a clock on each side, and wheels of brass that were meant for something.</summary>
    private void Clockwork()
    {
        var stone = _style.InStone;
        float square = Math.Clamp(_room * 0.21f, 5.4f, 9f);
        Open(Center, square);
        const float reach = 3.7f;
        int floors = 4 + _dice.Next(_far ? 4 : 2);
        var tower = new Plot(At(-square - reach - 1.4f), new Vector2(reach + 0.5f), _start);
        _plots.Add(tower);
        _ways.Add(new Plot(tower.At + _ahead * (reach + 1.1f), new Vector2(0.95f, 0.65f), _start));
        _houses++;
        var m = Whole(On(tower));
        Tower.Build(m, 8, reach, floors, [new(0, 0)], stone, stairs: true, pointed: true, chest: true);
        float up = House.Sill + floors * House.Storey - 1.7f;
        for (int i = 0; i < 4; i++)
            if (i * MathF.PI / 2f is var a)
                m.Within(MathF.Sin(a) * (reach + 0.04f), up, MathF.Cos(a) * (reach + 0.04f), a).Show(Kit.Clock, stone, size: new Vector3(1.1f));
        for (int s = -1; s <= 1; s += 2)
            if (new Plot(tower.At + _aside * s * (reach + 2.6f), new Vector2(2f, 0.6f), _start) is var beside && Take(beside, 0f))
            {
                // Two that turn each other
                var on = Set(On(beside), Kit.Gear, _style, 1.25f);
                on.Show(Kit.Gear, _style, 0.4f, 3.5f, -0.05f, size: new Vector3(0.75f)).Box(0.4f, 3.75f, 0f, 1.8f, 2f, 0.3f, Stuff.Iron);
            }
        Raise(_start);
        Stead(HouseRule.Smithy, Center, _start + MathF.PI / 2f, square + 0.8f, stone);
        Stead(HouseRule.Study, Center, _start - MathF.PI / 2f, square + 0.8f, stone);
        Homes(1 + (int)(_room / 12f), Center, _room * 0.5f, stone, HouseRule.Storehouse, HouseRule.House, HouseRule.Smithy);
        Floor(Center, square, Stuff.Cobbles);
        if (!_crafted)
            On(new Plot(Center, default, _start + MathF.PI / 8f), 0f).Drum(0f, -0.3f, 0f, square * 1.3f, 0.37f, Stuff.Carved, new Vector3(1.3f, 1f, 0.45f), solid: false);
        // The square is a clock, too. It is right twice a day.
        var face = Whole(On(new Plot(Center, new Vector2(1f), _start)));
        for (int i = 0; i < 12; i++)
            if (i * MathF.Tau / 12f is var a)
                face.Box(MathF.Sin(a) * square * 0.54f, -0.3f, MathF.Cos(a) * square * 0.54f, 0.25f, 0.4f, i % 3 == 0 ? 1.3f : 0.8f, Stuff.Iron, new Vector3(0.6f), a, solid: false);
        face.Box(0f, 0f, 0f, 0.7f, 0.12f, 0.7f, Stuff.Iron, solid: false);
        Whole(face.Within(0f, 0f, 0f, 0.7f)).Box(0f, -0.3f, square * 0.2f, 0.24f, 0.41f, square * 0.4f, Stuff.Iron, solid: false);
        Whole(face.Within(0f, 0f, 0f, -1.9f)).Box(0f, -0.3f, square * 0.15f, 0.34f, 0.42f, square * 0.3f, Stuff.Iron, solid: false);
        Prize(On(new Plot(Center + Toward(_start + 2.5f) * square * 0.78f, new Vector2(0.6f), _start + 2.5f + MathF.PI)), 0f, 0f, 0f);
        for (int i = 3 + (int)(_room / 5f); i > 0; i--)
        {
            float size = _dice.Between(0.5f, 1.7f);
            Scatter(HalfOf(Kit.Gear) * size, 0.8f, o => { Set(o, Kit.Gear, _style, size); Work(o, 0f, 1.2f); }, 16, 0.25f);
        }
        Lamps(6f, lamp => Goods.Lamp(lamp, _style));
        _stands.Add((Center + Toward(_start - 1.5f) * square * 0.75f, _start));
        Litter((int)(_room * 0.3f), 0.3f);
    }

    /// <summary>A village on the day when everyone in it turned to stone.</summary>
    private void Petrified()
    {
        var stone = _style.InStone;
        float square = Math.Clamp(_room * 0.24f, 6f, 10f);
        Open(Center, square);
        Stead(HouseRule.Chapel, Center, _start + MathF.PI, square + 0.8f);
        for (int s = -1; s <= 1; s += 2)
            Stead(s < 0 ? HouseRule.Tavern : HouseRule.House, Center, _start + s * MathF.PI / 2f, square + 0.8f);
        Raise(_start);
        Homes(2 + (int)(_room / 9f), Center, _room * 0.45f, null, HouseRule.House, HouseRule.Cottage);
        Floor(Center, square, Stuff.Cobbles);
        // What they all look at
        var middle = On(new Plot(Center, new Vector2(1.6f), _start));
        Goods.Statue(Whole(middle), stone with { Accent = new Vector3(0.2f, 0.9f, 0.4f) });
        Prize(middle, 0f, 0f, 1.8f);
        var grey = stone with { Rock = Vector3.Lerp(stone.Rock, new Vector3(0.95f), 0.5f) };
        for (int i = 0; i < 9; i++)
        {
            float a = _start + (i + 0.5f) * MathF.Tau / 9f, far = square * _dice.Between(0.5f, 0.9f);
            var plot = new Plot(Center + Toward(a) * far, new Vector2(0.5f), a + MathF.PI + _dice.Between(-0.6f, 0.6f));
            Set(On(plot), Kit.Figure, grey, _dice.Between(0.92f, 1.06f));
        }
        for (int i = 0; i < 2; i++)
            if (_start + (i == 0 ? 0.75f : -0.75f) is var a && new Plot(Center + Toward(a) * (square + 1.4f), new Vector2(1.7f, 1.4f), a + MathF.PI) is var stall && Take(stall, 0f))
                Goods.Stall(On(stall), _style);
        Strew(Kit.Figure, (int)(_room * 1.1f), 0.2f, least: 0.6f, most: 1.05f, gap: 0.6f, faces: at => ToMiddle(at) + _dice.Between(-0.9f, 0.9f), style: () => grey);
        Litter((int)(_room * 0.5f), 0.25f);
    }

    /// <summary>Stone that was cut away in steps, and what they made of it.</summary>
    private void Quarry()
    {
        var stone = _style.InStone;
        float square = Math.Clamp(_room * 0.2f, 5.4f, 9f);
        Open(Center, square);
        int levels = _room > 38f ? 4 : 3;
        const float high = 1.5f, deep = 2.6f;
        const int steps = 5;
        float wide = Math.Clamp(_room * 0.4f, 9.5f, 18f);
        var plot = new Plot(At(-square - levels * deep / 2f - 1.4f), new Vector2(wide, levels * deep / 2f + 0.5f), _start);
        while (plot.Reach(Center) > _room - 0.5f)
            plot = plot with { Half = plot.Half - new Vector2(0.5f, 0f) };
        wide = plot.Half.X;
        _plots.Add(plot);
        _houses++;
        var m = Whole(On(plot));
        float front = levels * deep / 2f;
        for (int k = 0; k < levels; k++)
        {
            float y = k * high, z = front - k * deep;
            // From here to the back, with a stair in it, and here and there a block that is missing
            m.Fill(-wide, wide, y - (k == 0 ? 0.6f : 0f), y + high, -front, z - deep * 0.72f, Stuff.Carved, stone.Rock * (1f - 0.05f * k));
            for (int s = -1; s <= 1; s += 2)
                for (float x = 1.3f; x < wide - 0.4f; x += 2.2f)
                    if (_dice.Next(4) != 0)
                    {
                        float w = MathF.Min(2.2f, wide - x), tall = _dice.Next(5) == 0 ? high * 0.5f : high;
                        m.Box(s * (x + w / 2f), y - (k == 0 ? 0.4f : 0f), z - deep * 0.36f, w - 0.06f, tall + (k == 0 ? 0.4f : 0f), deep * 0.72f, Stuff.Carved, stone.Rock * _dice.Between(0.88f, 1.08f));
                    }
            Flight(m.Within(0f, y, 0f), 0f, 0f, z, steps, high / steps, deep * 0.72f / steps, 2.2f, Stuff.Carved, stone.Rock);
        }
        float top = levels * high;
        _yard.Levels.Add((m.Place(new Vector3(0f, top, -front + 0.4f)), 0.6f));
        Prize(m, -2.4f, top, -front + 0.45f);
        for (int s = -1; s <= 1; s += 2)
            if (wide > 11f)
                m.Within(s * wide * 0.6f, top, -front + 0.4f).Show(Kit.Blocks, stone, size: new Vector3(0.7f)).Box(0f, 0f, 0f, 1.2f, 0.53f, 0.75f, Stuff.Carved);
        for (int s = -1; s <= 1; s += 2)
            if (TrySet(Kit.Crane, Center + Toward(_start + MathF.PI + s * 1.15f) * (square + 3.6f), _start + s * 0.4f, gap: 0.1f))
                break;
        Raise(_start);
        Stead(HouseRule.Smithy, Center, _start + MathF.PI / 2f, square + 0.8f);
        Stead(HouseRule.Storehouse, Center, _start - MathF.PI / 2f, square + 0.8f);
        Homes(1 + (int)(_room / 15f), Center, _room * 0.5f, null, HouseRule.Cottage, HouseRule.Barracks);
        Floor(Center, square, Stuff.Soil, stone.Rock);
        // What they were making last
        var half = Whole(On(new Plot(Center + Toward(_start + 2.2f) * square * 0.45f, new Vector2(1.5f), _start)));
        Goods.Statue(half, stone);
        Work(half, 1.7f, 0f);
        Work(half, -1.7f, 0f);
        for (int i = 4 + (int)(_room / 4f); i > 0; i--)
            Scatter(HalfOf(Kit.Blocks), 0.8f, o => { Set(o, Kit.Blocks, stone); if (o.Its.Dice.Next(2) == 0) Work(o, 0f, 1.3f); }, 16, 0.2f);
        Strew(Kit.Minecart, 1 + (int)(_room / 14f), 0.25f);
        Strew(Kit.Ore, 1 + (int)(_room / 14f), 0.3f, style: () => stone);
        for (int i = 1 + (int)(_room / 12f); i > 0; i--)
            Scatter(new Vector2(1.2f), 0.8f, o => Goods.Statue(o, stone), 14, 0.3f, faces: ToMiddle);
        _stands.Add((Center + Toward(_start - 1.2f) * square * 0.7f, _start));
        Litter((int)(_room * 0.25f), 0.2f, green: false);
        Trees((int)(_room * 0.2f));
    }
}
