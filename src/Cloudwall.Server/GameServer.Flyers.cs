using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>What someone flies on.</summary>
/// <param name="id">The number it has in saves.</param>
internal sealed class Steed(FlyerKind kind, uint id)
{
    public readonly FlyerKind Kind = kind;
    public readonly uint Id = id;
    /// <summary>The key of whoever tamed it.</summary>
    public string Owner = "";
    public float Health = kind.Health;
    /// <summary>What it was and becomes again if it throws its rider off, or null once it is tame.</summary>
    public WildFlyer? Wild;
    /// <summary>The last place where it stood, measured from the island there.</summary>
    public (ushort Frame, Vector3 At, float Facing)? Perch;
}

/// <summary>
/// Animals that fly. Wild ones circle by a formula that everyone knows, until someone gets on one in the air. A tame one is like a horse:
/// while someone is on it, it isn't in the world, but every save puts it where it would go without them.
/// </summary>
public sealed partial class GameServer
{
    private const float NestRadius = 16f, NestAway = 26f, AroundIsland = 14f, LowerBy = 8f;
    /// <summary>A tame one lands below whoever jumps off if the ground is this near, and otherwise flies back to where it last stood.</summary>
    private const float LandsBelow = 60f;
    /// <summary>Nobody is thrown off at once because they are out of breath from getting there.</summary>
    private const ushort HoldOn = 1500;
    /// <summary>A blow that comes from this much further down hits the animal and not its rider.</summary>
    private const float FromBelow = 0.9f;

    /// <summary>A place in front of the cliffs where one circles.</summary>
    /// <param name="Ready">From when on another one may come.</param>
    private sealed record Nest(Vector3 Middle, float Radius, float Phase, uint Flyer, uint Ready);

    private readonly Dictionary<uint, WildFlyer> _wild = [];
    private readonly HashSet<ushort> _flyersCame = [];
    private Nest[] _nests = [];
    private uint _nextFlyer = 1;
    private Random _flyerDice = Random.Shared;

    public IReadOnlyDictionary<uint, WildFlyer> WildFlyers => _wild;
    /// <summary>For tests: what someone flies on, whose it is and how it is doing.</summary>
    internal Steed? SteedOf(uint id) => _players.GetValueOrDefault(id)?.Steed;

    private void StartFlyers()
    {
        if (_options.Data.Flyers is not { } rules || _terrain == null || Objects == null || !_options.Islands)
            return;
        if (_options.IslandSeed is { } seed)
            _flyerDice = new Random(seed);
        var land = _terrain.Map.Land;
        _nests = new Nest[(int)MathF.Round(rules.AtCliffs * MathF.Max(1f, land.Radius / 1000f))];
        for (int i = 0; i < _nests.Length; i++)
        {
            float a = MathF.Tau * (i + 0.5f * _flyerDice.NextSingle()) / _nests.Length, x = MathF.Cos(a), z = MathF.Sin(a), edge = land.EdgeRadius(x, z), most = edge;
            // The cliffs are uneven, and it must not fly through any of them.
            for (int k = -12; k <= 12; k++)
                most = MathF.Max(most, land.EdgeRadius(MathF.Cos(a + k * 3f / edge), MathF.Sin(a + k * 3f / edge)));
            float top = land.SurfaceAt(x * (edge - 6f), z * (edge - 6f)), out_ = most + NestAway;
            _nests[i] = new Nest(new Vector3(x * out_, top - LowerBy, z * out_), _flyerDice.Next(2) == 0 ? NestRadius : -NestRadius, _flyerDice.NextSingle(), 0, 0);
        }
        UpdateNests();
        SettleFlyers();
    }

    private uint NewFlyer(ushort frame, Vector3 middle, float radius, float phase, uint seed)
    {
        uint id = _nextFlyer++;
        _wild[id] = new WildFlyer(id, seed % FlyerKind.Seeds, frame, middle, radius, phase);
        return id;
    }

