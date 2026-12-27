using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// What stands on campfires. It is kept as the contents of the fire: first the pot, whose wear is how much water is in it,
/// and then each ingredient by itself, whose wear is for how many tenths of a second it has cooked, or what is left to serve.
/// </summary>
public sealed partial class WorldObjects
{
    /// <summary>How often things cook on, in ticks. That is half a second.</summary>
    private const uint SimmerEvery = SimConfig.TickRate / 2;
    private const uint SavePotsEvery = 10 * SimConfig.TickRate;
    /// <summary>How far from the middle of a fire something that is thrown at it still falls into the pot, and how high above the ground.</summary>
    private const float CatchReach = 0.75f, CatchHeight = 1.1f;

    /// <summary>Knows how things cook. Null without cooking.</summary>
    internal Kitchen? Kitchen { get; private set; }

    private readonly HashSet<uint> _pots = [];

    /// <summary>Lets things cook, also on the fires from before the server started.</summary>
    internal void StartCooking(Kitchen kitchen)
    {
        Kitchen = kitchen;
        foreach (var item in _items.Values)
            if (item is { Kind: ObjectKind.Campfire, Contents.Length: > 0 })
            {
                _pots.Add(item.Id);
                item.Shown = Look(item);
            }
    }

    /// <summary>What is on a fire, or null if there is no such fire.</summary>
    internal IReadOnlyList<ItemStack>? PotOn(uint id) => _items.TryGetValue(id, out var item) && item.Kind == ObjectKind.Campfire ? item.Contents : null;

    internal void SetPot(uint id, ItemStack[] contents)
    {
        var fire = _items[id];
        fire.Contents = contents;
        fire.Boiled = contents.Length == 0 ? 0 : fire.Boiled;
        if (contents.Length > 0)
            _pots.Add(id);
        else
            _pots.Remove(id);
        fire.Shown = Look(fire);
        _unsaved.Add(id);
        _loaded.Add(id);
    }

    private static bool Served(ItemStack[] contents) => contents.Length > 1 && contents[1].Meal != default;

    private List<(ItemKind Kind, int Tenths)> FoodsIn(ItemStack[] contents) => [.. contents.Skip(1).Select(c => (_data.Items[c.Item], (int)c.Wear))];

    internal (Meal Meal, int Portions) ServeFrom(uint id) => _items[id].Contents is var all ? Kitchen!.Serve(_data.Items[all[0].Item].Vessel!, all[0].Wear, FoodsIn(all)) : default;

    /// <summary>What everyone can see of it.</summary>
    private PotView? Look(Item fire)
    {
        if (fire.Contents is not { Length: > 0 } all || Kitchen == null || _data.Items[all[0].Item].Vessel is not { } vessel)
            return null;
        if (Served(all))
            return new PotView(all[0].Item, all[0].Wear, Smell.None, [], all[1]);
        var foods = FoodsIn(all);
        return new PotView(all[0].Item, all[0].Wear, foods.Count == 0 ? Smell.None : Kitchen.SmellOf(vessel, all[0].Wear, foods), [.. foods.Select(f => (f.Kind.Index, Kitchen.StageOf(f.Kind, f.Tenths)))], default);
    }

    private static bool SameLook(PotView? a, PotView? b) => a == b || a != null && b != null && a.Vessel == b.Vessel && a.Sips == b.Sips && a.Smell == b.Smell && a.Ready == b.Ready && a.In.SequenceEqual(b.In);

