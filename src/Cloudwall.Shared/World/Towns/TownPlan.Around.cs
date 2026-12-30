using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>What stands around a town, and which kinds of places have it. A place is only believable if what is far out belongs to the same story as what is in its middle.</summary>
public sealed partial class TownPlan
{
    /// <summary>One thing that can be found again and again around a place.</summary>
    private enum Motif : byte
    {
        Homes, Tents, Watch, Grove, Rows, Fields, Pasture, Hives, Vines, Beds, Topiary, Columns, Statues, Obelisks, Stones, Graves, Lanterns, Gates,
        Stores, Skiffs, Logs, Ore, Blocks, Swords, Cages, Toadstools, Ice, Bones, Mugs, Books, Pieces, Toys, Nests, Sweets, Flasks, Gears, Figures,
    }

    /// <param name="Homes">What people live in out there. Nobody lives there if there is none.</param>
    /// <param name="Towers">Whether slim towers fit in.</param>
    /// <param name="Low">Whether people build low there, whatever the skyline is: nobody lives on the fifth floor of a farm.</param>
    /// <param name="Motifs">What could be around it. Each island has two of them. The first is the most typical one and always there.</param>
    private sealed record Surroundings(HouseRule[] Homes, bool Towers, bool Low, params Motif[] Motifs);

