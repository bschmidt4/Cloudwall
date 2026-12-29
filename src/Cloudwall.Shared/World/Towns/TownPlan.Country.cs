using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>
/// The land that belongs to a place. A few houses on a wide lawn look as if someone had dropped them there. So whatever a place lives on lies
/// around it in parcels that all follow one direction, with tracks between them and hedges around the outside, and the way there is lined.
/// </summary>
public sealed partial class TownPlan
{
    /// <summary>What a parcel is used for.</summary>
    private enum Parcel : byte { Grain, Greens, Fruit, Vines, Hay, Pasture, Flowers, Graves, Timber, Stumps, Ore, Blocks, Parterre, Hives }

    /// <summary>What lies around a place, from the parcels that are closest to it outward. Nothing where the ground itself is what it is about.</summary>
    private static Parcel[] CountryOf(IslandTheme theme) => theme switch
    {
        IslandTheme.Farm => [Parcel.Grain, Parcel.Greens, Parcel.Grain, Parcel.Hay, Parcel.Fruit],
        IslandTheme.Village => [Parcel.Greens, Parcel.Grain, Parcel.Fruit, Parcel.Hay],
        IslandTheme.Ranch => [Parcel.Pasture, Parcel.Hay, Parcel.Grain],
        IslandTheme.Orchard => [Parcel.Fruit, Parcel.Hives, Parcel.Fruit, Parcel.Hay],
        IslandTheme.Vineyard => [Parcel.Vines, Parcel.Vines, Parcel.Vines, Parcel.Fruit],
        IslandTheme.Harbor => [Parcel.Greens, Parcel.Hay, Parcel.Timber, Parcel.Grain],
        IslandTheme.Castle => [Parcel.Grain, Parcel.Hay, Parcel.Fruit],
        IslandTheme.Monastery => [Parcel.Greens, Parcel.Vines, Parcel.Fruit, Parcel.Hives],
        IslandTheme.Graveyard => [Parcel.Graves, Parcel.Graves, Parcel.Flowers],
        IslandTheme.Garden or IslandTheme.Palace or IslandTheme.Baths => [Parcel.Parterre, Parcel.Flowers, Parcel.Fruit],
        IslandTheme.Theatre or IslandTheme.Academy or IslandTheme.Archive => [Parcel.Parterre, Parcel.Fruit, Parcel.Flowers],
        IslandTheme.Temple or IslandTheme.Shrine => [Parcel.Flowers, Parcel.Fruit, Parcel.Parterre],
        IslandTheme.Alchemy => [Parcel.Flowers, Parcel.Greens, Parcel.Hives],
        IslandTheme.Sawmill => [Parcel.Timber, Parcel.Stumps, Parcel.Fruit, Parcel.Stumps],
        IslandTheme.Foundry => [Parcel.Ore, Parcel.Timber, Parcel.Blocks],
        IslandTheme.Mine => [Parcel.Ore, Parcel.Timber, Parcel.Stumps],
        IslandTheme.Quarry => [Parcel.Blocks, Parcel.Ore],
        IslandTheme.Menagerie => [Parcel.Hay, Parcel.Greens, Parcel.Fruit],
        IslandTheme.Arena or IslandTheme.Bazaar or IslandTheme.Fair => [Parcel.Hay, Parcel.Fruit],
        IslandTheme.Lone => [Parcel.Greens, Parcel.Fruit],
        _ => [],
    };

    /// <summary>How far from its middle people still build, so that a small place stays together instead of being spread over all of the land.</summary>
    private float Near(float from, int many) => !_crafted || _theme is IslandTheme.City or IslandTheme.Village ? _full : MathF.Min(_full, from + 9f + many * 1.6f);

