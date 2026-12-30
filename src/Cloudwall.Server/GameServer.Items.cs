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
        p.Pack = SavedStack.ToPack(saved, _options.Data);
        p.Pack.Strength = Percent(p, Power.Carrying);
        p.SavedPack = saved;
        p.State.Slow = p.Pack.Slow;
        p.Glider = GliderFor(p);
        p.ShownHeld = HeldCode(p);
        LoadKnown(p, record);
    }

    /// <summary>Must be called after every change to a pack, in the same tick.</summary>
    private void PackChanged(ServerPlayer p)
    {
        p.LeftAMark = true;
        p.PackToSend = true;
        p.SavedPack = SavedStack.From(p.Pack, _options.Data);
        p.Glider = GliderFor(p);
        foreach (var stack in p.Pack.Slots)
            if (!stack.Empty)
                Learn(p, stack.Item);
    }

    /// <summary>The slot with the glider someone would use, or -1 without one: the one in their hand, or else the best. Nobody changes it on the way.</summary>
    private static int GliderFor(ServerPlayer p)
    {
        if (p.Flew && p.Pack.KindIn(p.Glider) is { Glide: > 0f })
            return p.Glider;
        if (p.Pack.KindIn(p.Hand) is { Glide: > 0f })
            return p.Hand;
        int best = -1;
        for (int i = 0; i < p.Pack.Slots.Count; i++)
            if (p.Pack.KindIn(i) is { Glide: > 0f } kind && !(best >= 0 && p.Pack.KindIn(best)!.Glide >= kind.Glide))
                best = i;
        return best;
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
        if (slot < p.Pack.All.Count && p.Pack.All[slot] is { Empty: false } stack && stack.Item == item)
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
        LetGoOfRope(p, from, to);
        if (Holds(p, from, item) && p.Pack.Move(from, to, count))
            PackChanged(p);
        return true;
    }

    private bool OnDye(ServerPlayer p, ref PacketReader r)
    {
        int from = r.Byte(), to = r.Byte();
        ushort item = r.UInt16();
        bool trim = r.Bool();
        if (!r.Complete)
            return false;
        if (from == to || to >= p.Pack.All.Count || !Holds(p, from, item) || !p.Pack.All[to].Find.Takes(_options.Data.Items[item].Dyes, trim))
            return true;
        p.Pack.UseUp(from);
        p.Pack.Restore(to, p.Pack.All[to] with { Find = p.Pack.All[to].Find.Dye(_options.Data.Items[item].Dyes, trim) });
        PackChanged(p);
        return true;
    }

    /// <summary>The grapple someone hangs from only wears once they let go, so it can't be put anywhere else before that.</summary>
    private void LetGoOfRope(ServerPlayer p, int from, int to)
    {
        if (p.Roped < 0 || p.Roped != from && p.Roped != to)
            return;
        p.State.Unhook();
        int slot = p.Roped;
        p.Roped = -1;
        if (p.Pack.KindIn(slot)?.Grapple > 0)
            WearOut(p, slot);
    }

    private bool OnDropItem(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16(), count = r.UInt16();
        if (!r.Complete)
            return false;
        if (count == 0 || !Holds(p, slot, item))
            return true;
        // Nobody lets go of what they hang from, or it would never wear out.
        if (Objects == null || Objects.Count >= MaxLooseObjects || p.NextDropTick > CurrentTick + DropBurstTicks || p.Flew && slot == p.Glider)
        {
            p.PackToSend = true;
            return true;
        }
        LetGoOfRope(p, slot, slot);
        if (!Holds(p, slot, item))
            return true;
        p.NextDropTick = Math.Max(p.NextDropTick, CurrentTick) + DropEveryTicks;
        (float sin, float cos) = MathF.SinCos(FacingOf(p));
        var forward = new Vector3(-sin, 0f, -cos);
        // Not through a wall
        Vector3 ahead = forward * 0.7f;
        if (_collision.Sweep(p.World, ahead, out var wall))
            ahead = wall.Travel;
        var stack = p.Pack.Take(slot, count);
        Leave(p.State.Frame, p.World + ahead + new Vector3(0f, 0.9f, 0f), [stack], forward * 1.5f + new Vector3(0f, 1.5f, 0f));
        PackChanged(p);
        return true;
    }

    private bool OnPickUp(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        // Someone else may have been quicker, or it rolled away.
        if (Objects?.ContentsOf(id) is not { } contents || Objects.IsGuarded(id)
            || Vector3.Distance(Objects.PoseOf(id)!.Value.Position, p.World + new Vector3(0f, 0.9f, 0f)) > PickUpReach || !SeesPart(p, id))
            return true;
        ushort aboard = Objects.FrameOf(id);
        var chest = Objects.ChestOf(id);
        if (chest is CacheState.Opening or CacheState.Empty)
            return true;
        if (chest == CacheState.Full)
        {
            if (WakeMimic(p, id, struck: false))
                return true;
            OpenChest(p, id);
            if (aboard != 0)
                CatchThief(p, aboard);
            return true;
        }
        var left = new List<ItemStack>();
        bool any = false;
        foreach (var stack in contents)
        {
            int taken = p.Pack.Add(stack);
            any |= taken > 0;
            if (taken > 0)
                NoteTakenBack(p, id, stack, taken);
            if (taken < stack.Count)
                left.Add(stack with { Count = (ushort)(stack.Count - taken) });
        }
        if (!any)
            return true;
        Took(p, id, Objects.SetContents(id, [.. left]));
        if (chest != null && aboard != 0)
            CatchThief(p, aboard);
        PackChanged(p);
        return true;
    }

    private bool OnGiveItem(ServerPlayer p, ref PacketReader r)
    {
        ushort item = r.UInt16(), count = r.UInt16();
        var traits = (Trait)r.Byte();
        var find = r.Bool() ? Find.Read(ref r) : default;
        if (find.Made && (!find.Fine || item >= _options.Data.Items.Count || !_options.Data.Items[item].Found || find.Family != _options.Data.Items[item].Family))
            return false;
        if (!r.Complete)
            return false;
        if (item < _options.Data.Items.Count && _options.Data.Items[item] is { Large: true, Stands: null })
        {
            if (Objects != null && CanLift(p))
                Shoulder(p, Sample(item, find), Objects.NewId());
        }
        else if (item < _options.Data.Items.Count && p.Pack.Add(Sample(item, find) with { Count = count, Traits = traits }) > 0)
            PackChanged(p);
        return true;
    }

    /// <summary>For testing. A meal that nobody cooked would have nothing in it, and a find needs to be made of something.</summary>
    private ItemStack Sample(ushort item, Find find = default) => _options.Data.Items[item].Found ? new ItemStack(item, 1, Find: find.Made ? find : AnyFind(_options.Data.Items[item])) : item == _options.Data.Cooking?.Makes.Index ? SampleMeal() : new ItemStack(item, 1);

    private static Find AnyFind(ItemKind kind)
    {
        var dice = new Dice((uint)Random.Shared.Next());
        return Find.Roll(kind, (FindGrade)(1 + dice.Next(3)), Craftwork.Any(dice.Next(2) == 0, ref dice), ref dice);
    }

    private static bool IsLost(DeathCause cause) => cause is DeathCause.Void or DeathCause.Lost;

    /// <summary>The void destroys everything a player carried. Anywhere else it is left behind for whoever comes.</summary>
    /// <param name="how">In words for admins, who can give it back.</param>
    private void LosePack(ServerPlayer p, DeathCause cause, string how)
    {
        if (p.Pack.Empty || (!IsLost(cause) && Objects == null))
            return;
        var everything = p.Asleep && !IsLost(cause) ? TakeFrom(p) : p.Pack.Clear();
        NoteLoss(p, how, everything, IsLost(cause) ? [] : Burst(p.State.Frame, p.World + new Vector3(0f, 0.9f, 0f), everything));
        PackChanged(p);
    }
}
