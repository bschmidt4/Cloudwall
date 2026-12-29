using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>What makes a house somebody's: a garden with a fence, things that lean on its walls, and a path to its door.</summary>
public sealed partial class TownPlan
{
    /// <summary>Whether gardens, rooms and small scenes are laid out by hand here. Islands from before that stay as they were.</summary>
    private bool _crafted;
    private IslandTheme _theme;
    /// <summary>Places that are taken, but where grass still grows.</summary>
    private readonly HashSet<Plot> _soft = [];
    /// <summary>What is known of a house once it stands: what it is for, and which of the free places at its walls are its own.</summary>
    private readonly Dictionary<Plot, (Use Use, int From, int To)> _built = [];
    private int _tended;
    /// <summary>What all fences of an island are made of.</summary>
    private Kit _fence = Kit.Picket;

    private void Craft(IslandTheme theme, uint seed)
    {
        (_crafted, _theme) = (true, theme);
        // A cart stands on the ground, however crooked, and not on a block of stone.
        _small = _usual = 2.8f;
        var dice = new Dice(seed ^ 0xC4AF7u);
        _fence = theme is IslandTheme.Palace or IslandTheme.Garden or IslandTheme.Baths or IslandTheme.Theatre ? Kit.Hedgerow
            : theme is IslandTheme.Ranch or IslandTheme.Farm or IslandTheme.Sweets or IslandTheme.Toys ? Kit.Picket
            : dice.Next(6) switch { < 2 => Kit.Drywall, 2 => Kit.Hedgerow, 3 when _style.Wall == Stuff.Stone => Kit.Drywall, _ => Kit.Picket };
    }

    /// <summary>A place measured from the middle of a plot: to its right, and ahead of it.</summary>
    private static Vector2 From(in Plot plot, float x, float z) => Toward(plot.Yaw) is var ahead ? plot.At + new Vector2(ahead.Y, -ahead.X) * x + ahead * z : default;

    /// <summary>Does everything for the houses that nothing was done for yet.</summary>
    private void Tend()
    {
        if (!_crafted || _decay > 0.3f)
        {
            _tended = _homes.Count;
            return;
        }
        int first = _tended;
        for (; _tended < _homes.Count; _tended++)
            if (_theme != IslandTheme.Lone)
                Lane(_homes[_tended].Plot);
        for (int i = first; i < _homes.Count; i++)
        {
            var home = _homes[i].Plot;
            if (!_built.TryGetValue(home, out var its))
                continue;
            Dress(home, its.Use, its.From, its.To);
            // In a city there is hardly room for a garden, and few people have one.
            if (its.Use is Use.Home or Use.Tavern or Use.Stable or Use.Bakery or Use.Hall or Use.Study or Use.Smithy && _dice.Next(10) < (_theme == IslandTheme.City ? 5 : 9))
                Garden(home, its.Use);
            for (int s = -1; s <= 1; s += 2)
                if (its.Use is not (Use.Stable or Use.Store or Use.Barracks or Use.Smithy) && _dice.Next(3) != 0)
                    TrySet(Kit.Shrub, From(home, s * 1.5f, home.Half.Y + 0.55f), _dice.Between(0f, 6f), _dice.Between(0.75f, 1f), 0f);
        }
    }

    /// <summary>Two beds of flowers that face each other across a road or an open place. Where one leads to nothing, nobody plants any.</summary>
    private void Verge()
    {
        for (int i = 0; i < 12; i++)
        {
            bool round = _roads.Count == 0 || _squares.Count > 0 && _dice.Next(3) == 0;
            Plot one, other;
            if (round)
            {
                if (_squares.Count == 0)
                    return;
                var (at, radius) = _squares[_dice.Next(_squares.Count)];
                float angle = _lay!.Grain + _dice.Next(12) * MathF.Tau / 12f;
                (one, other) = (new(at + Toward(angle) * (radius + 1.3f), new Vector2(1.5f, 0.5f), angle), new(at - Toward(angle) * (radius + 1.3f), new Vector2(1.5f, 0.5f), angle));
            }
            else
            {
                var (a, b, wide) = _roads[_dice.Next(_roads.Count)];
                if (wide < 2f || Vector2.Distance(a, b) < 3.6f)
                    continue;
                var way = Vector2.Normalize(b - a);
                var aside = new Vector2(way.Y, -way.X) * (wide / 2f + 0.85f);
                var on = Vector2.Lerp(a, b, _dice.Between(0.3f, 0.7f));
                (one, other) = (new(on + aside, new Vector2(1.5f, 0.5f), AngleOf(aside)), new(on - aside, new Vector2(1.5f, 0.5f), AngleOf(aside)));
            }
            bool any = false;
            foreach (var plot in (ReadOnlySpan<Plot>)[one, other])
                if (Survey(plot) is var (low, high) && high - low < 0.45f && Take(plot, 0.15f))
                {
                    Goods.Flowers(On(plot), 3f, 1f, _style, _hue);
                    any = true;
                }
            if (any)
                return;
        }
    }