    /// <summary>Lets new ones come to the cliffs. Returns whether any did.</summary>
    private bool UpdateNests()
    {
        bool any = false;
        for (int i = 0; i < _nests.Length; i++)
        {
            var nest = _nests[i];
            if (nest.Flyer != 0 && !_wild.ContainsKey(nest.Flyer) && !_players.Values.Any(p => p.Steed?.Wild?.Id == nest.Flyer))
                _nests[i] = nest = nest with { Flyer = 0, Ready = CurrentTick + (uint)(_options.Data.Flyers!.ReturnMinutes * 60 * SimConfig.TickRate) };
            if (nest.Flyer != 0 || CurrentTick < nest.Ready)
                continue;
            _nests[i] = nest with { Flyer = NewFlyer(0, nest.Middle, nest.Radius, nest.Phase, (uint)_flyerDice.Next((int)FlyerKind.Seeds)) };
            any = true;
        }
        return any;
    }

    /// <summary>One comes with some of the new islands, and leaves with them.</summary>
    private void SettleFlyers()
    {
        if (Islands == null || _options.Data.Flyers is not { } rules || Objects == null)
            return;
        bool any = false;
        foreach (uint id in _wild.Values.Where(w => w.Frame != 0 && !Islands.All.ContainsKey(w.Frame)).Select(w => w.Id).ToList())
            any |= _wild.Remove(id);
        _flyersCame.RemoveWhere(id => !Islands.All.ContainsKey(id));
        foreach (var island in Islands.All.Values)
        {
            if (!_flyersCame.Add(island.Id))
                continue;
            var dice = Dice.Secret(island.Secret, 7);
            uint seed = (uint)dice.Next((int)FlyerKind.Seeds);
            float phase = dice.Between(0f, 1f);
            if (dice.Between(0f, 1f) >= rules.AtIslands && !island.Shape.Far)
                continue;
            float around = island.Frame.Radius + AroundIsland;
            NewFlyer(island.Id, new Vector3(0f, island.Shape.Site(SiteKind.Vault).At.Y - LowerBy, 0f), seed % 2 == 0 ? around : -around, phase, seed);
            any = true;
        }
        if (any)
            TellWild();
    }

    private void WriteWild()
    {
        _writer.Begin(MessageType.Flyers).VarUInt((uint)_wild.Count);
        foreach (var one in _wild.Values)
            one.Write(_writer);
    }

    /// <summary>They are few and hardly ever change, so everyone is told about all of them.</summary>
    private void TellWild()
    {
        WriteWild();
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
    }

    private void Tell(ServerPlayer p, FlyerNews news, FlyerKind about, int value = 0)
    {
        _writer.Begin(MessageType.FlyerNews).Byte((byte)news);
        _writer.VarUInt(about.Seed);
        _writer.Byte((byte)Math.Clamp(value, 0, 255));
        Send(p.Peer, Delivery.Reliable);
    }

    // --- Winning one over ------------------------------------------------------------------------

    /// <summary>Call once a tick, after everyone moved.</summary>
    private void UpdateFlyers()
    {
        if (_options.Data.Flyers is not { } rules)
            return;
        if (CurrentTick % (10 * SimConfig.TickRate) == 0 && UpdateNests())
            TellWild();
        foreach (var p in _players.Values)
            Race(p, rules);
        UpdatePerches();
    }

    private void Race(ServerPlayer p, FlyerRules rules)
    {
        bool flies = p.State.Gliding || p.State is { Burden: Burden.Flyer, Grounded: false, Buck: 0 };
        if (p.Race.Flyer == 0)
        {
            if (!flies || (CurrentTick + p.Id) % 5 != 0 || p.State.Velocity.Length() < FlyerRules.RaceSpeed)
                return;
            foreach (var one in _wild.Values)
                if (one.Id != p.Trust.Flyer && Vector3.DistanceSquared(one.PositionAt(Frames, CurrentTick), p.World) < FlyerRules.Beside * FlyerRules.Beside)
                    p.Race = (one.Id, 0);
            return;
        }
        if (!_wild.TryGetValue(p.Race.Flyer, out var other))
        {
            p.Race = default;
            return;
        }
        float far = Vector3.Distance(other.PositionAt(Frames, CurrentTick), p.World);
        if (!flies || far > FlyerRules.Lost)
        {
            if (p.Race.Ticks >= SimConfig.TickRate)
                Tell(p, FlyerNews.RaceLost, other.Kind);
            p.Race = default;
            return;
        }
        if (far > FlyerRules.Beside || p.State.Velocity.Length() < FlyerRules.RaceSpeed)
            return;
        p.Race.Ticks++;
        if (p.Race.Ticks >= rules.RaceSeconds * SimConfig.TickRate)
        {
            p.Trust = (other.Id, CurrentTick + (uint)(rules.TrustSeconds * SimConfig.TickRate));
            p.Race = default;
            Tell(p, FlyerNews.RaceWon, other.Kind, rules.TrustSeconds);
        }
        else if (p.Race.Ticks % SimConfig.TickRate == 0)
            Tell(p, FlyerNews.Race, other.Kind, p.Race.Ticks / SimConfig.TickRate);
    }

