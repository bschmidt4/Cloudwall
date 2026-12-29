using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>Fortresses, and what guns stand on in all kinds of places.</summary>
public sealed partial class TownPlan
{
    private readonly List<GunSpot> _guns = [];
    private Armament _armament;

    /// <summary>How far the sides of something round are from its middle where one bumps into it, a little less than where it seems to end. Stairs that begin farther out leave a crack.</summary>
    private const float Side = 0.86f;

    private bool Bolts(int number) => _armament switch { Armament.Cannons => false, Armament.Ballistas => true, _ => number % 2 == 1 };

    /// <summary>A gun, whose parts the client draws and turns, and what belongs beside it. It looks toward +Z.</summary>
    /// <param name="room">How far from the middle someone is still on top.</param>
    private void Gun(Mason m, float high, float room)
    {
        bool bolts = Bolts(_guns.Count);
        Vector3 at = m.Place(new Vector3(0f, high, 0f));
        _guns.Add(new GunSpot(new Vector3(MathF.Round(at.X * 64f) / 64f, MathF.Round(at.Y * 256f) / 256f, MathF.Round(at.Z * 64f) / 64f), m.Facing, bolts, room));
        m.Box(0f, high, 0f, 0.95f, 1f, 0.95f, Stuff.Timber, drawn: false);
        m.Yard.Levels.Add((m.Place(new Vector3(0f, high, -room * 0.68f)), 0.5f));
        var aside = m.Within(room * 0.68f, high, -room * 0.3f);
        if (bolts)
            aside.Show(Kit.Quiver, _style).Box(0f, 0f, 0f, 0.5f, 0.8f, 0.5f, Stuff.Timber);
        else
            aside.Show(Kit.Shot, _style).Box(0f, 0f, 0f, 0.6f, 0.4f, 0.6f, Stuff.Iron);
    }

    /// <summary>A round block of stone with a gun on it, a low wall toward the outside, and stairs up from behind.</summary>
    private void Bastion(Mason m, Style stone, float reach, float high)
    {
        m.Drum(0f, -0.7f, 0f, reach * 2f, high + 0.7f, stone.Wall, stone.WallTint);
        m.Drum(0f, -0.7f, 0f, reach * 2f + 0.5f, 1.1f, stone.Wall, stone.WallTint * 0.88f);
        float wide = reach * MathF.Tan(MathF.PI / 8f) * 2f + 0.1f;
        for (int side = -2; side <= 2; side++)
        {
            float a = side * MathF.PI / 4f;
            m.Within(MathF.Sin(a) * (reach - 0.2f), 0f, MathF.Cos(a) * (reach - 0.2f), a).Box(0f, high, 0f, wide, 0.45f, 0.4f, stone.Wall, stone.WallTint * 0.95f);
        }
        int steps = (int)MathF.Ceiling(high / 0.25f);
        const float run = 0.34f;
        Flight(m.Within(0f, 0f, 0f, MathF.PI), 0f, 0f, reach * Side + steps * run, steps, high / steps, run, 1.7f, stone.Wall, stone.WallTint);
        // Close to the low wall, or it couldn't point down over it.
        Gun(m.Within(0f, 0f, MathF.Max(0f, reach - 2.5f)), high, MathF.Min(reach, 2.5f) - 0.35f);
    }

