using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>
/// Small scenes that tell of someone: a picnic, a boat that never got finished, a grave under a tree. Each was thought out as a whole. The
/// seed only decides which of them an island has, and where.
/// </summary>
public sealed partial class TownPlan
{
    /// <summary>Rim: at the edge, looking out. Road: beside a way.</summary>
    private enum Spot : byte { Any, Rim, Road }

    /// <param name="Lived">Whether people must live there. Otherwise it is also found where everyone left.</param>
    private sealed record Scene(Vector2 Half, Spot Spot, bool Lived, Action<TownPlan, Patch> Build);

    private static readonly Dictionary<string, Scene> Scenes = new()
    {
        ["picnic"] = new(new(2.9f, 2.5f), Spot.Any, true, (_, s) =>
        {
            s.Tree(-2.1f, -1.7f);
            s.Put(Kit.Picnic, 0.3f, 0.2f, 0.15f);
            s.Put(Kit.Ball, 2.2f, -1.4f, 0f, 0.35f);
            s.Put(Kit.Shrub, 2.2f, 1.8f);
        }),
        ["cards"] = new(new(2.3f, 2f), Spot.Any, true, (p, s) =>
        {
            s.Put(Kit.Cards, 0f, 0f);
            Goods.Lamp(s.At(1.7f, -1.4f, -0.8f), p._style);
            Goods.Barrel(s.At(-1.6f, -1.3f), 0f, 0f, p._style);
        }),
        ["boat"] = new(new(3.4f, 3.7f), Spot.Any, true, (p, s) =>
        {
            s.Put(Kit.Keel, 0.4f, 0f);
            Goods.Woodpile(s.At(2.6f, -2f, MathF.PI / 2f), p._style);
            s.Put(Kit.Pails, 2.5f, 1.2f, 1f);
        }),
        ["washing"] = new(new(3f, 1.9f), Spot.Any, true, (_, s) =>
        {
            s.Put(Kit.Washline, 0f, -0.7f);
            s.Put(Kit.Tub, 1f, 0.9f, 0.3f, 0.9f);
            s.Put(Kit.Pails, -0.9f, 0.9f, 1.1f);
        }),
        ["woodcutter"] = new(new(3.3f, 2.9f), Spot.Any, true, (p, s) =>
        {
            s.Put(Kit.Logs, -0.6f, -1.3f, 0.05f, 0.8f);
            s.Put(Kit.Stump, 0.3f, 1.2f);
            Goods.Woodpile(s.At(2.4f, 0.2f, 1.4f), p._style);
            s.Put(Kit.Barrow, -1.9f, 1.4f, 1.9f);
        }),
        ["painter"] = new(new(1.7f, 1.8f), Spot.Rim, true, (_, s) =>
        {
            // The painter sits with their back to the island and looks past the picture.
            s.Put(Kit.Easel, 0f, 0.5f, MathF.PI);
            s.Put(Kit.Shrub, -1.2f, 1.2f);
        }),
        ["cart"] = new(new(2.7f, 3f), Spot.Road, false, (p, s) =>
        {
            // One of its wheels gave way, and half of what was on it rolled off.
            s.Lay(Kit.Cart, -0.7f, 0f, 0.2f, -0.24f, new(1.7f, 1.1f, 2.4f), 0.12f);
            s.Put(Kit.Sacks, 1.2f, 0.2f, 0.8f);
            s.Lay(Kit.Barrel, 1.3f, 1.8f, 0.5f, MathF.PI / 2f, new(0.8f, 0.6f, 0.6f), 0.31f);
            s.Lay(Kit.Crate, 1.7f, -1.3f, 0.7f, 0.25f, new(0.7f, 0.6f, 0.7f), -0.05f);
            s.Put(Kit.Pumpkins, 0.7f, -2f, 1f, 0.8f);
        }),
        ["fishers"] = new(new(2.4f, 1.8f), Spot.Rim, true, (p, s) =>
        {
            s.Put(Kit.Fishrack, -0.6f, -0.9f, 0.1f);
            s.Put(Kit.Pails, 1.4f, 0.4f, 0.6f);
            Goods.Barrel(s.At(1.8f, -1f), 0f, 0f, p._style);
            s.Put(Kit.Stump, 0.2f, 1f, 0f, 0.6f);
        }),
        ["lovers"] = new(new(2.1f, 1.9f), Spot.Rim, false, (_, s) =>
        {
            s.Tree(0f, -1.3f);
            s.Put(Kit.Bench, 0f, 0.2f);
            s.Put(Kit.Shrub, -1.5f, 0.1f, 1f);
            s.Put(Kit.Shrub, 1.5f, 0.1f, 2f, 0.85f);
        }),
        ["play"] = new(new(3.1f, 2.2f), Spot.Any, true, (_, s) =>
        {
            s.Put(Kit.Swing, -1.4f, -0.6f);
            s.Put(Kit.Hopscotch, 1.7f, 0f, 0.1f);
            s.Put(Kit.Block, -2.2f, 1.6f, 0.5f, 0.45f);
            s.Put(Kit.Block, -1.6f, 1.7f, 0.1f, 0.35f);
        }),
        ["fire"] = new(new(2.9f, 2.9f), Spot.Any, false, (p, s) =>
        {
            s.Fire(0f, 0f, 0.9f);
            foreach (float a in (ReadOnlySpan<float>)[0.4f, 2.3f, 4.3f])
                s.At(MathF.Sin(a) * 1.9f, MathF.Cos(a) * 1.9f, a).Show(Kit.Log, p._style).Box(0f, 0f, 0f, 1.7f, 0.42f, 0.4f, Stuff.Timber, p._style.Wood);
            s.Put(Kit.Pails, 2.1f, -1.2f, 0.4f, 0.9f);
        }),
        ["archers"] = new(new(1.7f, 5.4f), Spot.Any, true, (p, s) =>
        {
            s.Put(Kit.Target, 0f, -4.4f);
            Goods.Haystack(s.At(1.2f, -4.4f));
            s.At(0f, 4.3f).Show(Kit.Log, p._style).Box(0f, 0f, 0f, 1.7f, 0.42f, 0.4f, Stuff.Timber, p._style.Wood);
            Goods.Barrel(s.At(-1.2f, 4.4f), 0f, 0f, p._style);
        }),
        ["potter"] = new(new(2.4f, 2.1f), Spot.Any, true, (p, s) =>
        {
            s.Put(Kit.Kiln, -0.5f, -0.6f);
            Goods.Woodpile(s.At(-1.2f, 1.5f, 0.1f), p._style);
            s.Put(Kit.Pails, 1.4f, 1.4f, 0.8f, 0.9f);
        }),
        ["stars"] = new(new(2.1f, 2.1f), Spot.Rim, false, (p, s) =>
        {
            s.Disc(0f, 0f, 1.7f);
            s.At(0f, 0.2f).Show(Kit.Telescope, p._style, size: new Vector3(0.62f)).Box(0f, 0f, 0f, 0.8f, 1.6f, 0.8f, Stuff.Timber, p._style.Wood);
            s.Put(Kit.Stump, -1.2f, -0.6f, 0f, 0.6f);
        }),
        ["tea"] = new(new(2.3f, 1.8f), Spot.Any, true, (p, s) =>
        {
            s.Put(Kit.Teaparty, 0f, 0.2f);
            for (int i = -1; i <= 1; i += 2)
                s.Put(Kit.Shrub, i * 1.7f, -1.2f, i);
            s.Put(Kit.Pots, 0f, -1.3f);
        }),
        ["birds"] = new(new(3f, 3f), Spot.Any, false, (_, s) =>
        {
            s.Disc(0f, 0f, 1.5f);
            s.Put(Kit.Birdbath, 0f, 0f);
            for (int i = 0; i < 4; i++)
                s.Flowers(MathF.Sin(i * MathF.PI / 2f) * 2.2f, MathF.Cos(i * MathF.PI / 2f) * 2.2f, 2f, 0.9f, i * MathF.PI / 2f);
            s.Put(Kit.Bench, 2f, 2f, MathF.PI * 1.25f, 0.9f);
        }),
        ["hay"] = new(new(2.7f, 2f), Spot.Any, true, (_, s) =>
        {
            Goods.Haystack(s.At(-0.9f, -0.4f));
            s.Put(Kit.Barrow, 1.3f, 0.6f, 2.2f);
            s.Put(Kit.Sacks, 1.6f, -1.2f, 0.4f);
        }),
        ["bees"] = new(new(2.7f, 1.9f), Spot.Any, true, (_, s) =>
        {
            for (int i = -1; i <= 1; i++)
                s.Put(Kit.Hive, i * 1.5f, -0.9f + 0.15f * i * i, i * 0.2f);
            s.Flowers(-0.9f, 1f, 2.6f, 0.9f);
            s.Put(Kit.Bench, 1.7f, 0.9f, MathF.PI, 0.9f);
        }),
        ["grave"] = new(new(1.8f, 1.8f), Spot.Rim, false, (p, s) =>
        {
            s.Tree(-1f, -1.1f);
            s.Put(Kit.Tombstone, 0.3f, -0.2f, 0f, 1f, p._style.InStone);
            s.Flowers(0.3f, 0.75f, 1f, 1.2f);
        }),
        ["statue"] = new(new(3f, 2f), Spot.Any, false, (p, s) =>
        {
            // It once stood upright.
            s.Lay(Kit.Statue, 2.3f, 0f, 0.15f, 1.72f, new(0.1f, 0.1f, 0.1f), 1f, 0.8f, p._style.InStone);
            s.At(0.3f, 0f, 0.15f).Box(0f, 0f, 0f, 3.4f, 1.1f, 1.3f, Stuff.Stone, drawn: false);
            s.Put(Kit.Blocks, -2.1f, 1.2f, 0.6f, 0.7f, p._style.InStone);
            s.Put(Kit.Shrub, 0.9f, 1.4f, 0.4f);
            s.Put(Kit.Shrub, -1.5f, -1.4f, 1.4f, 0.8f);
        }),
        ["dig"] = new(new(2.7f, 2.1f), Spot.Any, false, (p, s) =>
        {
            s.Put(Kit.Dig, -0.3f, 0f);
            s.Prize(-1.7f, -1.3f, 0.5f);
            s.Put(Kit.Pails, 1.6f, 1.3f, 0.3f, 0.85f);
        }),
        ["swords"] = new(new(1.9f, 1.7f), Spot.Any, false, (p, s) =>
        {
            s.Put(Kit.Swords, 0f, 0f, 0f, 1f);
            s.Put(Kit.Blocks, -1f, -0.9f, 0.5f, 0.55f, p._style.InStone);
            s.Flowers(0f, 1.2f, 1.6f, 0.6f);
        }),
        ["stones"] = new(new(2.5f, 2.3f), Spot.Any, false, (p, s) =>
        {
            foreach (var (x, z, size, roll) in (ReadOnlySpan<(float, float, float, float)>)[(-1.4f, -1f, 0.55f, 0.12f), (0.2f, -1.5f, 0.7f, -0.06f), (1.6f, -0.7f, 0.48f, 0.2f)])
                s.Lay(Kit.Menhir, x, z, 0.2f * x, roll, new(1.2f * size, 4f * size, 0.8f * size), 0f, size, p._style.InStone);
            s.Put(Kit.Shrub, 0.2f, 0.9f);
        }),
        ["ring"] = new(new(2.2f, 2.2f), Spot.Any, false, (p, s) =>
        {
            for (int i = 0; i < 9; i++)
                if (i != 4 && i * MathF.Tau / 9f is var a)
                    s.Put(Kit.Toadstool, MathF.Sin(a) * 1.6f, MathF.Cos(a) * 1.6f, a, 0.26f + 0.07f * (i * 5 % 4));
            s.Put(Kit.Stump, 0f, 0f, 0f, 0.7f);
        }),
        ["wreck"] = new(new(3f, 3.3f), Spot.Any, false, (p, s) =>
        {
            s.Lay(Kit.Skiff, 0f, 0f, 0.3f, 0.5f, new(2f, 0.9f, 5f), 0.25f, 0.85f);
            s.Lay(Kit.Crate, 2.3f, 1f, 0.4f, 0.3f, new(0.7f, 0.6f, 0.7f), -0.08f);
            s.Put(Kit.Shrub, -2.1f, -1.6f);
        }),
        ["gate"] = new(new(3.2f, 1.9f), Spot.Any, false, (p, s) =>
        {
            // All that is left of a garden
            s.Put(Kit.GardenGate, 0f, 0f);
            for (int i = -1; i <= 1; i += 2)
            {
                s.Put(Kit.Drywall, i * 2f, 0f, 0f, 1f, p._style.InStone);
                s.Put(Kit.Shrub, i * 1.5f, -1.1f, i);
            }
            s.Put(Kit.Bench, 0f, -1.5f);
        }),
        ["saddler"] = new(new(2.3f, 1.8f), Spot.Road, true, (p, s) =>
        {
            s.Put(Kit.Trough, -0.7f, -0.8f);
            s.Put(Kit.Sacks, 1.4f, -0.7f, 0.5f);
            s.Put(Kit.Signpost, 1.2f, 0.9f, 0.6f);
        }),
        ["grinder"] = new(new(2f, 1.7f), Spot.Road, true, (p, s) =>
        {
            s.Put(Kit.Grindstone, -0.6f, 0f, 0.3f);
            s.Put(Kit.Swords, 1f, -0.7f, 0.2f, 0.7f);
            Goods.Barrel(s.At(-1.5f, -1f), 0f, 0f, p._style);
        }),
    };

