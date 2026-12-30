using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>The time of day, and everyone's health and needs. Only the server keeps them. Players are told their own.</summary>
public sealed partial class GameServer
{
    /// <summary>How deep someone must stand in water to get wet.</summary>
    private const float WadeDepth = 0.5f;
    /// <summary>Walls further away give no shelter.</summary>
    private const float WallReach = 8f;

    /// <summary>Added to the seconds since the start to know the time.</summary>
    private double _dayStart;

    private double DaySeconds => _dayStart + CurrentTick * (double)SimConfig.TickDelta;

    /// <summary>For tests: a part of a day goes by at once.</summary>
    internal void PassTimeForTests(float part) => _dayStart += part * (_options.Data.Living?.DayMinutes ?? 1) * 60.0;

    private void StartDay()
    {
        double length = (_options.Data.Living?.DayMinutes ?? 1) * 60.0;
        // The remainder keeps the number small enough to stay exact.
        _dayStart = (_options.TimeOfDay * length ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0) % length;
    }

    private bool WriteDayTime()
    {
        if (_options.Data.Living is not { } rules)
            return false;
        _writer.Begin(MessageType.DayTime).UInt32(CurrentTick);
        _writer.Single((float)(DaySeconds % (rules.DayMinutes * 60.0)));
        return true;
    }

    private bool OnSkipTime(ServerPlayer p, ref PacketReader r)
    {
        float part = r.Single();
        if (!r.Complete || part is not (>= 0f and <= 1f))
            return false;
        _dayStart += part * (_options.Data.Living?.DayMinutes ?? 0) * 60.0;
        if (WriteDayTime())
            foreach (int peer in _byPeer.Keys)
                Send(peer, Delivery.Reliable);
        return true;
    }

    /// <summary>Once a second for each player.</summary>
    private void Live(ServerPlayer p)
    {
        if (_options.Data.Living is not { } rules || ++p.Vitals.Ticks < SimConfig.TickRate)
            return;
        p.Vitals.Ticks = 0;
        if (!FrameTable.IsShip(p.State.Frame) && (p.State.Swimming || _collision.WaterAt(p.World, out _) - p.World.Y > WadeDepth) || RainedOn(p))
            p.Vitals.WetFor = Math.Max(1, rules.WetSeconds);
        // It goes on for a moment after they are out of it.
        if (BreathesPoison(p) && p.Vitals.Poison < BadAirPoison)
            (p.Vitals.Poison, p.PoisonedBy) = (BadAirPoison, null);
        bool poisoned = p.Vitals.Poison > 0f;
        var trouble = TroubleOf(p);
        if (trouble != Trouble.None && _options.Data.Combat is { } combat && _options.Data.Weather is { } weather)
            p.Vitals.Hurt(trouble == Trouble.Sand ? weather.Strong.SandHarm : weather.Strong.AshHarm, combat.HealDelay);
        p.Vitals.Pass(1f, FeelsTo(p, rules), rules, (_options.Data.Cooking?.Hastens(p.Vitals.Effect, p.Vitals.Strength) ?? 1f) / Weakly(p, Flaw.Healing),
            (_options.Data.Cooking?.Hungers(p.Vitals.Effect, p.Vitals.Strength) ?? 1f) * Weakly(p, Flaw.Hunger), Weakly(p, Flaw.Thirst));
        if (p.God)
            KeepWhole(p);
        if (p.Vitals.Dead)
        {
            if (poisoned)
                TellOfPoison(p, p.PoisonedBy);
            Die(p, poisoned ? DeathCause.Poison : trouble == Trouble.Sand ? DeathCause.Sand : trouble == Trouble.Ash ? DeathCause.Ash : CauseOf(p.Vitals), poisoned ? p.PoisonedBy : null);
        }
        else
            SendVitals(p);
    }

    private const float BadAirPoison = 4f;

    /// <summary>Whether someone is in poison air, with nothing that keeps it out.</summary>
    private bool BreathesPoison(ServerPlayer p) => IslandOf(p)?.Foul(p.State.Position) == true && !BreathesClean(p) || _terrain != null && (p.State.Frame == 0 || FrameTable.IsShip(p.State.Frame)) && _terrain.Map.Flora.Air.Holds(p.World, SkyOver(Biome.Swamp).Swell) && !Underground(p.World) && !BreathesClean(p);

    /// <summary>Tells whoever shot the arrow that its poison killed someone.</summary>
    private void TellOfPoison(ServerPlayer dead, ServerPlayer? by)
    {
        if (by == null || !_players.ContainsKey(by.Id))
            return;
        _writer.Begin(MessageType.Hit).UInt32(by.Id);
        _writer.UInt32(dead.Id);
        _writer.Bool(true);
        _writer.Byte((byte)BlowResult.Hit);
        Send(by.Peer, Delivery.Reliable);
    }