    /// <summary>The same out of beams and boards.</summary>
    private void Platform(Mason m, float high)
    {
        const float half = 2.25f;
        m.Box(0f, -0.4f, 0f, half * 2f, high + 0.2f, half * 2f, Stuff.Timber, drawn: false);
        m.Box(0f, high - 0.2f, 0f, half * 2f, 0.2f, half * 2f, Stuff.Planks, _style.Wood);
        for (int s = -1; s <= 1; s += 2)
            for (int k = -1; k <= 1; k++)
            {
                m.Box(s * (half - 0.15f), -0.4f, k * (half - 0.15f), 0.3f, high + 0.2f, 0.3f, Stuff.Timber, _style.Wood);
                m.Box(k * 0.8f, 0.1f, s * (half - 0.3f), 0.7f, high - 0.5f, 0.12f, Stuff.Planks, _style.Wood * (0.8f + 0.06f * k), solid: false);
                m.Box(s * (half - 0.3f), 0.1f, k * 0.8f, 0.12f, high - 0.5f, 0.7f, Stuff.Planks, _style.Wood * (0.82f + 0.05f * k), solid: false);
            }
        m.Box(0f, high, half - 0.1f, half * 2f, 0.45f, 0.2f, Stuff.Timber, _style.Wood);
        for (int s = -1; s <= 1; s += 2)
            m.Box(s * (half - 0.1f), high, 0.6f, 0.2f, 0.45f, half * 2f - 1.2f, Stuff.Timber, _style.Wood);
        int steps = (int)MathF.Ceiling(high / 0.25f);
        Flight(m.Within(0f, 0f, 0f, MathF.PI), 0f, 0f, half + steps * 0.34f, steps, high / steps, 0.34f, 1.6f, Stuff.Planks, _style.Wood);
        Gun(m, high, half - 0.2f);
    }

    /// <summary>A low heap of earth behind baskets that are filled with it.</summary>
    private void Earthwork(Mason m, float high)
    {
        const float reach = 2.4f;
        m.Drum(0f, -0.6f, 0f, reach * 2f, high + 0.6f, Stuff.Soil);
        m.Drum(0f, -0.6f, 0f, reach * 2f + 1.1f, 0.6f + high * 0.45f, Stuff.Soil, new Vector3(0.85f));
        for (int i = -3; i <= 3; i++)
        {
            float a = i * 0.52f;
            m.Within(MathF.Sin(a) * (reach - 0.05f), 0f, MathF.Cos(a) * (reach - 0.05f), a).Show(Kit.Gabion, _style, size: new Vector3(1f, (high + 0.5f) / 1.5f, 1f)).Drum(0f, 0f, 0f, 1.05f, high + 0.5f, Stuff.Straw);
        }
        int steps = (int)MathF.Ceiling(high / 0.25f);
        Flight(m.Within(0f, 0f, 0f, MathF.PI), 0f, 0f, reach * Side + steps * 0.36f, steps, high / steps, 0.36f, 1.7f, Stuff.Soil, new Vector3(0.95f));
        Gun(m, high, reach - 0.2f);
    }

    /// <summary>Puts guns around a place, the first of them on both sides of where people arrive. Comes after everything that has to be there.</summary>
    private void Emplace()
    {
        int many = Math.Clamp((int)(_room / 9f), 2, 6);
        var kind = _style.Wall is Stuff.Planks or Stuff.Timber or Stuff.Canvas || _dice.Next(4) == 0 ? _dice.Next(2) == 0 ? Emplacement.Platform : Emplacement.Earthwork : _dice.Next(3) == 0 ? Emplacement.Earthwork : Emplacement.Bastion;
        float high = kind switch { Emplacement.Earthwork => 1f, Emplacement.Platform => 2.5f, _ => 2f }, start = AngleOf(_landing - Center);
        var stone = _style.InStone;
        for (int i = 0; i < many; i++)
        {
            float wanted = start + (i < 2 ? (i == 0 ? 0.55f : -0.55f) : MathF.PI + (i - 2 - (many - 3) / 2f) * 4.4f / Math.Max(2, many - 2));
            // Where houses stand close together, one goes wherever there is room. The first two are the ones that count.
            for (int tries = 0; tries < (i < 2 ? _lay == null ? 700 : 1600 : 70); tries++)
            {
                bool anywhere = tries >= 70;
                float angle = anywhere ? _dice.Between(0f, MathF.Tau) : wanted + (tries % 2 == 0 ? 1f : -1f) * tries * 0.018f;
                float far = anywhere ? ((_lay == null ? _room : _full) - 4.6f) * MathF.Sqrt(_dice.Between(0.12f, 1f)) : _room - 4.6f - tries % 9 * (_room * 0.05f);
                var at = (anywhere && _lay != null ? Mid : Center) + Toward(angle) * far;
                // The gun is in front, and the stairs are behind it.
                var half = new Vector2(2.75f, (kind == Emplacement.Earthwork ? 3.3f : 4.1f) + (_lay == null ? 0f : 0.7f));
                // Someone has to get to those stairs.
                // On a slope it stands on a base like a house, the higher the longer nothing else was found.
                (_house, _steep) = (_lay != null, _lay != null && tries > 60);
                var foot = new Plot(at - Toward(angle) * (half.Y + 0.6f), new Vector2(1.5f, 0.6f), angle);
                if (Meets(foot, _plots, 0.1f) || !Take(new Plot(at, half, _lay == null ? angle : angle + MathF.PI), 0.2f))
                    continue;
                _ways.Add(foot);
                // On a slope the way up to it is where its stairs are, behind it.
                var m = (_lay == null ? Whole(On(new Plot(at, new Vector2(2.75f, 4.1f), angle))) : Whole(On(new Plot(at, half, angle + MathF.PI))).Within(0f, 0f, 0f, MathF.PI)).Within(0f, 0f, kind == Emplacement.Earthwork ? 0.4f : 1.4f);
                // Where the ground is a little lower there, the first step would be too high.
                var its = new Plot(at, half, angle + MathF.PI);
                if (_lay != null && _bases.GetValueOrDefault(its, float.NaN) - GroundAt(at - Toward(angle) * half.Y) is > 0.02f and < 0.6f)
                    On(its).Box(0f, -0.7f, (half.Y + 2.4f) / 2f, 1.7f, 0.7f, half.Y - 2.4f, Stuff.Soil);
                if (kind == Emplacement.Platform)
                    Platform(m, high);
                else if (kind == Emplacement.Earthwork)
                    Earthwork(m, high);
                else
                    Bastion(m, stone, 2.5f, high);
                break;
            }
        }
        (_house, _steep) = (false, false);
    }