    /// <summary>Puts things against its walls: low ones below windows, and tall ones where there is none.</summary>
    private void Dress(Plot home, Use use, int from, int to)
    {
        Kit[] low = use switch
        {
            Use.Home => [Kit.Bench, Kit.Pots, Kit.Shrub, Kit.Pails, Kit.Barrel, Kit.Woodpile],
            Use.Tavern => [Kit.Bench, Kit.Barrel, Kit.Crate, Kit.Pots, Kit.Sacks],
            Use.Bakery => [Kit.Sacks, Kit.Pots, Kit.Woodpile, Kit.Bench],
            Use.Store => [Kit.Crate, Kit.Sacks, Kit.Barrel, Kit.Barrow],
            Use.Smithy => [Kit.Grindstone, Kit.Trough, Kit.Woodpile, Kit.Pails, Kit.Barrel],
            Use.Stable => [Kit.Trough, Kit.Sacks, Kit.Pails, Kit.Barrow, Kit.Woodpile],
            Use.Barracks => [Kit.Barrel, Kit.Crate, Kit.Bench, Kit.Grindstone],
            _ => [Kit.Shrub, Kit.Pots, Kit.Bench, Kit.Shrub],
        };
        Kit[] tall = use is Use.Home or Use.Bakery or Use.Tavern or Use.Study ? [Kit.Trellis, Kit.Rainbarrel, Kit.Ladder, Kit.Woodpile] : use is Use.Stable or Use.Store or Use.Smithy ? [Kit.Ladder, Kit.Rainbarrel, Kit.Woodpile] : [Kit.Trellis, Kit.Shrub];
        var used = new HashSet<Kit>();
        for (int i = from; i < to; i++)
        {
            var (at, yaw, room, window) = _yard.Sides[i];
            if (_dice.Next(10) >= 6)
                continue;
            var from1 = window ? low : tall;
            var kit = from1[_dice.Next(from1.Length)];
            // The same thing twice at one house looks like a mistake. Only plants may be there again.
            if (kit is not (Kit.Shrub or Kit.Pots) && !used.Add(kit))
                continue;
            var half = HalfOf(kit);
            if (half.X > room + 0.1f)
                continue;
            var out1 = Toward(yaw);
            var plot = new Plot(new Vector2(at.X, at.Z) + out1 * (half.Y + 0.1f), half, yaw);
            // Not where the house stands on a base, or it would lean on nothing.
            if (MathF.Abs(GroundAt(plot.At) - at.Y) > 0.3f || plot.Reach(Mid) > _full - 0.5f || Meets(plot, _ways, 0f) || _plots.Exists(p => p != home && p.Meets(plot, 0.1f)))
                continue;
            _plots.Add(plot);
            var m = On(plot);
            switch (kit)
            {
                case Kit.Barrel: Goods.Barrel(m, 0f, 0f, _style); break;
                case Kit.Crate: Goods.Crates(m, _style, _dice.Next(2) == 0); break;
                case Kit.Woodpile: Goods.Woodpile(m, _style); break;
                default: Set(m, kit, Theirs()); break;
            }
        }
    }

    /// <summary>One stretch of a fence that follows the ground.</summary>
    private void Fence(Vector2 a, Vector2 b)
    {
        float length = Vector2.Distance(a, b), stretch = length / 2f;
        if (length < 0.8f)
            return;
        var middle = (a + b) / 2f;
        // Its own X goes from the first point to the other one.
        float yaw = AngleOf(b - a) - MathF.PI / 2f, rise = GroundAt(b) - GroundAt(a);
        if (MathF.Abs(rise) > length * 0.6f)
            return;
        var plot = new Plot(middle, new Vector2(length / 2f, 0.12f), yaw);
        if (Meets(plot, _ways, 0.05f))
            return;
        var m = On(new Plot(middle, default, yaw), 0f);
        float up = (GroundAt(a) + GroundAt(b)) / 2f - GroundAt(middle), thick = _fence == Kit.Picket ? 0.1f : _fence == Kit.Drywall ? 0.44f : 0.58f;
        m.Show(_fence, _style, 0f, up, 0f, 0f, new Vector3(stretch, 1f, 1f), roll: MathF.Atan2(rise, length)).Box(0f, up - 0.3f, 0f, length, 1.15f, thick, Stuff.Planks, _style.Wood);
    }