    /// <summary>Someone in the air gets hold of a wild one.</summary>
    private bool OnGrab(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        if (!r.Complete)
            return false;
        // Another rider may have been quicker, or it has flown on.
        if (p.State is not { Burden: Burden.None, Climbing: false, Swimming: false, Grounded: false, Down: 0 } || !_wild.TryGetValue(id, out var wild) || Objects == null || !RoomFor(1) || !MayHaul(p))
            return true;
        Vector3 at = wild.PositionAt(Frames, CurrentTick);
        if (Vector3.Distance(at, p.World) > FlyerRules.Grab + FlyerRules.GrabSlack || _collision.Ray(p.World + new Vector3(0f, 1f, 0f), at + new Vector3(0f, 0.5f, 0f), out _))
            return true;
        bool trusts = p.Trust.Flyer == id && CurrentTick < p.Trust.Until;
        _wild.Remove(id);
        TellWild();
        var steed = new Steed(wild.Kind, Objects.NewId()) { Wild = wild };
        ushort stamina = Math.Max(p.State.Stamina, HoldOn);
        Placed on = Frames.At(p.State.Frame, CurrentTick);
        Vector3 speed = on.In(wild.VelocityAt(CurrentTick) + Frames.At(wild.Frame, CurrentTick).VelocityAt(at) - on.VelocityAt(at));
        GetOnto(p, steed, on.ToLocal(at), on.FacingIn(wild.FacingAt(CurrentTick)), (ushort)(wild.Kind.Breath / 2));
        p.State.Set(MoveFlags.Grounded, false);
        (p.State.Velocity, p.State.AirTicks, p.State.Stamina) = (speed, byte.MaxValue, stamina);
        p.State.Set(MoveFlags.Exhausted, false);
        p.State.Buck = trusts ? (ushort)0 : Locomotion.BuckTicks;
        if (trusts)
            GiveIn(p, steed);
        return true;
    }

    private void GetOnto(ServerPlayer p, Steed steed, Vector3 local, float facing, ushort breath)
    {
        StopMaking(p);
        EndLine(p);
        SitDown(p, Burden.Flyer, local, facing);
        p.World = PlaceOf(p);
        _grid.Set(p.Id, p.World);
        p.Steed = steed;
        if (steed.Owner == p.Key)
            p.Companion = steed.Kind.Seed;
        p.Race = default;
        (p.State.Flyer, p.State.FlyerBreath, p.State.FlyerHealth) = (steed.Kind.Seed, breath, Percent(steed.Health, steed.Kind));
        ShowHeld(p);
    }

    private static byte Percent(float health, FlyerKind kind) => (byte)Math.Clamp(MathF.Ceiling(100f * health / kind.Health), 1f, 100f);

    /// <summary>It is theirs from now on.</summary>
    private void GiveIn(ServerPlayer p, Steed steed)
    {
        steed.Wild = null;
        steed.Owner = p.Key;
        p.Companion = steed.Kind.Seed;
        p.Trust = default;
        p.LeftAMark = true;
        Tell(p, FlyerNews.Tamed, steed.Kind);
    }

    // --- Riding one --------------------------------------------------------------------------------