    /// <summary>Something in the middle of the first open place that everything else can look at, if nothing is there yet.</summary>
    private void Centerpiece()
    {
        if (!_crafted || _decay > 0.3f || _squares.Count == 0 || _squares[0].Radius < 4.2f)
            return;
        var at = _squares[0].At;
        var plot = new Plot(at, new Vector2(1.15f), Start);
        if (_plots.Exists(p => p.Meets(plot, 0.4f)))
            return;
        Action<Mason>? build = _theme switch
        {
            IslandTheme.Vineyard => m => Set(m, Kit.Vat, _style with { Accent = new Vector3(0.42f, 0.12f, 0.5f) }, 0.7f),
            IslandTheme.Farm or IslandTheme.Orchard or IslandTheme.Ranch or IslandTheme.Village => m => Goods.Pole(m, _style),
            IslandTheme.Sawmill or IslandTheme.Mine or IslandTheme.Quarry or IslandTheme.Academy or IslandTheme.Harbor => m => Goods.Statue(m, _style.InStone),
            IslandTheme.Alchemy => m => Set(m, Kit.Cauldron, _style, 0.95f),
            _ => null,
        };
        if (build == null)
            return;
        _plots.Add(plot);
        build(On(plot));
    }

    /// <summary>Lines the way from where people arrive, always as far apart and on both sides, so that it leads the eye to what is at its end.</summary>
    private void Avenue()
    {
        if (!_crafted || _decay > 0.3f || _theme is IslandTheme.City or IslandTheme.Labyrinth or IslandTheme.Lone or IslandTheme.Boneyard or IslandTheme.Wreck or IslandTheme.Nests or IslandTheme.Battlefield)
            return;
        var stone = _style.InStone;
        int kind = _theme switch
        {
            IslandTheme.Palace or IslandTheme.Garden or IslandTheme.Baths or IslandTheme.Theatre or IslandTheme.Academy => 1,
            IslandTheme.Temple or IslandTheme.Shrine or IslandTheme.Graveyard or IslandTheme.Pyramid => 2,
            IslandTheme.Foundry or IslandTheme.Mine or IslandTheme.Quarry or IslandTheme.Harbor => 3,
            _ => _dry ? 3 : 0,
        };
        float each = kind switch { 0 => 6.4f, 1 => 4.6f, 2 => 5.4f, _ => 8f }, left = each * 0.6f;
        int most = 26;
        // From where people arrive inward
        foreach (var (a, b, wide) in _roads.OrderBy(r => MathF.Min(Vector2.Distance(r.From, _landing), Vector2.Distance(r.To, _landing))).ToList())
        {
            if (wide < 2.4f || Vector2.Distance((a + b) / 2f, _landing) > Vector2.Distance(Center, _landing) + 4f)
                continue;
            bool turned = Vector2.Distance(b, _landing) < Vector2.Distance(a, _landing);
            Vector2 from = turned ? b : a, to = turned ? a : b, way = Vector2.Normalize(to - from), aside = new(way.Y, -way.X);
            float length = Vector2.Distance(from, to);
            for (; left < length && most > 0; left += each)
                for (int s = -1; s <= 1; s += 2)
                {
                    var at = from + way * left + aside * s * (wide / 2f + (kind == 0 ? 1.7f : 1.05f));
                    float yaw = AngleOf(-aside * s);
                    if (kind == 0)
                        at = new Vector2(MathF.Round(at.X * 4f) / 4f, MathF.Round(at.Y * 4f) / 4f);
                    if (Vector2.Distance(at, _landing) < 7f || !Take(new Plot(at, new Vector2(kind switch { 0 => 0.6f, 1 => 0.8f, 2 => 0.5f, _ => 0.3f }), yaw), 0.1f))
                        continue;
                    most--;
                    switch (kind)
                    {
                        case 0: _trees.Add(at); break;
                        case 1: Bush(On(_plots[^1]), _style); break;
                        case 2: Set(On(_plots[^1]), Kit.StoneLamp, stone); break;
                        default: Goods.Lamp(On(_plots[^1]), _style); break;
                    }
                }
            left -= length;
        }
    }

    /// <summary>Whether what grows there has no leaves.</summary>
    private bool _dry, _snowy;
    /// <summary>What was dug up there. Sand and snow blow over it, so that fields belong to the land they are in.</summary>
    private Vector3 Earth(float light) => light * (_dry ? new Vector3(2f, 1.15f, 0.6f) : _snowy ? new Vector3(2.3f, 2.5f, 3f) : Vector3.One);

