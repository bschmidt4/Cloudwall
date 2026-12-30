using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// What strange fruits teach. Everyone has one power at most, which stays through death, and nobody has the same as somebody else. Whether someone
/// can use it, and how it moves them, is part of moving. See Locomotion.Gift.cs. What it does is done by the same code as with staffs.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Powers that are about to happen a second time.</summary>
    private readonly List<(uint By, uint At, PlayerInput Input, SpellKind Does, ItemKind With)> _echoes = [];

    /// <summary>What their power does, or null without one.</summary>
    private SpellKind? GiftKindOf(ServerPlayer p)
    {
        if (p.GiftKnown != p.Powers.Gift)
            (p.GiftKnown, p.GiftKind) = (p.Powers.Gift, _options.Data.Gifts is { } rules && p.Powers.Gift.Made ? p.Powers.Gift.KindBy(rules) : null);
        return p.GiftKind;
    }

    /// <summary>Tells the movement code what someone's power does and takes.</summary>
    private void Enable(ServerPlayer p, ref MoveState state)
    {
        var kind = GiftKindOf(p);
        if (state.Gift != (kind?.Does ?? Spell.None))
            (state.GiftWait, state.GiftFor, state.GiftSpent) = (0, 0, 0);
        if (kind == null)
        {
            (state.Gift, state.GiftCost, state.GiftReach, state.GiftRest, state.GiftTicks, state.GiftCharges, state.GiftSpent) = (Spell.None, 0, 0, 0, 0, 0, 0);
            return;
        }
        static ushort Ticks(float seconds) => (ushort)Math.Clamp(MathF.Round(seconds * SimConfig.TickRate), 1f, 60_000f);
        state.Gift = kind.Does;
        state.GiftCost = p.God ? (ushort)0 : p.Powers.Gift.Price switch
        {
            Price.None => Rests(p) ? MoveState.NoPrice : (ushort)0,
            Price.Breath => (ushort)(kind.Cost * Locomotion.MaxStamina / 100),
            Price.Food => p.Vitals.Food >= kind.Cost ? (ushort)0 : MoveState.NoPrice,
            Price.Water => p.Vitals.Water >= kind.Cost ? (ushort)0 : MoveState.NoPrice,
            // Nobody can kill themselves with it.
            _ => p.Vitals.Health > kind.Cost + 1f ? (ushort)0 : MoveState.NoPrice,
        };
        state.GiftReach = (byte)Math.Clamp(MathF.Round(10f * (kind.Does switch { Spell.Leap or Spell.Backflip or Spell.Airstep => kind.Strength, Spell.Blink or Spell.Sidestep => kind.Reach, Spell.Zip => kind.Far, _ => 0f })), 0f, 255f);
        bool clings = Gift.Clings(kind.Does);
        // Rest begins once it is over, or some would never end.
        (state.GiftRest, state.GiftTicks) = (Ticks(kind.Rest + (clings ? kind.Seconds : 0f)), clings ? Ticks(kind.Seconds) : kind.Does switch
        {
            Spell.Dash or Spell.Ram => Ticks(kind.Reach / Locomotion.RushSpeed),
            // Until they are down, which ends it.
            Spell.Slam => (ushort)(3 * SimConfig.TickRate),
            _ => (ushort)0,
        });
        state.GiftCharges = (byte)(p.Powers.Gift.Charges | (p.Powers.Gift.Automatic ? MoveState.Alone : 0));
    }

    /// <summary>What others should see on them.</summary>
    private static Spell UnderOf(ServerPlayer p) => Deed.Seen(p.State);

    /// <summary>Eats a strange fruit. Whoever had a power has another one afterwards.</summary>
    /// <returns>Whether there was anything left to learn.</returns>
    private bool Learn(ServerPlayer p)
    {
        if (_options.Data.Gifts is not { } rules)
            return false;
        // Also those of whoever is away, or two would have the same once they come back.
        var gift = Gift.Roll(_book.All.Select(b => b.Value.Powers.Gift).Concat(_players.Values.Select(o => o.Powers.Gift)), rules, Random.Shared.Next);
        if (!gift.Made)
            return false;
        Teach(p, gift);
        return true;
    }

    private void Teach(ServerPlayer p, Gift gift)
    {
        p.Powers = p.Powers with { Gift = gift, ReadyAt = 0 };
        // Or it would be free again for someone else as soon as they leave.
        p.LeftAMark = true;
        Enable(p, ref p.State);
    }

    private bool OnLearnGift(ServerPlayer p, ref PacketReader r)
    {
        var gift = Gift.Read(ref r);
        if (!r.Complete || !gift.Fine)
            return false;
        Teach(p, gift);
        SendPowers(p);
        return true;
    }

    /// <summary>For tests.</summary>
    internal void Teach(uint id, Gift gift)
    {
        Teach(_players[id], gift);
        SendPowers(_players[id]);
    }

    /// <param name="before">Where they were before, which matters for a jump.</param>
    private void Give(ServerPlayer p, in PlayerInput input, Vector3 before)
    {
        if (GiftKindOf(p) is not { } kind)
            return;
        StopMaking(p);
        EndLine(p);
        var gift = p.Powers.Gift;
        if (!p.God)
            switch (gift.Price)
            {
                case Price.Food: p.Vitals.Food = MathF.Max(0f, p.Vitals.Food - kind.Cost); break;
                case Price.Water: p.Vitals.Water = MathF.Max(0f, p.Vitals.Water - kind.Cost); break;
                case Price.Health: p.Vitals.Health = MathF.Max(1f, p.Vitals.Health - kind.Cost); break;
            }
        Do(p, input, before, kind, _options.Data.Items[0]);
        Adorn(p, input, before, gift.Way, kind, _options.Data.Items[0]);
        SendVitals(p);
    }

    /// <summary>What the way does in which someone uses a power or a found staff, besides that itself.</summary>
    private void Adorn(ServerPlayer p, in PlayerInput input, Vector3 before, Way way, SpellKind kind, ItemKind by)
    {
        switch (way)
        {
            case Way.Windy:
                Blow(p, input, new SpellKind(Spell.Quake, 0, 0f, Gift.WindSpeed, Gift.WindReach));
                break;
            case Way.Soothing:
                p.Vitals.Health = MathF.Min(p.Vitals.Most, p.Vitals.Health + Gift.Soothes);
                break;
            case Way.Blazing:
                // Where they jumped from, or a little ahead so that they don't stand in it
                Ignite(Deed.Of(kind.Does)?.Shape == DeedShape.Move ? before : p.World + CannonRules.Way(input.YawRadians, 0f) * 2.5f, p);
                break;
            case Way.Echoing:
                _echoes.Add((p.Id, CurrentTick + Gift.EchoTicks, input, kind, by));
                break;
            case Way.Splitting:
                // One to each side of the first
                foreach (float side in (ReadOnlySpan<float>)[-0.12f, 0.12f])
                    Loose(p, input with { Yaw = (ushort)(int)MathF.Round((input.YawRadians + side) / PlayerInput.YawToRadians), Sequence = 0 }, kind.Bolt!, 1f, new Shot(by, kind.Strength, ShotLook.Fire, Breaks: kind.Burns));
                break;
        }
    }

    /// <summary>Call once per tick.</summary>
    private void Echo()
    {
        for (int i = _echoes.Count - 1; i >= 0; i--)
        {
            // One of them may have ended others.
            if (i >= _echoes.Count)
                continue;
            var (by, at, input, does, with) = _echoes[i];
            if (CurrentTick < at)
                continue;
            _echoes.RemoveAt(i);
            if (_players.TryGetValue(by, out var p) && !p.Asleep && (p.State.Gift == does.Does || p.State.Spell == does.Does) && !p.State.Under(Hex.Silenced))
                Do(p, input with { Yaw = (ushort)(int)MathF.Round(p.LooksAt / PlayerInput.YawToRadians), Pitch = (short)MathF.Round(p.Pitch / PlayerInput.YawToRadians) }, p.World, does, with);
        }
    }

    /// <summary>Heals everyone around, and whoever does it.</summary>
    /// <param name="at">Where, if not where they are.</param>
    private void Mend(ServerPlayer p, SpellKind mend, Vector3? at = null)
    {
        Vector3 middle = at ?? p.World;
        foreach (var other in _players.Values)
            if (Vector3.DistanceSquared(other.World, middle) <= mend.Reach * mend.Reach && other.Vitals.Health < other.Vitals.Most && !other.Vitals.Dead
                && (other == p && at == null || !_collision.WallBetween(at + new Vector3(0f, 0.6f, 0f) ?? Eyes(p), Eyes(other))))
            {
                other.Vitals.Health = MathF.Min(other.Vitals.Most, other.Vitals.Health + mend.Strength);
                SendVitals(other);
            }
    }

    private static bool Weak(ServerPlayer p, Flaw flaw) => p.Powers.Gift.Flaw == flaw;
    private static float Weakly(ServerPlayer p, Flaw flaw) => Weak(p, flaw) ? Gift.Worse : 1f;

    /// <summary>What being stone does nothing against, as it doesn't come from outside.</summary>
    private static bool GetsThroughStone(DeathCause cause) => cause is DeathCause.Void or DeathCause.Drowned or DeathCause.Starved or DeathCause.Thirst or DeathCause.Cold or DeathCause.Heat
        or DeathCause.Fell or DeathCause.Poison or DeathCause.Lost;
}