    /// <summary>Gets on a tame one that waits.</summary>
    private void Mount(ServerPlayer p, uint id, in ObjectForm form)
    {
        ushort frame = Objects!.FrameOf(id);
        if (p.State is not { Burden: Burden.None, Climbing: false } || frame != p.State.Frame || Objects.IsMoving(id) || Objects.PoseOf(id) is not { } pose
            || form.DistanceOutside(pose, p.World + new Vector3(0f, 0.9f, 0f)) > GetOnReach || !SeesPart(p, id) || !StandsFirm(p) || !MayHaul(p) || !CanGetTo(p, pose.Position))
            return;
        var (owner, health) = Objects.FlyerOf(id);
        if (owner != p.Key && !_book.SameClan(owner, p.Key))
        {
            Tell(p, FlyerNews.NotYours, form.Flyer);
            return;
        }
        var stands = Frames.At(frame, CurrentTick).ToLocal(pose);
        Vector3 local = stands.Position;
        float facing = MountShape.FacingOf(stands);
        Objects.Remove(id);
        p.LeftAMark = true;
        // Getting off for a moment is no rest.
        ushort breath = form.Flyer.Breath;
        if (_winded.Remove(id, out var left))
            breath = (ushort)Math.Min(breath, left.Breath + (long)(CurrentTick - left.Since) * Locomotion.RestOf(form.Flyer));
        GetOnto(p, new Steed(form.Flyer, id) { Owner = owner, Health = health, Perch = (frame, local, facing) }, local + new Vector3(0f, Locomotion.FlyerBelow, 0f), facing, breath);
    }

    /// <summary>How much breath tame ones had when they were left, and when that was. Not saved, as they are rested long before anyone is back.</summary>
    private readonly Dictionary<uint, (ushort Breath, uint Since)> _winded = [];

    /// <summary>Follows up on what the last steps did to someone and what they fly on.</summary>
    private void UpdateSteed(ServerPlayer p)
    {
        if (p.Steed is not { } steed)
            return;
        if (p.State.Burden != Burden.Flyer)
        {
            LeaveSteed(p);
            return;
        }
        if (steed.Wild != null && p.State.Buck == 0)
            GiveIn(p, steed);
        if (p.State.Grounded && steed.Wild == null)
            steed.Perch = (p.State.Frame, p.State.Position - new Vector3(0f, Locomotion.FlyerBelow, 0f), p.State.Facing);
        p.State.FlyerHealth = Percent(steed.Health, steed.Kind);
        p.LastFlyerBreath = p.State.FlyerBreath;
    }

    /// <summary>Where a tame one goes if its rider is gone, measured from the island there, or null if it finds nowhere.</summary>
    /// <param name="near">Whether it takes the nearest land there is rather than going back to where it last stood.</param>
    private (ushort Frame, Vector3 At, float Facing)? WaitsAt(ServerPlayer p, Steed steed, bool near = false)
    {
        float facing = FacingOf(p);
        Vector3 below = new(0f, Locomotion.FlyerBelow, 0f);
        if (p.State.Grounded)
            return (p.State.Frame, p.State.Position - below, p.State.Facing);
        if (p.World.Y < _options.VoidHeight)
            return null;
        // Close below, or far below if it has no place to go back to
        if (Under(LandsBelow) is { } close && Stays(close.Frame))
            return close;
        if (!near && steed.Perch is { } perch && Stays(perch.Frame))
            return perch;
        if (Under(DeepestFall) is { } far && Stays(far.Frame))
            return far;
        if (Islands?.LandingFrom(p.World + new Vector3(0f, 2000f, 0f), 50f, Locomotion.MaxStamina, CurrentTick, StaysFor) is not var (land, at))
            return steed.Perch;
        // On top of whatever is built at the edge
        if (land == 0 && Builds?.PiecesNear(at, 12f).Any() == true && _collision.Ray(at + new Vector3(0f, HighestRoof, 0f), at + new Vector3(0f, 0.1f, 0f), out var top))
            at = top;
        return (land, Frames.At(land, CurrentTick).ToLocal(at), facing);

        (ushort Frame, Vector3 At, float Facing)? Under(float depth)
        {
            Vector3 deep = p.World - new Vector3(0f, depth, 0f);
            bool solid = _collision.Ray(p.World, deep, out var ground, out ushort ship);
            if (_collision.WaterAt(p.World, out _) - Locomotion.FlyerDraft is var water && water > deep.Y && !(solid && ground.Y > water))
                return (0, p.World with { Y = water }, facing);
            if (!solid)
                return null;
            ushort on = Frames.FrameOf(ground, ship, p.State.Frame, CurrentTick);
            Placed lies = Frames.At(on, CurrentTick);
            return (on, lies.ToLocal(ground), lies.FacingIn(facing));
        }
    }