    /// <summary>Low thick walls that one can walk around on, with a gun on each corner, and a tower in the middle.</summary>
    private void Fortress()
    {
        const float high = 4f, thick = 2.6f, reach = 3.9f;
        var stone = _style.InStone;
        float start = _start, edge = _room - 7f;
        int sides = edge < 20f ? 4 : edge < 32f ? 5 : 5 + _dice.Next(3);
        Arrive(Center + _ahead * 3f, _ahead, 3.4f, gate: edge + 6f);
        var corners = Enumerable.Range(0, sides).Select(i => Center + Toward(start + (i + 0.5f) * MathF.Tau / sides) * edge).ToArray();
        for (int i = 0; i < sides; i++)
        {
            float a = start + (i + 0.5f) * MathF.Tau / sides;
            _plots.Add(new Plot(corners[i], new Vector2(reach + 0.3f), a));
            // Where its stairs come down
            _plots.Add(new Plot(corners[i] - Toward(a) * (reach + 2.8f), new Vector2(1.1f, 3.2f), a));
            Bastion(Whole(On(new Plot(corners[i], new Vector2(reach), a))), stone, reach, high);
        }
        for (int i = 0; i < sides; i++)
        {
            // From the corner before each side to the one after it. The way in is on the first.
            Vector2 from = corners[(i + sides - 1) % sides], to = corners[i];
            float length = Vector2.Distance(from, to) - 2f * (reach - 0.5f), yaw = start + i * MathF.Tau / sides;
            var plot = new Plot((from + to) / 2f, new Vector2(length / 2f, thick / 2f + 0.3f), yaw);
            _plots.Add(plot);
            var m = On(plot);
            (m.Its.Half, m.Its.Tall) = (new Vector2(1000f), high + 1f);
            m.Wall(length, -House.Deep, high + House.Deep, thick, stone.Wall, stone.WallTint, i == 0 ? [new Mason.Gap(0f, 3.6f, House.Deep, House.Deep + 3.3f)] : []);
            m.Box(0f, high, thick / 2f - 0.2f, length, 0.5f, 0.4f, stone.Wall, stone.WallTint);
            House.Merlons(m.Within(0f, 0f, thick / 2f - 0.2f), length, high + 0.5f, 0.4f, stone);
            if (i != 0)
                continue;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Box(s * 2.7f, -House.Deep, thick / 2f + 0.4f, 1.6f, high + 2f + House.Deep, 1f, stone.Wall, stone.WallTint);
                m.Box(s * 2.7f, high + 2f, thick / 2f + 0.4f, 1.9f, 0.35f, 1.3f, stone.Wall, stone.WallTint * 0.9f);
                Goods.Banner(m, s * 2.7f, 5.1f, thick / 2f + 0.95f, 2.4f, stone);
                Goods.Flag(m, s * 2.7f, high + 2.35f, thick / 2f + 0.4f, stone);
            }
        }
        float inner = edge * MathF.Cos(MathF.PI / sides) - thick / 2f;
        // What it is all about: a tower with a flat top, from where one sees everything
        float wide = Math.Clamp(inner * 0.27f, Tower.LeastForStairs + 0.1f, 4.8f);
        var keep = new Plot(At(-MathF.Max(0f, inner * 0.22f)), new Vector2(wide + 0.3f), start);
        _plots.Add(keep);
        _ways.Add(new Plot(keep.At + _ahead * (wide + 1f), new Vector2(0.95f, 0.65f), start));
        // Whoever trades stands here.
        var trades = Center + _ahead * inner * 0.45f + _aside * inner * 0.2f;
        _ways.Add(new Plot(trades, new Vector2(0.9f), start));
        Tower.Build(On(keep), 8, wide, _far ? 4 + _dice.Next(2) : 3, [new(0, 0)], stone, stairs: true, pointed: false, chest: true);
        _houses++;
        Raise(start);
        HouseRule[] due = [HouseRule.Barracks, HouseRule.Storehouse, HouseRule.Smithy, HouseRule.Barracks, HouseRule.Chapel, HouseRule.House, HouseRule.Barn, HouseRule.Tavern];
        foreach (var rule in due.Take(2 + (int)(inner / 5f)))
            for (int tries = 0; tries < 40; tries++)
            {
                // With their backs to a wall, looking at the yard
                int side = 1 + _dice.Next(sides - 1);
                float angle = start + side * MathF.Tau / sides, back = inner - 0.9f - tries * 0.05f;
                var aside = new Vector2(Toward(angle).Y, -Toward(angle).X);
                float shift = _dice.Between(-1f, 1f) * inner * 0.3f;
                if (TryHouse(rule, stone, half => new Plot(Center + Toward(angle) * (back - half.Y) + aside * shift, half, angle + MathF.PI), 0.8f))
                    break;
            }
        Square(Center + _ahead * inner * 0.45f, Math.Clamp(inner * 0.3f, 3f, 8f), Stuff.Cobbles, stone.Rock);
        Pave(Stuff.Cobbles, stone.Rock * 0.92f);
        float part = inner / _room;
        // What the guns need
        for (int i = 2 + (int)(inner / 8f); i > 0; i--)
            Scatter(new Vector2(0.9f, 0.7f), 0.5f, m =>
            {
                m.Within(-0.4f, 0f, 0f).Show(Bolts(i) ? Kit.Quiver : Kit.Shot, _style).Box(0f, 0f, 0f, 0.6f, 0.5f, 0.6f, Stuff.Iron);
                Goods.Barrel(m, 0.5f, 0f, _style);
            }, 16, 0f, part);
        Scatter(new Vector2(1.4f), 0.8f, m => Goods.Well(m, stone), 40, 0f, part);
        Strew(Kit.Catapult, _far ? 2 : 1, 0f, part);
        for (int i = 1 + (int)(inner / 9f); i > 0; i--)
            Scatter(new Vector2(0.6f), 0.7f, m =>
            {
                m.Show(Kit.Scarecrow, _style).Box(0f, 0f, 0f, 0.5f, 1.9f, 0.3f, Stuff.Straw);
                Work(m, 0f, 1.3f);
            }, 20, 0f, part, ToMiddle);
        for (int i = (int)(inner * 0.4f); i > 0; i--)
            Scatter(new Vector2(1f, 0.6f), 0.5f, m => Goods.Crates(m, stone, true), 10, 0f, part);
        // Outside, against whoever comes
        for (int i = (int)(_room * 0.25f); i > 0; i--)
            Scatter(new Vector2(1.6f, 0.7f), 0.8f, m => Goods.Barricade(m, _style), 10, (edge + 2f) / _room, faces: at => AngleOf(at - Center));
        _stands.Add((trades, start));
    }
}