    /// <summary>For tests: puts a player somewhere, which may be underground.</summary>
    /// <summary>For tests: takes someone's breath away.</summary>
    internal void Exhaust(uint id)
    {
        _players[id].State.Stamina = 0;
        _players[id].State.Set(MoveFlags.Exhausted, true);
    }

    internal void Refresh(uint id)
    {
        _players[id].State.Stamina = _players[id].State.MostStamina;
        _players[id].State.Set(MoveFlags.Exhausted, false);
    }

    internal void MoveTo(uint id, System.Numerics.Vector3 at) => _players[id].State.Position = _players[id].World = at;

    internal void KillForTests(uint id) => Die(_players[id], DeathCause.Fell);

    /// <summary>For tests: a player kills someone at one blow.</summary>
    internal void KillForTests(WorldCreatures.Creature c, uint by) => Wound(_players[by], c, 10000f);

    /// <summary>For tests: what a player carries.</summary>
    internal Cloudwall.Shared.Items.Pack PackOf(uint id) => _players[id].Pack;

    internal string NameOf(uint id) => _players[id].Name;

    /// <summary>For testing: uses up a little of what they hold.</summary>
    internal void WearHandOf(uint id) => WearTool(_players[id]);

    /// <summary>For tests: puts a player in some state.</summary>
    internal void VitalsOf(uint id, Vitals vitals) => _players[id].Vitals = vitals with { Most = MostHealth(_players[id]) };

    internal Vitals VitalsOf(uint id) => _players[id].Vitals;

    /// <summary>For tests: makes someone well again.</summary>
    internal void Heal(uint id) => _players[id].Vitals = _players[id].Vitals with { Health = _players[id].Vitals.Most };

    private static DeathCause CauseOf(in Vitals v) =>
        v.Exposure <= -Vitals.Full ? DeathCause.Cold : v.Exposure >= Vitals.Full ? DeathCause.Heat : v.Water <= 0f ? DeathCause.Thirst : DeathCause.Starved;

    private float FeelsTo(ServerPlayer p, LivingRules rules)
    {
        var at = p.State.Position;
        if (_terrain == null)
            return 0f;
        // Over the void, between the land and an island, it is neither warm nor cold.
        var biome = RegionOf(p) ?? Biome.Void;
        bool below = p.State.Frame == 0 && Underground(at);
        bool roof = below || Roofed(p), indoors = below || roof && Walled(p);
        var sky = SkyOver(p);
        // Whoever has found shelter from the rain must not freeze in the wind instead, except in a storm.
        bool calm = indoors || sky.Falling <= SkyState.Heavy && (roof || CrownOver(p) != null);
        float wind = calm || _options.Data.Weather is not { } weather ? 0f : sky.Wind * weather.WindChill + sky.Frost * weather.Strong.FrostChill;
        float eases = _options.Data.Cooking?.Eases(p.Vitals.Effect, p.Vitals.Strength) ?? 0f;
        var clothes = p.Pack.Worn.Where(s => !s.Empty).Select(s => _options.Data.KindOf(s));
        float feels = Vitals.Feels(new Surroundings(biome, DayTime.Daylight(DayTime.At(DaySeconds, rules.DayMinutes)), p.Vitals.Wet, roof, indoors, FireFor(p),
            Warmer: MathF.Max(0f, eases) + clothes.Sum(k => k.Warmth), Cooler: MathF.Max(0f, -eases) + clothes.Sum(k => k.Shade), Wind: wind), rules);
        return feels * Weakly(p, feels < 0f ? Flaw.Cold : Flaw.Heat);
    }

    /// <summary>
    /// Whether there are walls on at least three sides, so that a door or a missing wall doesn't matter. Looks below, through
    /// and above where windows and doorways are open, or a house would lose its walls to anyone standing in line with them.
    /// </summary>
    private bool Walled(ServerPlayer p)
    {
        int walls = 0;
        foreach (var side in (ReadOnlySpan<Vector3>)[Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ])
            foreach (float height in (ReadOnlySpan<float>)[1.5f, 0.5f, 2.6f])
                if (new Vector3(0f, height, 0f) + p.World is var from && _collision.WallBetween(from, from + side * WallReach))
                {
                    walls++;
                    break;
                }
        return walls >= 3;
    }