    /// <summary>Nothing is sent to wait on an island that leaves or falls sooner than this.</summary>
    private const uint StaysFor = 60 * SimConfig.TickRate;

    private bool Stays(ushort frame) => frame == 0 || (Islands?.All.TryGetValue(frame, out var island) == true ? CurrentTick + StaysFor < island.LeavesAt : Frames.Has(frame));

    /// <summary>What becomes of what someone flew on without them.</summary>
    private void LeaveSteed(ServerPlayer p)
    {
        if (p.Steed is not { } steed)
            return;
        p.Steed = null;
        if (steed.Wild is { } wild)
        {
            if (wild.Frame == 0 || Frames.Get(wild.Frame) != null)
                _wild[wild.Id] = wild.ReturnsFrom(p.World, Frames, CurrentTick);
            TellWild();
            Tell(p, FlyerNews.Thrown, steed.Kind);
            return;
        }
        Objects!.Forget(steed.Id);
        if (steed.Health <= 0f)
            return;
        if (WaitsAt(p, steed) is not var (frame, at, facing))
        {
            Tell(p, FlyerNews.Gone, steed.Kind);
            return;
        }
        uint waits = Objects.AddFlyer(frame, MountShape.Pose(at, facing), steed.Kind, steed.Owner, steed.Health);
        foreach (uint old in _winded.Where(w => CurrentTick - w.Value.Since > 60 * SimConfig.TickRate).Select(w => w.Key).ToList())
            _winded.Remove(old);
        _winded[waits] = (p.LastFlyerBreath, CurrentTick);
        // Whoever gets off for a moment finds it where they left it.
        _sits[waits] = new Sits(CurrentTick, CurrentTick + WaitsFor, null);
        if (Vector3.Distance(Frames.At(frame, CurrentTick).ToWorld(at), p.World) > 6f)
            Tell(p, FlyerNews.Waits, steed.Kind);
    }

    private void GetOffFlyer(ServerPlayer p)
    {
        if (!MayHaul(p))
            return;
        bool stood = p.State.Grounded;
        float facing = FacingOf(p);
        LetGo(p);
        if (!stood)
        {
            // Off to go on falling, or to open a glider
            p.State.Set(MoveFlags.JumpHeld, true);
            ShowHeld(p);
            return;
        }
        p.State.Velocity = Vector3.Zero;
        (float sin, float cos) = MathF.SinCos(facing);
        Vector3 left = new(-cos, 0f, sin), behind = new(sin, 0f, cos);
        foreach (var way in (ReadOnlySpan<Vector3>)[left, -left, behind, -behind])
        {
            if (_collision.Sweep(p.World, way * StepOff, out _) || !_collision.Sweep(p.World + way * StepOff, new Vector3(0f, -2.2f, 0f), out var floor))
                continue;
            Vector3 aside = way * StepOff + floor.Travel;
            p.State.Position += Frames.At(p.State.Frame, CurrentTick).In(aside);
            p.World += aside;
            break;
        }
        _grid.Set(p.Id, p.World);
        ShowHeld(p);
    }

    /// <summary>Whoever leaves in the middle of a flight is set down first.</summary>
    private void BringDown(ServerPlayer p)
    {
        if (p.Steed is not { Wild: null } steed || p.State.Grounded || WaitsAt(p, steed, near: true) is not var (frame, at, facing))
            return;
        (p.State.Frame, p.State.Position, p.State.Velocity, p.State.Facing) = (frame, at + new Vector3(0f, Locomotion.FlyerBelow, 0f), default, facing);
        p.State.Set(MoveFlags.Grounded, true);
        p.World = PlaceOf(p);
    }

