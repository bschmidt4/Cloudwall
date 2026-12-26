using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Packs and dropped things. An item is always in exactly one place, and every change happens within one
/// tick. Saves are taken between ticks, so they can never catch an item halfway.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>A little more than the client offers, because the player may have moved since.</summary>
    private const float PickUpReach = 4f;
    private const uint DropEveryTicks = 4;
    /// <summary>Allows dropping several stacks quickly, but not without end.</summary>
    private const uint DropBurstTicks = 30 * DropEveryTicks;

    private void LoadPack(ServerPlayer p, PlayerRecord? record)
    {
        var saved = record?.Pack ?? [];
        p.Pack = new Pack(_options.Data, saved.Select(s => s.Slot + 1).DefaultIfEmpty().Max());
        foreach (var s in saved)
            p.Pack.Restore(s.Slot, s.ToStack(_options.Data));
        p.SavedPack = saved;
        p.State.Slow = p.Pack.Slow;
        p.ShownHeld = HeldCode(p);
        LoadKnown(p, record);
    }

    /// <summary>Must be called after every change to a pack, in the same tick.</summary>
    private void PackChanged(ServerPlayer p)
    {
        p.LeftAMark = true;
        p.PackToSend = true;
        p.SavedPack = SavedStack.From(p.Pack.Slots, _options.Data);
        foreach (var stack in p.Pack.Slots)
            if (!stack.Empty)
                Learn(p, stack.Item);
    }

    private void SendPack(ServerPlayer p)
    {
        p.PackToSend = false;
        _writer.Begin(MessageType.Pack);
        p.Pack.Write(_writer);
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Whether the player still has in that slot what they thought they had.</summary>
    private static bool Holds(ServerPlayer p, int slot, ushort item)
    {
        if (slot < p.Pack.Slots.Count && p.Pack.Slots[slot] is { Empty: false } stack && stack.Item == item)
            return true;
        // Their view was out of date. Nothing is lost, so just show them how things are.
        p.PackToSend = true;
        return false;
    }

    private bool OnMoveItem(ServerPlayer p, ref PacketReader r)
    {
        int from = r.Byte(), to = r.Byte();
        ushort item = r.UInt16(), count = r.UInt16();
        if (!r.Complete)
            return false;
        if (Holds(p, from, item) && p.Pack.Move(from, to, count))
            PackChanged(p);
        return true;
    }

    private bool OnDropItem(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16(), count = r.UInt16();
        if (!r.Complete)
            return false;
        if (count == 0 || !Holds(p, slot, item))
            return true;
        if (Objects == null || p.State.Frame != 0 || Objects.Count >= MaxLooseObjects || p.NextDropTick > CurrentTick + DropBurstTicks)
        {
            p.PackToSend = true;
            return true;
        }
        p.NextDropTick = Math.Max(p.NextDropTick, CurrentTick) + DropEveryTicks;
        (float sin, float cos) = MathF.SinCos(p.State.Facing);
        var forward = new Vector3(-sin, 0f, -cos);
        // Not through a wall
        Vector3 ahead = forward * 0.7f;
        if (_collision.Sweep(p.World, ahead, out var wall))
            ahead = wall.Travel;
        var stack = p.Pack.Take(slot, count);
        Objects.Drop(p.World + ahead + new Vector3(0f, 0.9f, 0f), [stack], forward * 1.5f + new Vector3(0f, 1.5f, 0f));
        PackChanged(p);
        return true;
    }

    private bool OnPickUp(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        // Someone else may have been quicker, or it rolled away.
        if (Objects?.ContentsOf(id) is not { } contents || p.State.Frame != 0
            || Vector3.Distance(Objects.PoseOf(id)!.Value.Position, p.World + new Vector3(0f, 0.9f, 0f)) > PickUpReach || !SeesPart(p, id))
            return true;
        var left = new List<ItemStack>();
        bool any = false;
        foreach (var stack in contents)
        {
            int taken = p.Pack.Add(stack);
            any |= taken > 0;
            if (taken < stack.Count)
                left.Add(stack with { Count = (ushort)(stack.Count - taken) });
        }
        if (!any)
            return true;
        Objects.SetContents(id, [.. left]);
        PackChanged(p);
        return true;
    }

    private bool OnGiveItem(ServerPlayer p, ref PacketReader r)
    {
        ushort item = r.UInt16(), count = r.UInt16();
        if (!r.Complete)
            return false;
        if (item < _options.Data.Items.Count && _options.Data.Items[item] is { Large: true, Stands: null })
        {
            if (Objects != null && CanLift(p))
                Shoulder(p, new ItemStack(item, 1), Objects.NewId());
        }
        else if (item < _options.Data.Items.Count && p.Pack.Add(Sample(item) with { Count = count }) > 0)
            PackChanged(p);
        return true;
    }

    /// <summary>For testing. A meal that nobody cooked would have nothing in it, so this one is made of the first real dish.</summary>
    private ItemStack Sample(ushort item) => _options.Data.Cooking is { } rules && item == rules.Makes.Index && rules.Dishes.FirstOrDefault(d => d.Of.Count > 1) is { } dish
        ? Cooked([.. dish.Of]) : new ItemStack(item, 1);

    /// <summary>The void destroys everything a player carried. Anywhere else it is left behind for whoever comes.</summary>
    private void LosePack(ServerPlayer p, DeathCause cause)
    {
        if (p.Pack.Empty || (cause != DeathCause.Void && (Objects == null || p.State.Frame != 0)))
            return;
        var everything = p.Pack.Clear();
        if (cause != DeathCause.Void)
            Objects!.Drop(p.World + new Vector3(0f, 0.9f, 0f), everything, default);
        PackChanged(p);
    }
}