    private static Surroundings Around(IslandTheme theme) => theme switch
    {
        IslandTheme.Village => new([HouseRule.House, HouseRule.Cottage], false, false, Motif.Homes, Motif.Fields, Motif.Grove, Motif.Beds, Motif.Pasture),
        IslandTheme.City => new([HouseRule.Townhouse, HouseRule.House], true, false, Motif.Homes, Motif.Beds, Motif.Stores, Motif.Statues),
        IslandTheme.Farm => new([HouseRule.Cottage, HouseRule.Barn], false, true, Motif.Fields, Motif.Pasture, Motif.Rows, Motif.Homes),
        IslandTheme.Castle => new([HouseRule.House, HouseRule.Barracks], true, false, Motif.Homes, Motif.Fields, Motif.Grove, Motif.Tents),
        IslandTheme.Fortress => new([HouseRule.Barracks], true, false, Motif.Watch, Motif.Tents, Motif.Swords, Motif.Stores),
        IslandTheme.Palace => new([HouseRule.House], true, false, Motif.Beds, Motif.Topiary, Motif.Statues, Motif.Grove),
        IslandTheme.Ruins => new([], false, true, Motif.Columns, Motif.Statues, Motif.Grove, Motif.Blocks),
        IslandTheme.Temple => new([HouseRule.Study], true, true, Motif.Columns, Motif.Statues, Motif.Beds, Motif.Grove, Motif.Obelisks),
        IslandTheme.Camp => new([], false, true, Motif.Tents, Motif.Logs, Motif.Stores, Motif.Grove),
        IslandTheme.Graveyard => new([HouseRule.Cottage], false, true, Motif.Graves, Motif.Grove, Motif.Obelisks, Motif.Statues),
        IslandTheme.Garden => new([HouseRule.Cottage], false, true, Motif.Beds, Motif.Topiary, Motif.Grove, Motif.Hives),
        IslandTheme.Arena => new([HouseRule.House, HouseRule.Tavern], false, false, Motif.Tents, Motif.Swords, Motif.Statues, Motif.Homes),
        IslandTheme.Academy => new([HouseRule.Study, HouseRule.House], true, false, Motif.Homes, Motif.Beds, Motif.Grove, Motif.Books),
        IslandTheme.Harbor => new([HouseRule.Storehouse, HouseRule.House], false, false, Motif.Skiffs, Motif.Stores, Motif.Homes),
        IslandTheme.Mine => new([HouseRule.Cottage], false, true, Motif.Ore, Motif.Logs, Motif.Homes),
        IslandTheme.Sawmill => new([HouseRule.Cottage, HouseRule.Barn], false, true, Motif.Logs, Motif.Grove, Motif.Homes),
        IslandTheme.Vineyard => new([HouseRule.Cottage], false, true, Motif.Vines, Motif.Grove, Motif.Beds, Motif.Hives),
        IslandTheme.Orchard => new([HouseRule.Cottage], false, true, Motif.Rows, Motif.Hives, Motif.Beds),
        IslandTheme.Foundry => new([HouseRule.Smithy, HouseRule.Storehouse], false, true, Motif.Ore, Motif.Stores, Motif.Homes),
        IslandTheme.Monastery => new([HouseRule.Cottage, HouseRule.Study], true, true, Motif.Beds, Motif.Rows, Motif.Graves, Motif.Vines, Motif.Hives),
        IslandTheme.Fair => new([HouseRule.Tavern], false, true, Motif.Tents, Motif.Beds, Motif.Stores),
        IslandTheme.Menagerie => new([HouseRule.Cottage, HouseRule.Barn], false, true, Motif.Cages, Motif.Pasture, Motif.Grove),
        IslandTheme.Prison => new([HouseRule.Barracks], true, false, Motif.Watch, Motif.Graves, Motif.Blocks),
        IslandTheme.Stockade => new([HouseRule.Barracks], false, true, Motif.Watch, Motif.Logs, Motif.Tents),
        IslandTheme.Baths => new([HouseRule.House], false, false, Motif.Beds, Motif.Topiary, Motif.Columns, Motif.Grove),
        IslandTheme.Mushrooms => new([HouseRule.Cottage], false, true, Motif.Toadstools, Motif.Homes, Motif.Grove),
        IslandTheme.Igloos => new([HouseRule.Cottage], false, true, Motif.Ice, Motif.Homes),
        IslandTheme.Pyramid => new([HouseRule.House, HouseRule.Cottage], false, true, Motif.Obelisks, Motif.Tents, Motif.Statues, Motif.Homes),
        IslandTheme.Henge => new([HouseRule.Cottage], false, true, Motif.Stones, Motif.Grove),
        IslandTheme.Boneyard => new([], false, true, Motif.Bones),
        IslandTheme.Giants => new([HouseRule.Cottage], false, true, Motif.Mugs, Motif.Homes),
        IslandTheme.Chess => new([HouseRule.Study], false, true, Motif.Pieces, Motif.Topiary),
        IslandTheme.Toys => new([HouseRule.Cottage], false, true, Motif.Toys, Motif.Homes),
        IslandTheme.Wreck => new([], false, true, Motif.Stores, Motif.Tents, Motif.Skiffs),
        IslandTheme.Battlefield => new([HouseRule.Barracks], false, true, Motif.Swords, Motif.Graves, Motif.Tents),
        IslandTheme.Archive => new([HouseRule.Study], true, false, Motif.Books, Motif.Topiary, Motif.Homes),
        IslandTheme.Theatre => new([HouseRule.House, HouseRule.Tavern], false, false, Motif.Columns, Motif.Topiary, Motif.Homes),
        IslandTheme.Shrine => new([HouseRule.House, HouseRule.Cottage], false, true, Motif.Lanterns, Motif.Gates, Motif.Grove),
        IslandTheme.Nests => new([], false, true, Motif.Nests, Motif.Grove),
        IslandTheme.Sweets => new([HouseRule.Cottage], false, true, Motif.Sweets, Motif.Homes),
        IslandTheme.Spiral => new([HouseRule.Cottage], false, true, Motif.Columns, Motif.Stones),
        IslandTheme.Ranch => new([HouseRule.Cottage, HouseRule.Barn], false, true, Motif.Pasture, Motif.Fields, Motif.Grove),
        IslandTheme.Alchemy => new([HouseRule.Study, HouseRule.Cottage], true, true, Motif.Flasks, Motif.Beds, Motif.Homes),
        IslandTheme.Clockwork => new([HouseRule.House, HouseRule.Smithy], true, false, Motif.Gears, Motif.Homes, Motif.Stores),
        IslandTheme.Petrified => new([HouseRule.House, HouseRule.Cottage], false, false, Motif.Figures, Motif.Homes),
        IslandTheme.Bazaar => new([HouseRule.House, HouseRule.Storehouse], false, false, Motif.Tents, Motif.Stores),
        IslandTheme.Quarry => new([HouseRule.Cottage], false, true, Motif.Blocks, Motif.Ore, Motif.Homes),
        _ => new([HouseRule.Cottage], false, false, Motif.Grove),
    };

    /// <summary>What is around this one.</summary>
    private Surroundings _around = new([], false, false, Motif.Grove);
    /// <summary>How homes look where they aren't built in the style of the place.</summary>
    private Func<Style>? _theirs;
    /// <summary>Builds a home where nobody lives in houses.</summary>
    private Func<Vector2, bool>? _hut;