    /// <summary>How someone is saved who is in the air on something, so that nobody falls into the void if the server stops.</summary>
    private MoveState Landing(ServerPlayer p)
    {
        var state = p.State;
        if (p.Steed is { Wild: null } steed && !state.Grounded && WaitsAt(p, steed) is var (frame, at, facing))
        {
            (state.Frame, state.Position, state.Velocity, state.Facing) = (frame, at, default, facing);
            state.Set(MoveFlags.Grounded, true);
        }
        return state;
    }

    /// <summary>Adds what people fly on to a save, where it would wait for them.</summary>
    private void SaveSteeds(WorldChanges changes)
    {
        foreach (var p in _players.Values)
            if (p.Steed is { Wild: null } steed && WaitsAt(p, steed) is var (frame, at, facing))
                changes.Objects.Add(new SavedObject(steed.Id, steed.Kind.Form, MountShape.Pose(at, facing), frame != 0, [], 0, frame, steed.Owner, steed.Health));
        foreach (var (steed, flight, holds) in _flights.Values)
            changes.Objects.Add(new SavedObject(steed.Id, steed.Kind.Form, MountShape.Pose(flight.End, flight.Facing), holds || flight.To != 0, [], 0, flight.To, steed.Owner, steed.Health));
    }

    // --- Hurting one -------------------------------------------------------------------------------

    /// <summary>Hurts what someone flies on. If it dies, they fall.</summary>
    private void StrikeSteed(ServerPlayer rider, float damage, ServerPlayer? by)
    {
        // Whoever holds on to a wild one is hurt in its place.
        if (rider.Steed is not { Wild: null } steed || damage <= 0f || _options.Data.Combat is not { } rules || InPeace(rider, rules))
            return;
        steed.Health -= damage;
        if (by != null)
            Tell(by, FlyerNews.Struck, steed.Kind, steed.Health <= 0f ? 0 : Percent(steed.Health, steed.Kind));
        if (steed.Health > 0f)
        {
            rider.State.FlyerHealth = Percent(steed.Health, steed.Kind);
            return;
        }
        Tell(rider, FlyerNews.Killed, steed.Kind);
        LetGo(rider);
        ShowHeld(rider);
    }

    /// <summary>The same for one that waits for its owner. Theirs is never hurt by mistake.</summary>
    private void StrikeWaiting(uint id, float damage, ServerPlayer? by)
    {
        if (Objects?.FormOf(id) is not { Kind: ObjectKind.Flyer } form || damage <= 0f || _options.Data.Combat is not { } rules)
            return;
        var (owner, health) = Objects.FlyerOf(id);
        if (owner == by?.Key || by != null && InPeace(by, rules) || Objects.FrameOf(id) == 0 && Objects.PoseOf(id) is { } pose && _terrain?.Map.Land.Starts.Any(s => new Vector2(s.X - pose.Position.X, s.Z - pose.Position.Z).Length() < rules.Peace) == true)
            return;
        health -= damage;
        if (by != null)
            Tell(by, FlyerNews.Struck, form.Flyer, health <= 0f ? 0 : Percent(health, form.Flyer));
        if (health > 0f)
        {
            Objects.SetHealth(id, health);
            return;
        }
        Objects.Remove(id);
        if (_byPeer.Values.FirstOrDefault(p => p.Key == owner) is { } theirs)
            Tell(theirs, FlyerNews.Killed, form.Flyer);
    }

    /// <summary>A waiting one that a blow would hit, or 0.</summary>
    private uint WaitingInFront(ServerPlayer attacker, Vector3 forward, float reach)
    {
        foreach (uint id in Objects?.Flyers ?? [])
        {
            var pose = Objects!.PoseOf(id)!.Value;
            Vector3 to = pose.Position - attacker.World;
            if (to.LengthSquared() < 36f && Objects.FormOf(id)!.Value.DistanceOutside(pose, attacker.World + new Vector3(0f, 0.9f, 0f)) < reach - 0.4f
                && (to with { Y = 0f } is var flat && (flat.Length() < 0.6f || Vector3.Dot(flat, forward) > AttackHalfAngleCos * flat.Length())) && Sees(attacker, pose.Position + new Vector3(0f, 0.7f, 0f)))
                return id;
        }
        return 0;
    }
}