    /// <summary>What fits a place. Most have everything that people do everywhere. A few are of another world, and only have what belongs there.</summary>
    private static string[] ScenesOf(IslandTheme theme) => theme switch
    {
        IslandTheme.Mushrooms => ["ring", "tea", "picnic", "ring", "birds"],
        IslandTheme.Toys => ["play", "tea", "picnic", "cards"],
        IslandTheme.Sweets => ["tea", "picnic", "play"],
        IslandTheme.Igloos => ["fishers", "fire", "stars"],
        IslandTheme.Boneyard => ["dig", "fire", "swords", "cart"],
        IslandTheme.Nests => ["fire", "dig", "lovers", "stones"],
        IslandTheme.Giants => ["picnic", "cards", "fire", "washing"],
        IslandTheme.Chess => ["cards", "tea", "lovers", "birds"],
        IslandTheme.Wreck => ["wreck", "fire", "dig", "fishers", "boat"],
        IslandTheme.Battlefield => ["swords", "grave", "cart", "fire", "swords"],
        IslandTheme.Petrified => ["statue", "gate", "lovers", "cards", "washing"],
        IslandTheme.Ruins or IslandTheme.Henge or IslandTheme.Spiral or IslandTheme.Pyramid => ["statue", "stones", "dig", "gate", "fire", "lovers", "stars"],
        IslandTheme.Graveyard => ["grave", "lovers", "gate", "statue", "birds"],
        IslandTheme.Harbor => ["boat", "fishers", "wreck", "cards", "lovers", "washing", "stars"],
        IslandTheme.Palace or IslandTheme.Baths or IslandTheme.Garden or IslandTheme.Theatre => ["birds", "lovers", "painter", "tea", "stars", "gate", "picnic"],
        IslandTheme.Castle or IslandTheme.Fortress or IslandTheme.Stockade or IslandTheme.Prison => ["archers", "grinder", "cart", "cards", "fire", "grave", "saddler"],
        IslandTheme.Temple or IslandTheme.Monastery or IslandTheme.Shrine or IslandTheme.Academy or IslandTheme.Archive or IslandTheme.Alchemy => ["birds", "stars", "lovers", "painter", "bees", "statue", "gate", "stones"],
        IslandTheme.Camp or IslandTheme.Fair or IslandTheme.Bazaar or IslandTheme.Arena => ["cards", "fire", "archers", "grinder", "cart", "potter", "saddler"],
        IslandTheme.Mine or IslandTheme.Quarry or IslandTheme.Foundry or IslandTheme.Sawmill or IslandTheme.Clockwork => ["woodcutter", "cart", "cards", "washing", "fire", "potter", "grinder"],
        _ => ["picnic", "cards", "boat", "washing", "woodcutter", "painter", "cart", "fishers", "lovers", "play", "archers", "potter", "stars", "tea", "birds", "hay", "bees", "grave", "gate", "saddler", "ring"],
    };