    /// <summary>Tells a player about their health and needs, unless they already know.</summary>
    private void SendVitals(ServerPlayer p)
    {
        if (_options.Data.Living is not { } rules)
            return;
        // Rounded up, so that nobody walks around with 0 health.
        static byte Whole(float value) => (byte)Math.Clamp(MathF.Ceiling(value), 0f, 255f);
        var show = (Whole(p.Vitals.Most), Whole(p.Vitals.Health), Whole(p.Vitals.Food), Whole(p.Vitals.Water), (sbyte)p.Vitals.Exposure,
            (sbyte)Math.Clamp(FeelsTo(p, rules) * 50f, -127f, 127f), (byte)((p.Vitals.Wet ? 1 : 0) | (int)TroubleOf(p) << 1),
            // In steps of ten seconds, because nobody needs to hear about each one.
            (byte)((int)p.Vitals.Effect | p.Vitals.Strength << 4), (byte)Math.Clamp(MathF.Ceiling(p.Vitals.EffectFor / 10f), 0f, 255f), Whole(p.Vitals.Poison));
        if (p.ShownVitals == show)
            return;
        p.ShownVitals = show;
        _writer.Begin(MessageType.Vitals).Byte(show.Item1);
        _writer.Byte(show.Item2);
        _writer.Byte(show.Item3);
        _writer.Byte(show.Item4);
        _writer.SByte(show.Item5);
        _writer.SByte(show.Item6);
        _writer.Byte(show.Item7);
        _writer.Byte(show.Item8);
        _writer.Byte(show.Item9);
        _writer.Byte(show.Item10);
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>For load tests: a fire with as much wood as it can hold.</summary>
    public void AddFire(Vector3 at) =>
        Objects!.SetBurning(Objects.Add(new ObjectPose(at, Quaternion.Identity), resting: true, ObjectForm.Campfire), _options.Data.Fires!.MostSeconds);

    private bool Underground(Vector3 at) => _terrain != null && at.Y < _terrain.Map.StandingHeightAt(at.X, at.Z) - 1f;

    /// <summary>How much of the cold the nearest fire takes away. Fires don't add up, and walls and the ground are in the way.</summary>
    private float FireFor(ServerPlayer p)
    {
        if (_options.Data.Fires is not { } rules || Objects == null)
            return 0f;
        // Beside flames that never go out it is as warm as at a campfire, and nobody can build a wall there.
        if (IslandOf(p)?.Embers is { } embers && embers.Squares.Count > 0 && new Vector2(p.State.Position.X, p.State.Position.Z) is var here
            && embers.Squares.Keys.Min(s => Vector2.Distance(Wildfire.MiddleOf(s), here)) is var away && away < rules.Reach)
            return rules.WarmthAt(away);
        Vector3 chest = p.World + new Vector3(0f, 0.9f, 0f);
        bool below = Underground(p.World);
        return Objects.NearestFire(p.World, rules.Reach, fire => Underground(fire) == below && !_collision.WallBetween(chest, fire + FireShape.Seen)) is { } distance ? rules.WarmthAt(distance) : 0f;
    }

    private bool OnEat(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16();
        if (!r.Complete)
            return false;
        if (_options.Data.Living == null || CurrentTick < p.NextEatTick || !Holds(p, slot, item) || !p.Vitals.Wants(_options.Data.FoodOf(p.Pack.All[slot]), _options.Data.Items[item].Cures))
            return true;
        p.NextEatTick = CurrentTick + Vitals.EatTicks;
        p.Vitals.Eat(_options.Data.FoodOf(p.Pack.All[slot]));
        if (_options.Data.Items[item].Cures)
            p.Vitals.Poison = 0f;
        if (_options.Data.Items[item].Holds > 0)
            p.Pack.Sip(slot);
        else
            p.Pack.UseUp(slot);
        PackChanged(p);
        SendVitals(p);
        return true;
    }

    /// <summary>Anyone may feed any fire. One that went out burns again.</summary>
    private bool OnAddFuel(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        int slot = r.Byte();
        ushort item = r.UInt16();
        if (!r.Complete)
            return false;
        if (_options.Data.Fires is not { } rules || Objects?.BurnsFor(id) is not { } left || p.State.Burden != Burden.None || p.State.Swimming || p.State.Climbing
            || !MayHaul(p) || !Holds(p, slot, item) || Objects.PoseOf(id) is not { } pose || !FireShape.InReach(pose, p.World, 0.5f)
            || !Sees(p, pose.Position + FireShape.Seen) || !rules.Takes(left, _options.Data.Items[item].BurnSeconds))
            return true;
        p.Pack.UseUp(slot);
        Objects.SetBurning(id, left + _options.Data.Items[item].BurnSeconds);
        PackChanged(p);
        return true;
    }

    private bool OnDrink(ServerPlayer p, ref PacketReader r)
    {
        if (!r.Complete)
            return false;
        if (_options.Data.Living is not { } rules || _terrain == null || CurrentTick < p.NextDrinkTick || (p.Vitals.Water >= Vitals.Enough && !p.Pack.Thirsty)
            || Drinking.WaterNear(_terrain.Map, p.State, _collision, IslandOf(p)) == null)
            return true;
        p.NextDrinkTick = CurrentTick + Drinking.EveryTicks;
        p.Vitals.Water = MathF.Min(Vitals.Full, p.Vitals.Water + rules.DrinkGives);
        if (p.Pack.Thirsty)
        {
            p.Pack.Fill();
            PackChanged(p);
        }
        SendVitals(p);
        return true;
    }
}