    /// <summary>Lets everything on a burning fire cook on.</summary>
    private void Simmer()
    {
        if (Kitchen == null || _data.Cooking is not { } rules)
            return;
        foreach (uint id in _pots)
        {
            // Not all in the same tick
            if ((_tick + id) % SimmerEvery != 0)
                continue;
            var fire = _items[id];
            var all = fire.Contents;
            if (all.Length < 2 || Served(all) || SecondsLeft(fire) <= 0)
                continue;
            var vessel = _data.Items[all[0].Item].Vessel!;
            int sips = all[0].Wear;
            for (int i = 1; i < all.Length; i++)
                all[i] = all[i] with { Wear = Kitchen.Simmer(_data.Items[all[i].Item], all[i].Wear, vessel, sips, 10 * (int)SimmerEvery / SimConfig.TickRate) };
            if (sips > 0 && (fire.Boiled += SimmerEvery / (float)SimConfig.TickRate) >= rules.SipSeconds)
                (all[0], fire.Boiled) = (all[0] with { Wear = (ushort)(sips - 1) }, 0f);
            if ((_tick + id) % SavePotsEvery == 0)
                _unsaved.Add(id);
            if (Look(fire) is var look && !SameLook(look, fire.Shown))
            {
                fire.Shown = look;
                _loaded.Add(id);
            }
        }
    }

    internal void SavePots() => _unsaved.UnionWith(_pots);

    /// <summary>
    /// What falls down when a fire is no longer there. Once anything in it is no longer raw, that is the meal it would have been,
    /// or nobody would lose anything by trying out what smells good together.
    /// </summary>
    private ItemStack[] SpillOf(Item fire)
    {
        var contents = fire.Contents;
        if (contents.Length == 0)
            return [];
        if (!Served(contents) && FoodsIn(contents).Any(f => Kitchen!.StageOf(f.Kind, f.Tenths) != Stage.Raw))
        {
            var (meal, portions) = ServeFrom(fire.Id);
            return [contents[0] with { Wear = 0 }, new ItemStack(_data.Cooking!.Makes.Index, (ushort)portions, Meal: meal)];
        }
        var all = new List<ItemStack> { contents[0] with { Wear = 0 } };
        foreach (var stack in contents.Skip(1))
            if (all.FindIndex(a => a.Item == stack.Item && a.Meal == default) is >= 0 and var same && stack.Meal == default)
                all[same] = all[same] with { Count = (ushort)(all[same].Count + stack.Count) };
            else
                all.Add(stack.Meal == default ? stack with { Wear = 0 } : stack);
        return [.. all];
    }

    /// <summary>Removes something. What was cooking on a fire lies there afterwards.</summary>
    internal void TakeApart(uint id)
    {
        if (!_items.TryGetValue(id, out var fire))
            return;
        ItemStack[] spilt = fire.Kind == ObjectKind.Campfire ? SpillOf(fire) : [];
        Remove(id);
        Became?.Invoke(id, 0);
        if (spilt.Length == 0)
            return;
        if (fire.Frame != 0)
            DropAboard(fire.Frame, fire.Local with { Position = fire.Local.Position + new Vector3(0f, DropShape.Height / 2f, 0f) }, spilt);
        else
            Drop(fire.Pose.Position + new Vector3(0f, 0.5f, 0f), spilt, default);
    }

    /// <summary>What someone can see in it in short, as <see cref="PotView.Seen"/>.</summary>
    internal int SeenIn(uint id) => _items.TryGetValue(id, out var fire) && fire.Shown is { } look ? look.Seen : -1;

    /// <summary>The fire with a pot that something which lands there falls into, or 0.</summary>
    internal uint PotAt(Vector3 at)
    {
        foreach (uint id in _pots)
            if (at - _items[id].Pose.Position is var off && new Vector2(off.X, off.Z).Length() < CatchReach && MathF.Abs(off.Y) < CatchHeight)
                return id;
        return 0;
    }

    /// <summary>Things that were thrown and are now right above a pot, each with that fire.</summary>
    internal List<(uint Thrown, uint Fire)> OverPots()
    {
        var all = new List<(uint, uint)>();
        if (_pots.Count == 0)
            return all;
        foreach (uint id in _moving)
            if (_items[id] is { Kind: ObjectKind.Drop, Contents.Length: 1 } thrown)
                foreach (uint fire in _pots)
                    if (thrown.Pose.Position - _items[fire].Pose.Position is var off && new Vector2(off.X, off.Z).Length() < CatchReach && off.Y is > 0f and < CatchHeight)
                    {
                        all.Add((id, fire));
                        break;
                    }
        return all;
    }
}