    /// <summary>What is farther out, where the town isn't in the middle of the land, and towers that can be seen from everywhere.</summary>
    private void Outskirts(IslandTheme theme)
    {
        if (theme is IslandTheme.Labyrinth or IslandTheme.Lone)
            return;
        var stone = _style.InStone;
        if (_around.Towers && (_lay!.Skyline == Skyline.Towers || _dice.Next(4) == 0))
        {
            // Slim and much higher than anything else, and all alike
            float wide = _dice.Between(Tower.LeastForStairs, 3.8f);
            int floors = 4 + _dice.Next(6);
            bool pointed = _dice.Next(3) != 0;
            for (int i = 1 + _dice.Next(2 + (int)(_full / 22f)); i > 0; i--)
            {
                int high = Math.Max(4, floors - _dice.Next(3));
                _house = true;
                Scatter(new Vector2(wide + 0.2f), 1f, m => Tower.Build(m, 8, wide, high, [new(0, 0)], stone, stairs: true, pointed, chest: true), 40, 0.3f, faces: ToMiddle);
                _house = false;
            }
        }
        // Hardly any place is too steep for a house that looks uphill. What is below it is only a higher base.
        int least = _around.Homes.Length == 0 ? 0 : theme switch { IslandTheme.Village or IslandTheme.City => 5, _ => 2 };
        for (int tries = 0; tries < (_crafted ? 900 : 240) && _houses < least; tries++)
        {
            var at = Mid + _dice.InDisc(_full - 4.5f);
            var up = new Vector2(_ground(at.X + 1f, at.Y) - _ground(at.X - 1f, at.Y), _ground(at.X, at.Y + 1f) - _ground(at.X, at.Y - 1f));
            _steep = tries > 40;
            if (_hut?.Invoke(at) != true && (_hut == null || !_crafted))
                // On the smallest islands there is only room for small ones.
                TryHouse(tries > 240 ? HouseRule.Cottage with { Wide = (4.2f, 5f), Deep = (4f, 4.6f), Wing = 0f, Porch = 0f } : tries > 80 ? HouseRule.Cottage : _around.Homes[0], Theirs(), half => new Plot(at, half, up.Length() > 0.1f ? AngleOf(up) : ToMiddle(at)), tries > 240 ? 0.4f : 1f);
        }
        _steep = false;

        Tend();
        // Two things over and over, in groups that are all laid out in the same way
        var first = _around.Motifs[0];
        var second = _around.Motifs[_around.Motifs.Length > 1 ? 1 + _dice.Next(_around.Motifs.Length - 1) : 0];
        bool rows = _dice.Next(2) == 0;
        float free = 1f - _room * _room / (_full * _full);
        // What a place lives on fills the land in parcels instead, see Country.
        bool country = _crafted && _decay <= 0.3f && CountryOf(theme).Length > 0;
        for (int i = (int)(free * _full * (country ? 0.06f : 0.18f)); i > 0; i--)
        {
            // Where there is most room left
            var at = Enumerable.Range(0, 6).Select(_ => Mid + _dice.InDisc(_full - 5f)).MaxBy(p => MathF.Min(Vector2.Distance(p, Center), _plots.Count == 0 ? 99f : _plots.Min(o => o.DistanceTo(p)) * 2f));
            Put(i % 3 == 0 ? second : first, at, rows);
        }
    }

    private Style Theirs() => _theirs?.Invoke() ?? _style;

