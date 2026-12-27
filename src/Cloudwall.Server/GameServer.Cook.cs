using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// Cooking. A pot or pan is put on a campfire, whatever goes into it cooks from that moment on, and everyone can add to it or
/// take from it. There are no recipes: see <see cref="Kitchen"/>.
/// </summary>
public sealed partial class GameServer
{
    private bool _kitchenToSave;
    private ulong _kitchenSecret;

    private void StartKitchen(ulong saved)
    {
        if (_options.Data.Cooking is not { } rules || Objects == null)
            return;
        _kitchenSecret = saved != 0 ? saved : _options.KitchenSecret ?? Kitchen.NewSecret();
        _kitchenToSave = saved == 0;
        Objects.StartCooking(new Kitchen(_kitchenSecret, rules));
    }

    private ulong KitchenToSave()
    {
        // Only once, or there would always be something to save.
        ulong secret = _kitchenToSave ? _kitchenSecret : 0;
        _kitchenToSave = false;
        return secret;
    }

    /// <summary>Puts one thing from the pack on a fire or into its pot, or takes something off.</summary>
    private bool OnCook(ServerPlayer p, ref PacketReader r)
    {
        uint fire = r.UInt32();
        bool put = r.Bool();
        // Or else what they saw in the pot
        int slot = r.Byte();
        ushort item = put ? r.UInt16() : (ushort)0;
        if (!r.Complete)
            return false;
        if (Objects?.Kitchen == null || Objects.PotOn(fire) is not { } pot || Objects.IsProp(fire) || p.State.Burden != Burden.None || p.State.Swimming || p.State.Climbing
            || put && !Holds(p, slot, item) || Objects.PoseOf(fire) is not { } pose || !FireShape.InReach(pose, p.World, 0.5f) || !Sees(p, pose.Position + FireShape.Seen) || !MayCraft(p))
            return true;
        if (!put)
        {
            // Someone else may have been quicker, and what is served can't be undone.
            if (Objects.SeenIn(fire) == slot)
                TakeOff(p, fire, pot);
            return true;
        }
        var kind = _options.Data.Items[item];
        if (kind.Vessel != null)
        {
            if (pot.Count > 0)
                return true;
            Objects.SetPot(fire, [p.Pack.Take(slot, 1) with { Wear = 0 }]);
        }
        else if (pot.Count == 0 || _options.Data.Items[pot[0].Item].Vessel is not { } vessel)
            return true;
        else if (kind.Holds > 0)
        {
            if (pot[0].Wear >= vessel.Sips || p.Pack.All[slot].Wear >= kind.Holds || pot.Count > 1 && pot[1].Meal != default)
                return true;
            p.Pack.Sip(slot);
            Objects.SetPot(fire, [pot[0] with { Wear = (ushort)(pot[0].Wear + 1) }, .. pot.Skip(1)]);
        }
        else if (kind.Cook == null || RoomIn(pot) == 0)
            return true;
        else
        {
            p.Pack.Take(slot, 1);
            Objects.SetPot(fire, [.. pot, new ItemStack(item, 1)]);
        }
        PackChanged(p);
        return true;
    }

    /// <summary>How many more ingredients fit in. None while there is something left to serve.</summary>
    private int RoomIn(IReadOnlyList<ItemStack> pot) => pot.Count == 0 || pot.Count > 1 && pot[1].Meal != default ? 0 : _options.Data.Items[pot[0].Item].Vessel!.Most - (pot.Count - 1);

    private void TakeOff(ServerPlayer p, uint fire, IReadOnlyList<ItemStack> pot)
    {
        if (pot.Count == 0)
            return;
        if (pot.Count == 1)
        {
            Objects!.SetPot(fire, []);
            GiveOrDrop(p, pot[0] with { Wear = 0 });
            PackChanged(p);
            return;
        }
        // The first one to take some decides that it is done. The rest stays in the pot as it is then, for whoever comes.
        ItemStack ready;
        if (pot[1].Meal != default)
            ready = pot[1];
        else
        {
            var (meal, portions) = Objects!.ServeFrom(fire);
            ready = new ItemStack(_options.Data.Cooking!.Makes.Index, (ushort)portions, Meal: meal);
        }
        Objects!.SetPot(fire, ready.Count > 1 ? [pot[0] with { Wear = 0 }, ready with { Count = (ushort)(ready.Count - 1) }] : [pot[0] with { Wear = 0 }]);
        GiveOrDrop(p, ready with { Count = 1 });
        PackChanged(p);
    }

    /// <summary>Whatever someone throws into a pot is in it.</summary>
    private void CatchThrown()
    {
        if (Objects?.Kitchen == null)
            return;
        foreach (var (thrown, fire) in Objects.OverPots())
        {
            if (Objects.ContentsOf(thrown) is [var stack] && IntoPot(fire, stack) is var left && left.Count < stack.Count)
                Objects.SetContents(thrown, left.Count > 0 ? [left] : []);
        }
    }

    /// <summary>Puts as much as fits into the pot on a fire. Returns what is left.</summary>
    private ItemStack IntoPot(uint fire, ItemStack stack)
    {
        if (_options.Data.Items[stack.Item].Cook == null || Objects!.PotOn(fire) is not { } pot || Math.Min(RoomIn(pot), stack.Count) is not (> 0 and var count))
            return stack;
        Objects.SetPot(fire, [.. pot, .. Enumerable.Repeat(new ItemStack(stack.Item, 1), count)]);
        return stack with { Count = (ushort)(stack.Count - count) };
    }

    /// <summary>For testing: a meal as someone good might make it.</summary>
    private ItemStack SampleMeal()
    {
        var root = _options.Data.Items.First(i => i.Cook != null);
        var kitchen = Objects?.Kitchen ?? new Kitchen(1, _options.Data.Cooking!);
        return new ItemStack(_options.Data.Cooking!.Makes.Index, 1, Meal: kitchen.Serve(new VesselKind(4), 0, [.. Enumerable.Repeat((root, (int)(kitchen.SecondsOf(root) * 11f)), 3)]).Meal);
    }
}