    private void Country()
    {
        if (!_crafted || _decay > 0.3f || CountryOf(_theme) is not { Length: > 0 } kinds)
            return;
        const float wide = 5.2f, deep = 3.9f, track = 2f;
        // They run along the way in, or across it. That is how people would have measured them.
        float grain = Start + (_dice.Next(2) == 0 ? 0f : MathF.PI / 2f);
        Vector2 ahead = Toward(grain), aside = new(ahead.Y, -ahead.X);
        int far = (int)(_full * 2f / (deep * 2f + track)) + 1, most = Math.Clamp((int)(_full * _full * 0.0085f), 3, 18), first = _dice.Next(2);
        if (_theme is IslandTheme.Village or IslandTheme.Castle or IslandTheme.Palace or IslandTheme.Lone)
            most = Math.Max(2, most / 2);
        else if (_theme is IslandTheme.Farm or IslandTheme.Vineyard or IslandTheme.Orchard or IslandTheme.Graveyard)
            most = most * 3 / 2;
        var cells = new List<(int X, int Z, Vector2 At)>();
        for (int x = -far; x <= far; x++)
            for (int z = -far; z <= far; z++)
                if (Center + aside * (x * (wide * 2f + track)) + ahead * (z * (deep * 2f + track)) is var at && Vector2.Distance(at, Mid) < _full - 2f)
                    cells.Add((x, z, at));
        var taken = new Dictionary<(int, int), (Plot Plot, Parcel Kind)>();
        // The closest first, so that all of them touch what they belong to
        foreach (var (x, z, at) in cells.OrderBy(c => Vector2.DistanceSquared(c.At, Center)).ThenBy(c => c.X).ThenBy(c => c.Z))
        {
            if (taken.Count >= most)
                break;
            // Where only a part of it is free, that part. Its corners stay where those of the others are.
            foreach (var (w, d, ox, oz) in (ReadOnlySpan<(float, float, float, float)>)[(1f, 1f, 0f, 0f), (0.72f, 1f, 0.28f, 0f), (0.72f, 1f, -0.28f, 0f), (1f, 0.62f, 0f, 0.38f), (1f, 0.62f, 0f, -0.38f), (0.5f, 1f, 0.5f, 0f), (0.5f, 1f, -0.5f, 0f)])
            {
                var plot = new Plot(at + aside * ox * wide + ahead * oz * deep, new Vector2(wide * w, deep * d), grain);
                if (Survey(plot) is var (low, high) && high - low > 2.2f || plot.Reach(Mid) > _full - 0.5f || Meets(plot, _plots, 0.5f) || Meets(plot, _ways, 0.4f))
                    continue;
                taken[(x, z)] = (plot, kinds[((z + first) % kinds.Length + kinds.Length) % kinds.Length]);
                _plots.Add(plot);
                break;
            }
        }
        foreach (var ((x, z), (plot, kind)) in taken)
        {
            Till(plot, kind);
            // Nor around where people work, or around half a parcel, where it would be only scraps.
            if (kind is Parcel.Timber or Parcel.Stumps or Parcel.Ore or Parcel.Blocks or Parcel.Hay || plot.Half.X < wide * 0.6f && kind != Parcel.Pasture)
                continue;
            // A hedge only on those sides where nothing follows. Pastures have one all around.
            bool closed = kind == Parcel.Pasture;
            void Edge(Vector2 a, Vector2 b)
            {
                int parts = Math.Max(1, (int)MathF.Round(Vector2.Distance(a, b) / 2.2f));
                // Somewhere there is a way in.
                int gap = parts > 2 ? parts / 2 : -1;
                for (int i = 0; i < parts; i++)
                    if (i != gap)
                        Fence(Vector2.Lerp(a, b, (float)i / parts), Vector2.Lerp(a, b, (i + 1f) / parts));
            }
            var (hx, hz) = (plot.Half.X + 0.25f, plot.Half.Y + 0.25f);
            if (closed || !taken.ContainsKey((x, z + 1)))
                Edge(From(plot, -hx, hz), From(plot, hx, hz));
            if (closed || !taken.ContainsKey((x, z - 1)))
                Edge(From(plot, -hx, -hz), From(plot, hx, -hz));
            if (closed || !taken.ContainsKey((x + 1, z)))
                Edge(From(plot, hx, -hz), From(plot, hx, hz));
            if (closed || !taken.ContainsKey((x - 1, z)))
                Edge(From(plot, -hx, -hz), From(plot, -hx, hz));
        }
    }