    /// <summary>Puts small scenes wherever there is still room.</summary>
    private void Tell(IslandFolk folk)
    {
        if (!_crafted || _theme is IslandTheme.Labyrinth or IslandTheme.Lone)
            return;
        var due = ScenesOf(_theme).Distinct().Where(s => folk != IslandFolk.Nobody || !Scenes[s].Lived).ToList();
        int left = Math.Clamp((int)(_full * 0.17f), 3, 9);
        while (left > 0 && due.Count > 0)
        {
            int pick = _dice.Next(due.Count);
            var scene = Scenes[due[pick]];
            due.RemoveAt(pick);
            for (int tries = 0; tries < 45; tries++)
            {
                Vector2 at;
                float yaw;
                if (scene.Spot == Spot.Rim)
                {
                    float angle = _dice.Between(0f, MathF.Tau);
                    (at, yaw) = (Mid + Toward(angle) * (_full - scene.Half.Length() - 0.6f - tries * 0.05f), angle);
                }
                else if (scene.Spot == Spot.Road && _roads.Count > 0 && tries < 35)
                {
                    var (a, b, wide) = _roads[_dice.Next(_roads.Count)];
                    var way = Vector2.Normalize(b - a);
                    var aside = new Vector2(way.Y, -way.X) * (_dice.Next(2) * 2 - 1);
                    (at, yaw) = (Vector2.Lerp(a, b, _dice.Between(0f, 1f)) + aside * (wide / 2f + scene.Half.Y + 0.5f), AngleOf(-aside));
                }
                else
                {
                    at = Mid + _dice.InDisc(_full - 2f);
                    // It looks at whoever comes along the closest way.
                    yaw = _roads.Count == 0 ? ToMiddle(at) : AngleOf(_roads.Select(r => Closest(r.From, r.To, at)).MinBy(p => Vector2.DistanceSquared(p, at)) - at + new Vector2(0.001f));
                    yaw += _dice.Between(-0.3f, 0.3f);
                }
                var plot = new Plot(at, scene.Half, yaw);
                if (Survey(plot) is var (low, high) && high - low > 1.1f || !Free(plot, 0.5f))
                    continue;
                _plots.Add(plot);
                _soft.Add(plot);
                scene.Build(this, new Patch(this, plot));
                left--;
                break;
            }
        }
    }

