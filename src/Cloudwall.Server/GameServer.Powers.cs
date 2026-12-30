using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>What essences make people better at, for good. Not even death takes it away.</summary>
public sealed partial class GameServer
{
    private byte Percent(ServerPlayer p, Power power) => p.Powers.Percent(power, _options.Data.Powers);

    private float MostHealth(ServerPlayer p) => Vitals.Full * (100 + Percent(p, Power.Health)) / 100f;

    /// <summary>The health and needs of someone who is remembered. The rules may have changed since.</summary>
    private Vitals VitalsFor(ServerPlayer p, PlayerRecord? record)
    {
        float most = MostHealth(p);
        return record?.Vitals is { } saved ? saved with { Most = most, Health = MathF.Min(most, saved.Health) } : Vitals.Fresh(most);
    }

    private void Strengthen(ServerPlayer p, ref MoveState state)
    {
        (state.Breath, state.Fleet) = (Percent(p, Power.Stamina), (byte)(Percent(p, Power.Running) + (CurrentTick < p.HasteUntil ? p.HasteBy : 0)));
        Enable(p, ref state);
    }

    /// <summary>Gives someone who starts anew all of their breath.</summary>
    private void Rest(ServerPlayer p)
    {
        Strengthen(p, ref p.State);
        p.State.Stamina = p.State.MostStamina;
    }

    private void SendPowers(ServerPlayer p)
    {
        _writer.Begin(MessageType.Powers);
        p.Powers.Write(_writer);
        _writer.VarUInt((uint)Math.Clamp(p.Powers.ReadyAt - Clock(), 0, int.MaxValue));
        Send(p.Peer, Delivery.Reliable);
    }

    private bool OnAbsorb(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16();
        if (!r.Complete)
            return false;
        if (CurrentTick >= p.NextEatTick && Holds(p, slot, item) && _options.Data.Items[item].Fruit)
        {
            if (!Lesson(p, p.Pack.Slots[slot].Find) && !Learn(p))
                return true;
            p.NextEatTick = CurrentTick + Vitals.EatTicks;
            p.Pack.UseUp(slot);
            PackChanged(p);
            SendPowers(p);
            return true;
        }
        // One that would do nothing any more stays in the pack, for someone else.
        if (CurrentTick < p.NextEatTick || !Holds(p, slot, item) || _options.Data.Items[item].Grants is not { } power || _options.Data.Powers?.Helps(p.Powers[power]) != true)
            return true;
        p.NextEatTick = CurrentTick + Vitals.EatTicks;
        p.Pack.UseUp(slot);
        p.Powers = p.Powers.With(power, (byte)(p.Powers[power] + 1));
        p.Pack.Strength = Percent(p, Power.Carrying);
        p.Vitals.Grow(MostHealth(p));
        PackChanged(p);
        SendPowers(p);
        SendVitals(p);
        return true;
    }
}