    /// <summary>A garden beside a house. There are a few kinds, each of which someone thought out, and they fill whatever room there is.</summary>
    private void Garden(Plot home, Use use)
    {
        int first = _dice.Next(3);
        foreach (var size in (ReadOnlySpan<Vector2>)[new(4.4f, 3.6f), new(3.6f, 2.9f), new(2.8f, 2.4f)])
            for (int i = 0; i < 3; i++)
            {
                // Behind it, or beside it
                int side = (first + i) % 3;
                float turn = side switch { 0 => MathF.PI, 1 => MathF.PI / 2f, _ => -MathF.PI / 2f }, yaw = home.Yaw + turn;
                var half = new Vector2(MathF.Min(size.X, (side == 0 ? home.Half.X : home.Half.Y) + 1.2f), size.Y);
                var plot = new Plot(home.At + Toward(yaw) * ((side == 0 ? home.Half.Y : home.Half.X) + 0.5f + half.Y), half, yaw);
                if (Survey(plot) is var (low, high) && high - low > 1.3f || !Free(plot, 0.35f))
                    continue;
                _plots.Add(plot);
                _soft.Add(plot);
                Compose(plot, use);
                return;
            }
    }

    private void Compose(Plot plot, Use use)
    {
        var stage = new Patch(this, plot);
        var (x, z) = (plot.Half.X, plot.Half.Y);
        bool wide = x > 3.4f, fenced = _dice.Next(6) != 0;
        int kind = use switch { Use.Stable => 3, Use.Smithy => 5, Use.Tavern => _dice.Next(2) == 0 ? 7 : 6, Use.Hall or Use.Study => _dice.Next(3) == 0 ? 7 : 1, _ => _dice.Next(8) };
        if (_withered && kind == 0)
            kind = 5;
        switch (kind)
        {
            case 0:
                // Vegetables in rows, with room to walk between them
                for (float row = z - 0.95f; row > -z + 1f; row -= 1.65f)
                    for (int s = -1; s <= 1; s += 2)
                        if (row > -z + 2f || s > 0)
                            stage.Put(_dice.Next(5) == 0 ? Kit.Pumpkins : Kit.Cabbages, s * (x * 0.5f), row, 0f, wide ? 1f : 0.9f);
                stage.Put(Kit.Barrow, -x + 0.9f, -z + 1.1f, 0.5f);
                break;
            case 1:
                // Flowers around a bath for birds, and a bench to look at them
                stage.Disc(0f, 0f, 1.25f);
                stage.Put(Kit.Birdbath, 0f, 0f);
                for (int s = -1; s <= 1; s += 2)
                {
                    stage.Flowers(s * (x - 0.85f), 0f, 0.95f, z * 1.2f);
                    stage.Put(Kit.Shrub, s * (x - 0.8f), z - 0.7f, s, 0.95f);
                }
                stage.Put(Kit.Bench, 0f, z - 0.65f, MathF.PI);
                break;
            case 2:
                stage.Put(Kit.Washline, 0f, 0.3f, _dice.Between(-0.15f, 0.15f), MathF.Min(1f, (x - 0.4f) / 2.25f));
                stage.Put(Kit.Pails, -x * 0.5f, -z + 0.9f, 0.7f);
                stage.Put(Kit.Tub, x * 0.5f, z - 1.1f, 0.4f, 0.85f);
                stage.Put(Kit.Shrub, -x + 0.8f, z - 0.8f);
                break;
            case 3:
                stage.Put(Kit.Coop, -x + 1.3f, z - 1.3f, MathF.PI - 0.5f);
                stage.Put(Kit.Trough, x - 1.2f, z - 0.75f, 0.05f);
                stage.Put(Kit.Sacks, x - 0.9f, -z + 0.9f, 2f);
                if (wide)
                    Goods.Haystack(stage.At(x - 1.7f, 0.2f, 1f));
                break;
            case 4:
                // A few fruit trees, and someone was just picking
                foreach (var (tx, tz) in (ReadOnlySpan<(float, float)>)[(-x + 1.2f, z - 1.2f), (x - 1.2f, z - 1.2f), (0f, -z + 1.6f)])
                    stage.Tree(tx, tz);
                stage.Put(Kit.Barrow, 0f, z - 1.2f, 1.2f);
                stage.Put(Kit.Pails, x - 1f, -z + 1f, 0.2f);
                break;
            case 5:
                stage.Put(Kit.Logs, 0f, z - 1.5f, 0f, 0.7f);
                stage.Put(Kit.Stump, -x * 0.5f, -z * 0.35f);
                Goods.Woodpile(stage.At(-x + 0.8f, 0f, MathF.PI / 2f), _style);
                stage.Put(Kit.Grindstone, x - 0.8f, -z * 0.3f, -0.6f);
                break;
            case 6:
                if (wide)
                    stage.Put(Kit.Swing, x * 0.35f, z - 1.4f, MathF.PI, 0.95f);
                stage.Put(Kit.Kennel, -x + 1f, z - 1.1f, MathF.PI - 0.6f);
                stage.Put(Kit.Hopscotch, wide ? -x * 0.3f : x * 0.3f, -z * 0.35f, MathF.PI / 2f, 0.8f);
                break;
            default:
                stage.Disc(0f, 0f, 1.7f);
                stage.Put(Kit.Dining, 0f, 0f, _dice.Between(0f, 6f));
                stage.Put(Kit.Pots, -x + 0.9f, z - 0.6f, MathF.PI);
                stage.Put(Kit.Shrub, x - 0.8f, z - 0.8f);
                Goods.Lamp(stage.At(x - 0.6f, -z * 0.4f, -MathF.PI / 2f), _style);
                break;
        }
        if (!fenced)
            return;
        // On its three outer sides. Between the fence and the house there is always a way in.
        int across = Math.Max(1, (int)MathF.Round(x)), along = Math.Max(1, (int)MathF.Round(z));
        int gate = across > 2 && _dice.Next(2) == 0 ? _dice.Next(across) : -1;
        for (int i = 0; i < across; i++)
        {
            Vector2 a = From(plot, -x + 2f * x * i / across, z), b = From(plot, -x + 2f * x * (i + 1) / across, z);
            if (i == gate && MathF.Abs(GroundAt(a) - GroundAt(b)) < 0.3f)
                Set(On(new Plot((a + b) / 2f, new Vector2(1f, 0.2f), plot.Yaw), 0f), Kit.GardenGate, _style, Vector2.Distance(a, b) / 2f);
            else
                Fence(a, b);
        }
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < along; i++)
                Fence(From(plot, s * x, z - 2f * z * i / along), From(plot, s * x, z - 2f * z * (i + 1) / along));
    }

    /// <summary>A place where something is put together out of several things, each of which stands on the ground as it is there.</summary>
    private sealed class Patch(TownPlan plan, Plot plot)
    {
        /// <summary>Someone who builds at a place of it.</summary>
        public Mason At(float x, float z, float yaw = 0f) => plan.On(new Plot(From(plot, x, z), default, plot.Yaw + yaw), 0f);

        public void Put(Kit kit, float x, float z, float yaw = 0f, float size = 1f, Style? style = null)
        {
            Set(At(x, z, yaw), kit, style ?? plan.Theirs(), size);
            // Grass doesn't grow through what lies flat on it.
            if (kit is Kit.Cabbages or Kit.Picnic or Kit.Dig or Kit.Hopscotch or Kit.Dining or Kit.Teaparty or Kit.Cards or Kit.Keel or Kit.Kennel)
                plan._plots.Add(new Plot(From(plot, x, z), HalfOf(kit) * size, plot.Yaw + yaw));
        }

        /// <summary>Something that fell over. Nobody bumps into its model, but into a box about as large.</summary>
        public void Lay(Kit kit, float x, float z, float yaw, float roll, Vector3 box, float up = 0f, float size = 1f, Style? style = null) =>
            At(x, z, yaw).Show(kit, style ?? plan._style, 0f, up, 0f, 0f, new Vector3(size), roll: roll).Box(0f, 0f, 0f, box.X, box.Y, box.Z, Stuff.Stone);

        public void Tree(float x, float z)
        {
            var at = From(plot, x, z);
            at = new Vector2(MathF.Round(at.X * 4f) / 4f, MathF.Round(at.Y * 4f) / 4f);
            plan._plots.Add(new Plot(at, new Vector2(0.6f), 0f));
            plan._trees.Add(at);
        }

        public void Fire(float x, float z, float size = 1f)
        {
            plan._plots.Add(new Plot(From(plot, x, z), new Vector2(size), 0f));
            plan.Fire(From(plot, x, z), size);
        }

        public void Flowers(float x, float z, float wide, float deep, float yaw = 0f)
        {
            plan._plots.Add(new Plot(From(plot, x, z), new Vector2(wide, deep) / 2f, plot.Yaw + yaw));
            Goods.Flowers(At(x, z, yaw), wide, deep, plan._style, plan._hue);
        }

        /// <summary>A round floor of stone with an edge.</summary>
        public void Disc(float x, float z, float radius)
        {
            plan._plots.Add(new Plot(From(plot, x, z), new Vector2(radius), 0f));
            plan.Ring(From(plot, x, z), radius, Stuff.Cobbles, plan._style.InStone.Rock);
        }

        public void Prize(float x, float z, float yaw) => plan.Prize(At(x, z, yaw), 0f, 0f, 0f);
    }
}