    /// <summary>Fills one parcel in rows. Everything on it stands on the ground as it is there.</summary>
    private void Till(Plot plot, Parcel kind)
    {
        var patch = new Patch(this, plot);
        var (x, z) = (plot.Half.X, plot.Half.Y);
        bool poor = _withered || _decay > 0f;
        void Soil(float each, float wide)
        {
            Drape(plot.At, x * 2f, z * 2f, plot.Yaw, Stuff.Soil, Earth(1.1f), 0.03f);
            for (float row = -z + each * 0.5f; row <= z - each * 0.3f; row += each)
                Drape(From(plot, 0f, row), x * 2f - 0.5f, wide, plot.Yaw, Stuff.Soil, _snowy ? new Vector3(1.05f) : Earth(0.82f), 0.1f);
        }
        // Everything but bare soil lets the grass grow.
        if (kind is not (Parcel.Grain or Parcel.Greens or Parcel.Flowers or Parcel.Ore))
            _soft.Add(plot);
        void Worked(float px, float pz)
        {
            var at = From(plot, px, pz);
            _works.Add((at, plot.Yaw + MathF.PI));
        }
        switch (kind)
        {
            case Parcel.Grain:
            {
                Soil(1.1f, 0.5f);
                var tint = poor ? new Vector3(0.75f, 0.5f, 0.3f) : _dice.Next(3) switch { 0 => new Vector3(1.05f, 1f, 0.8f), 1 => new Vector3(1.15f, 0.85f, 0.4f), _ => new Vector3(0.85f, 1.05f, 0.6f) };
                float tall = _dice.Between(0.7f, 1.25f) * (poor ? 0.45f : 1f);
                for (float row = -z + 0.6f; row <= z - 0.4f; row += 1.1f)
                    for (float at = -x + 0.95f; at <= x - 0.8f; at += 1.5f)
                        if (!(poor && _dice.Next(4) == 0))
                        {
                            var m = patch.At(at, row);
                            m.Sheet(0f, 0.04f, 0f, 1.55f, tall, tint);
                            if (((int)(at * 3f) + (int)(row * 5f)) % 3 == 0)
                                m.Sheet(0.3f, 0.04f, 0f, 1.2f, tall, tint, MathF.PI / 2f);
                        }
                if (_dice.Next(3) == 0)
                    patch.At(0f, 0f).Show(Kit.Scarecrow, _style);
                Worked(x - 0.5f, -z - 0.6f);
                break;
            }
            case Parcel.Greens:
                Soil(1.55f, 0.95f);
                for (float row = -z + 0.78f; row <= z - 0.5f; row += 1.55f)
                {
                    // One kind to a row
                    var of = _dice.Next(3) == 0 ? Kit.Pumpkins : Kit.Cabbages;
                    float each = of == Kit.Pumpkins ? 1.5f : 2.15f;
                    for (float at = -x + 1.2f; at <= x - 1f; at += each)
                        if (!(poor && _dice.Next(2) == 0))
                            Set(patch.At(at, row, of == Kit.Pumpkins ? at * 3f : 0f), of, Theirs(), 0.95f);
                }
                Worked(-x + 0.5f, -z - 0.6f);
                break;
            case Parcel.Fruit when !_dry:
                for (float row = -z + 1.6f; row <= z - 1f; row += 4.4f)
                    for (float at = -x + 1.4f; at <= x - 1f; at += 4f)
                        patch.Tree(at, row);
                if (_dice.Next(3) == 0)
                    patch.Put(Kit.Barrow, 0f, 0.4f, 1.1f);
                break;
            case Parcel.Vines:
                for (float row = -z + 0.8f; row <= z - 0.5f; row += 2.2f)
                {
                    Drape(From(plot, 0f, row), x * 2f - 0.4f, 0.9f, plot.Yaw, Stuff.Soil, new Vector3(1f), 0.04f);
                    for (float at = -x + 1.7f; at <= x - 1.4f; at += 3.05f)
                        if (!(poor && _dice.Next(3) == 0))
                            Set(patch.At(at, row), Kit.Vines, _style with { Accent = _hue > 0.66f ? new Vector3(0.7f, 0.85f, 0.2f) : new Vector3(0.35f, 0.1f, 0.5f) });
                }
                Worked(0f, -z + 1.9f);
                break;
            case Parcel.Hay or Parcel.Fruit:
                for (int i = 0, many = x > 4f ? 3 : 2; i < many; i++)
                    Goods.Haystack(patch.At((i - (many - 1) / 2f) * 3.4f, z * 0.3f * (i % 2 * 2 - 1), i));
                break;
            case Parcel.Pasture:
                patch.Put(Kit.Trough, 0f, z - 0.8f);
                Goods.Haystack(patch.At(x - 1.7f, -z + 1.7f));
                break;
            case Parcel.Flowers:
                Drape(plot.At, x * 2f, z * 2f, plot.Yaw, Stuff.Soil, Earth(1f), 0.03f);
                for (float row = -z + 0.75f; row <= z - 0.4f; row += 1.5f)
                    for (float at = -x + 1.4f; at <= x - 1f; at += 2.5f)
                        Goods.Flowers(patch.At(at, row), 2.4f, 0.8f, _style, (_hue + (int)((row + z) / 1.5f) % 3 * 0.12f) % 1f);
                Worked(0f, -z - 0.6f);
                break;
            case Parcel.Graves:
                for (float row = -z + 1.3f; row <= z - 1f; row += 2.6f)
                    for (float at = -x + 1.1f; at <= x - 0.7f; at += 1.85f)
                    {
                        if (_dice.Next(8) == 0)
                            continue;
                        var one = patch.At(at, row, _dice.Between(-0.06f, 0.06f));
                        if (_dice.Next(5) < 3)
                            Set(one, Kit.Tombstone, _style.InStone, _dice.Between(0.85f, 1.1f));
                        else
                            // Someone still brings flowers to these.
                            one.Show(Kit.Grave, _style.InStone with { Accent = Style.Hue(_dice.Between(0f, 1f), 0.7f, 1f) }, tall: 0.8f).Box(0f, -0.2f, -0.85f, 0.7f, 1.25f, 0.24f, Stuff.Carved, _style.InStone.Rock);
                    }
                break;
            case Parcel.Timber:
                for (float at = -x + 2.4f; at <= x - 2f; at += 4.9f)
                    patch.Put(Kit.Logs, at, z > 3f ? -1.6f : 0f, 0f, 0.9f);
                if (z > 3f)
                    for (float at = -x + 1.2f; at <= x - 1f; at += 2.5f)
                        Goods.Woodpile(patch.At(at, 2.2f), _style);
                Worked(0f, -z - 0.6f);
                break;
            case Parcel.Stumps:
                // Felled in rows, and young ones already stand between them.
                for (float row = -z + 1f; row <= z - 0.8f; row += 2.7f)
                    for (float at = -x + 1f; at <= x - 0.8f; at += 2.7f)
                        if (_dice.Next(4) != 0)
                            patch.Put(Kit.Stump, at, row, at + row, _dice.Between(0.75f, 1.05f));
                Worked(0f, -z + 2.35f);
                break;
            case Parcel.Ore:
                Drape(plot.At, x * 2f, z * 2f, plot.Yaw, Stuff.Soil, Earth(0.85f), 0.03f);
                for (float at = -x + 1.9f; at <= x - 1.6f; at += 3.5f)
                    patch.Put(Kit.Ore, at, z > 3f ? 1.7f : 0f, at, _dice.Between(0.8f, 1.1f));
                Worked(x - 0.6f, -z - 0.6f);
                if (z > 3f)
                {
                    for (float at = -x + 1.55f; at <= x - 1.5f; at += 3f)
                        patch.Put(Kit.Track, at, -1.9f, MathF.PI / 2f);
                    patch.Put(Kit.Minecart, 0f, -1.9f, MathF.PI / 2f);
                }
                break;
            case Parcel.Blocks:
                for (float row = -z + 1f; row <= z - 0.8f; row += 2.3f)
                    for (float at = -x + 1.3f; at <= x - 1.1f; at += 2.5f)
                        if (_dice.Next(4) != 0)
                            patch.Put(Kit.Blocks, at, row, 0f, _dice.Between(0.9f, 1.15f), _style.InStone);
                Worked(-x + 0.5f, -z - 0.6f);
                break;
            case Parcel.Parterre:
                // The same on both sides of its middle, as gardeners like it
                for (int s = -1; s <= 1; s += 2)
                {
                    patch.Flowers(s * x * 0.5f, z - 0.8f, x * 0.8f, 0.8f);
                    patch.Flowers(s * x * 0.5f, -z + 0.8f, x * 0.8f, 0.8f);
                    Bush(patch.At(s * (x - 0.9f), 0f), _style);
                    if (z > 3f && x > 3f)
                        Bush(patch.At(s * 1.9f, 0f), _style);
                }
                if (z > 3f)
                {
                    patch.Disc(0f, 0f, 1.1f);
                    patch.Put(Kit.Birdbath, 0f, 0f);
                }
                break;
            case Parcel.Hives:
                for (float at = -x + 1.2f; at <= x - 1f; at += 2.1f)
                    patch.Put(Kit.Hive, at, z - 1.1f, MathF.PI);
                for (float at = -x + 1.6f; at <= x - 1.4f; at += 2.8f)
                    patch.Flowers(at, -z + 1.2f, 2.5f, 1.2f);
                Worked(0f, z - 2.6f);
                break;
        }
    }