    /// <summary>Something to see where a road would otherwise end in nothing, and lamps where people arrive.</summary>
    private void Ends()
    {
        if (!_crafted || _decay > 0.3f)
            return;
        var stone = _style.InStone;
        foreach (var (a, b, wide) in _roads.ToList())
            foreach (var (end, before) in (ReadOnlySpan<(Vector2, Vector2)>)[(a, b), (b, a)])
            {
                if (wide < 2f || Vector2.Distance(end, _landing) < 8f || _squares.Exists(s => Vector2.Distance(s.At, end) < s.Radius + 2f) || _plots.Exists(p => !_soft.Contains(p) && p.DistanceTo(end) < 1.4f))
                    continue;
                if (_roads.Count(r => Vector2.Distance(Closest(r.From, r.To, end), end) < 1.5f) > 1)
                    continue;
                var ahead = Vector2.Normalize(end - before);
                Ring(end, wide * 0.62f, Stuff.Cobbles, stone.Rock);
                var kit = _dice.Next(4) switch { 0 => Kit.Signpost, 1 => Kit.Birdbath, 2 => Kit.StoneLamp, _ => Kit.Bench };
                TrySet(kit, end + ahead * (wide * 0.62f + 0.6f), AngleOf(-ahead), 1f, -0.4f, kit == Kit.Bench || kit == Kit.Signpost ? _style : stone);
            }
        Doorstep();
        var way = Vector2.Normalize(Center - _landing + new Vector2(0.001f));
        var aside1 = new Vector2(way.Y, -way.X);
        const float round = Sim.Locomotion.WindRadius + 1.1f;
        for (int s = -1; s <= 1; s += 2)
        {
            var at = _landing + (way * 0.75f + aside1 * s * 0.66f) * round;
            if (Take(new Plot(at, new Vector2(0.2f), 0f), 0f))
                Goods.Lamp(On(new Plot(at, default, AngleOf(_landing - at)), 0f), _style);
        }
        TrySet(Kit.Signpost, _landing + (way * 0.4f - aside1 * 0.95f) * (round + 0.4f), AngleOf(-way), 1f, 0f);
    }

    /// <summary>A round floor with an edge of darker stone.</summary>
    private void Ring(Vector2 at, float radius, Stuff stuff, Vector3 tint, float hole = 0f)
    {
        Drape(at, radius * 2f + 0.5f, radius * 2f + 0.5f, 0f, Stuff.Carved, tint * 0.72f, 0.028f, round: true, hole: radius * 2f - 0.05f);
        Drape(at, radius * 2f, radius * 2f, 0f, stuff, tint, 0.07f, round: true, hole: hole);
    }
}