    /// <summary>One group of something.</summary>
    /// <param name="rows">Whether it stands in rows along the grain of the island, rather than around a middle.</param>
    private void Put(Motif what, Vector2 at, bool rows)
    {
        var stone = _style.InStone;
        float grain = _lay!.Grain;
        // Where the one with this number belongs, and which way it looks
        (Vector2 At, float Yaw) Spot(int number, int many, float apart)
        {
            if (rows)
            {
                int wide = (int)MathF.Ceiling(MathF.Sqrt(many * 1.5f));
                Vector2 ahead = Toward(grain), aside = new(ahead.Y, -ahead.X);
                return (at + aside * ((number % wide - (wide - 1) / 2f) * apart) - ahead * ((number / wide) * apart), grain);
            }
            float angle = grain + number * MathF.Tau / many;
            return (at + Toward(angle) * MathF.Max(apart * many / MathF.Tau, apart * 0.6f), angle + MathF.PI);
        }
        void All(int many, float apart, Action<int, Vector2, float> put)
        {
            for (int i = 0; i < many; i++)
                if (Spot(i, many, apart) is var (spot, yaw))
                    put(i, spot, yaw);
        }
        // Whatever is lying around never lies quite straight.
        void Lie(int many, float apart, float least, float most, Func<Style>? style, params Kit[] kits)
        {
            // These lie on the ground as it is.
            _small = 3.4f;
            All(many, apart, (_, spot, yaw) => TrySet(kits[_dice.Next(kits.Length)], spot + _dice.InDisc(apart * 0.2f), yaw + _dice.Between(-0.3f, 0.3f), _dice.Between(least, most), 0.4f, style?.Invoke()));
            _small = _usual;
        }
        void Build(int many, float apart, Vector2 half, Action<Mason> build) => All(many, apart, (_, spot, yaw) =>
        {
            if (Take(new Plot(spot, half, yaw), 0.5f))
                build(On(_plots[^1]));
        });
        void Plant(int many, float apart, float off) => All(many, apart, (_, spot, _) =>
        {
            spot += _dice.InDisc(off);
            spot = new Vector2(MathF.Round(spot.X * 4f) / 4f, MathF.Round(spot.Y * 4f) / 4f);
            if (Take(new Plot(spot, new Vector2(0.6f), 0f), 0.9f))
                _trees.Add(spot);
        });

        switch (what)
        {
            case Motif.Homes:
                // Two or three that look at each other
                All(2 + _dice.Next(2), 11f, (i, spot, yaw) =>
                {
                    if (_hut != null)
                        _hut(spot);
                    else if (_around.Homes.Length > 0 && TryHouse(_around.Homes[i % _around.Homes.Length], Theirs(), half => new Plot(spot, half, yaw), 1.5f) && _lay.Lanes && !_crafted)
                        Lane(_homes[^1].Plot);
                });
                break;
            case Motif.Tents:
                if (Take(new Plot(at, new Vector2(1f), 0f), 1f))
                    Fire(at, 1f);
                for (int i = 0, many = 2 + _dice.Next(2); i < many; i++)
                    if (Toward(grain + i * MathF.Tau / many) is var way)
                        TentAt(at + way * 6.2f, AngleOf(-way), _dice.Between(2.6f, 3.2f));
                break;
            case Motif.Watch: TrySet(Kit.Watchtower, at, ToMiddle(at) + MathF.PI, 1f, 1f); break;
            case Motif.Grove: Plant(7, 3.4f, 2.2f); break;
            case Motif.Rows: rows = true; Plant(12, 3.6f, 0f); break;
            case Motif.Fields:
                rows = true;
                Build(2 + _dice.Next(2), 7.6f, new Vector2(3.4f, 3f), m => Goods.Field(m, 6.8f, 6f, _style, _withered));
                break;
            case Motif.Pasture:
                var pen = new Vector2(_dice.Between(4f, 5.5f), _dice.Between(3.5f, 4.5f));
                if (Take(new Plot(at, pen, grain), 1f))
                {
                    var m = On(_plots[^1]);
                    Goods.Pen(m, pen.X * 2f, pen.Y * 2f, _style);
                    Goods.Haystack(m.Within(pen.X * 0.45f, 0f, -pen.Y * 0.4f));
                }
                break;
            case Motif.Hives: Lie(5, 2.4f, 0.9f, 1.15f, null, Kit.Hive); break;
            case Motif.Vines:
                Vector2 on = Toward(grain), by = new(on.Y, -on.X);
                for (int i = 0; i < 12; i++)
                    TrySet(Kit.Vines, at + by * ((i % 3 - 1) * 3.05f) - on * (i / 3 * 2.4f), grain, 1f, 0f);
                break;
            case Motif.Beds: Build(4, 4.2f, new Vector2(1.7f, 0.9f), m => Goods.Flowers(m, 3.4f, 1.8f, _style, _hue)); break;
            case Motif.Topiary: Build(5, 3f, new Vector2(0.8f), m => Bush(m, _style)); break;
            case Motif.Columns: Build(1 + _dice.Next(2), 5f, new Vector2(4.5f, 1f), m => Arcade(m, stone)); break;
            case Motif.Statues: Build(2, 5f, new Vector2(1.2f), m => Goods.Statue(m, stone)); break;
            case Motif.Obelisks: Build(2, 5f, new Vector2(1f), m => Obelisk(m, stone)); break;
            case Motif.Stones: Lie(5, 3.4f, 0.6f, 1.1f, () => stone, Kit.Menhir); break;
            case Motif.Graves: rows = true; Lie(8, 2.1f, 0.9f, 1.1f, () => stone, Kit.Tombstone); break;
            case Motif.Lanterns: Lie(5, 3.2f, 0.9f, 1.2f, () => stone, Kit.StoneLamp); break;
            case Motif.Gates:
                // One behind the other, on the way to the middle
                float to = ToMiddle(at);
                for (int i = 0; i < 4; i++)
                    TrySet(Kit.Torii, at + Toward(to) * (i - 1.5f) * 2.6f, to, 1f, 0.2f);
                break;
            case Motif.Stores:
                All(4, 3.4f, (i, spot, yaw) =>
                {
                    if (Take(new Plot(spot, i == 0 ? new Vector2(1f, 2.7f) : new Vector2(1f, 0.6f), yaw), 0.3f) && On(_plots[^1]) is var m)
                        if (i == 0)
                            Goods.Cart(m, _style);
                        else
                            Goods.Crates(m, _style, i % 2 == 0);
                });
                break;
            case Motif.Skiffs: rows = true; Lie(3, 6.6f, 0.9f, 1.05f, null, Kit.Skiff); break;
            case Motif.Logs: Lie(5, 4.4f, 0.8f, 1f, null, Kit.Logs, Kit.Stump, Kit.Stump); break;
            case Motif.Ore: Lie(4, 3.8f, 0.7f, 1.2f, null, Kit.Ore, Kit.Ore, Kit.Minecart); break;
            case Motif.Blocks: Lie(6, 2.8f, 0.9f, 1.6f, () => stone, Kit.Blocks); break;
            case Motif.Swords: Lie(5, 3f, 0.8f, 1.2f, null, Kit.Swords); break;
            case Motif.Cages: Lie(3, 4.6f, 0.9f, 1.1f, null, Kit.Cage); break;
            case Motif.Toadstools: Lie(6, 3.2f, 0.7f, 2.4f, () => _style.Next(ref _dice), Kit.Toadstool); break;
            case Motif.Ice: Lie(5, 2.2f, 0.7f, 2f, () => _style with { Accent = new Vector3(0.6f, 1.1f, 1.7f) }, Kit.Crystal); break;
            case Motif.Bones: Lie(4, 4.4f, 0.7f, 1.3f, null, Kit.Bone, Kit.Bone, Kit.Ribs); break;
            case Motif.Mugs: Lie(3, 5f, 1.2f, 2.2f, null, Kit.Mug, Kit.Candle, Kit.Book); break;
            case Motif.Books: Lie(4, 3.6f, 0.8f, 1.5f, () => _style.Next(ref _dice), Kit.Book, Kit.Book, Kit.Bookcase); break;
            case Motif.Pieces:
                var side = _dice.Next(2) == 0 ? new Vector3(1.6f, 1.5f, 1.3f) : new Vector3(0.4f, 0.36f, 0.4f);
                Lie(5, 2.6f, 1f, 1.5f, () => _style with { Rock = side }, Kit.Pawn, Kit.Pawn, Kit.Rook, Kit.Bishop, Kit.Knight);
                break;
            case Motif.Toys: Lie(5, 3f, 1f, 2f, Bright, Kit.Block, Kit.Ball, Kit.Duck); break;
            case Motif.Nests: Lie(2, 6.5f, 0.7f, 1.1f, null, Kit.Nest); break;
            case Motif.Sweets: Lie(6, 2.4f, 0.9f, 2f, Bright, Kit.Lollipop, Kit.Gumdrop, Kit.CandyCane); break;
            case Motif.Flasks: Lie(4, 3f, 0.7f, 1.1f, Bright, Kit.Flask, Kit.Cauldron); break;
            case Motif.Gears: Lie(4, 3.4f, 0.7f, 1.3f, null, Kit.Gear); break;
            case Motif.Figures: Lie(5, 1.8f, 1f, 1f, () => stone, Kit.Figure); break;
        }
    }

    /// <summary>Which flowers grow around this one.</summary>
    private float _hue;

    private void TentAt(Vector2 at, float yaw, float reach)
    {
        var plot = new Plot(at, new Vector2(reach * 1.08f), yaw);
        var door = new Plot(at + Toward(yaw) * (reach * 1.08f + 0.7f), new Vector2(0.9f, 0.65f), yaw);
        if (_plots.Exists(p => p.Meets(door, 0f)) || !Take(plot, 0.6f))
            return;
        _ways.Add(door);
        Tent.Round(On(plot), reach, Bright(), chest: false);
        _houses++;
    }
}