    /// <summary>A round floor where people arrive, around the wind, so that the way begins somewhere.</summary>
    private void Doorstep()
    {
        var (stuff, tint) = _paving ?? (Stuff.Cobbles, _style.InStone.Rock);
        // Not the same on every island
        const float inner = 3.4f, outer = 4.9f;
        switch (_lay!.Court)
        {
            case Court.Round or Court.Long:
                // A whole floor, with a pattern in it
                Ring(_landing, outer * 0.92f, stuff == Stuff.Soil ? Stuff.Cobbles : stuff, stuff == Stuff.Soil ? _style.InStone.Rock : tint);
                Drape(_landing, 5.2f, 5.2f, 0f, Stuff.Carved, tint * 0.72f, 0.09f, round: true, hole: 4.6f);
                Drape(_landing, 2f, 2f, 0f, Stuff.Carved, tint * 0.8f, 0.09f, round: true);
                return;
            case Court.Square or Court.Wedge:
                // Slabs in a circle, with grass between them
                for (int i = 0; i < 16; i++)
                    if (i * MathF.Tau / 16f + _lay.Grain is var angle)
                        Drape(_landing + Toward(angle) * 4.1f, 1.25f, 1.5f, angle, Stuff.Carved, tint * (i % 2 == 0 ? 0.95f : 0.8f), 0.05f);
                Drape(_landing, 2.2f, 2.2f, 0f, Stuff.Carved, tint * 0.85f, 0.05f, round: true);
                return;
        }
        if (stuff == Stuff.Soil)
            (stuff, tint) = (Stuff.Cobbles, _style.InStone.Rock);
        Ring(_landing, outer, stuff, tint, inner * 2f);
        Drape(_landing, inner * 2f + 0.1f, inner * 2f + 0.1f, 0f, Stuff.Carved, tint * 0.72f, 0.05f, round: true, hole: inner * 2f - 0.4f);
    }
}
