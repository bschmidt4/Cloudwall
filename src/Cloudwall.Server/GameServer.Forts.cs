using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>Islands with guns of their own. Each gun only fires as long as whoever stands behind it is alive, awake and has nobody to fight.</summary>
public sealed partial class GameServer
{
    /// <summary>What a hit does to a person. Someone who is well survives one, but not two or three.</summary>
    private const float FortBall = 55f, FortBolt = 38f;
    private const float FortBoltSpeed = 60f;
    private const uint FortLoads = 9 * SimConfig.TickRate, FortBoltLoads = 6 * SimConfig.TickRate, VolleyLoads = 14 * SimConfig.TickRate;
    /// <summary>For how long everyone can see where a gun points before it fires, and how long before that it stops following them.</summary>
    private const uint AimTicks = 40, SettledTicks = 11;
    /// <summary>With several guns, one after the other takes aim.</summary>
    private const uint NextAims = 14;
    /// <summary>For how long someone who was warned can still turn around, and for how long guns that were woken stay awake after everyone left.</summary>
    private const uint WarnedTicks = 10 * SimConfig.TickRate, AwakeTicks = 40 * SimConfig.TickRate;
    private const uint TellsAgain = 60 * SimConfig.TickRate, ForgetsTicks = 20 * SimConfig.TickRate;
    /// <summary>How far they miss at first, and at the end, in radians. With each shot they do a little better.</summary>
    private const float FortFirst = 0.09f, FortBest = 0.02f, FortLearns = 0.8f;
    private const int FortThinks = 3;

    internal sealed class FortGun(GunSpot spot, WorldCreatures.Creature crew)
    {
        public readonly GunSpot Spot = spot;
        public readonly WorldCreatures.Creature Crew = crew;
        public uint LoadedAt;
        /// <summary>When it fires at whom it is aimed at, or 0.</summary>
        public uint FiresAt;
        public uint Target;
        public (float Yaw, float Pitch)? Settled;
        public bool Warns;
    }

    internal sealed class Fort(WorldIslands.Island island, Town town, WorldCreatures.Band crew)
    {
        public readonly WorldIslands.Island Island = island;
        public readonly Town Town = town;
        public readonly WorldCreatures.Band Crew = crew;
        internal readonly List<FortGun> Guns = [];
        internal uint NextAim, AwakeUntil, LastSeen;
        internal float Spread = FortFirst;
        internal readonly Dictionary<uint, uint> Told = [], Warned = [];
        /// <summary>How often they have fired.</summary>
        public int Shots { get; internal set; }
    }

    private readonly Dictionary<ushort, Fort> _forts = [];
    internal Fort? FortOn(ushort island) => _forts.GetValueOrDefault(island);

    /// <summary>Someone who could be shot at.</summary>
    /// <param name="Key">The number of a player, or that of a ship and a little more than any player has.</param>
    private readonly record struct Mark(uint Key, Vector3 At, Vector3 Speed, bool Ship, bool Landed);
    private const uint ShipKeys = 0x8000_0000;

    private void ArmIsland(WorldIslands.Island island, WorldCreatures herd, Town town)
    {
        if (town.Defense == Defense.None || _options.Tame || _options.Data.ShipCannon == null || Bandits is not { } bandits)
            return;
        bool peaceful = town.Defense == Defense.Watch;
        var kind = peaceful ? Trade?.Guard ?? bandits.Bandit : bandits.Bandit;
        var crew = herd.ManGuns([.. town.Guns.Select(g => (kind, g.Post, g.Yaw))], CurrentTick, island.Shape.Far ? PirateRules?.Strength ?? 1f : 1f, peaceful, sleeps: town.Folk == IslandFolk.Drowsy);
        var fort = _forts[island.Id] = new Fort(island, town, crew);
        foreach (var (gun, who) in town.Guns.Zip(crew.Members))
            fort.Guns.Add(new FortGun(gun, who));
        herd.Beaten += band =>
        {
            if (band != crew)
                return;
            foreach (var p in _players.Values)
                if (p.State.Frame == island.Id)
                    Tell(p, TradeResult.GunsSilent);
        };
    }

    private void UpdateForts()
    {
        foreach (var fort in _forts.Values)
            if ((CurrentTick + fort.Island.Id) % FortThinks == 0)
                Defend(fort);
    }

    private void Defend(Fort fort)
    {
        if (fort.Crew.Members.Count == 0)
            return;
        var on = Frames.At(fort.Island.Id, CurrentTick);
        var all = Intruders(fort, on);
        if (fort.Town.Defense == Defense.Landing)
        {
            if (all.Any(a => a.Landed))
            {
                if (CurrentTick >= fort.AwakeUntil)
                    foreach (var p in _players.Values)
                        if (p.State.Frame == fort.Island.Id)
                            Tell(p, TradeResult.GunsWake);
                fort.AwakeUntil = CurrentTick + AwakeTicks;
            }
            if (CurrentTick >= fort.AwakeUntil)
                all.Clear();
        }
        if (all.Count > 0)
            fort.LastSeen = CurrentTick;
        else if (CurrentTick - fort.LastSeen > ForgetsTicks)
            fort.Spread = FortFirst;
        bool volley = fort.Town.Defense == Defense.Volley;
        int number = -1, aims = 0;
        foreach (var gun in fort.Guns)
        {
            number++;
            if (gun.Crew.Health <= 0 || !fort.Crew.Members.Contains(gun.Crew) || gun.Crew.Asleep || !gun.Crew.AtPost(CurrentTick))
            {
                (gun.FiresAt, gun.Settled) = (0, null);
                continue;
            }
            if (gun.FiresAt != 0)
            {
                Follow(fort, gun, number, all, on);
                continue;
            }
            if (all.Count == 0 || CurrentTick < gun.LoadedAt || CurrentTick < fort.NextAim)
                continue;
            foreach (var a in all.OrderBy(a => Vector3.Distance(a.At, gun.Spot.Middle)))
            {
                // One shot is the warning. Nobody else fires until they had time to turn around.
                if (fort.Town.Defense == Defense.Warning && fort.Warned.TryGetValue(a.Key, out uint until) && CurrentTick < until)
                    continue;
                if (Pointed(gun, a, AimTicks) is not { } way || Vector3.Distance(a.At, gun.Spot.Middle) > GunSpot.Reach || !Clear(gun, way, a, on))
                    continue;
                (gun.Target, gun.FiresAt, gun.Settled) = (a.Key, CurrentTick + AimTicks + (uint)(volley ? aims * 3 : 0), null);
                gun.Warns = fort.Town.Defense == Defense.Warning && !fort.Warned.ContainsKey(a.Key);
                if (gun.Warns)
                    // The others wait to see what happens.
                    fort.Warned[a.Key] = CurrentTick + AimTicks + WarnedTicks;
                TellAim(fort, number, way, fires: false);
                WorldCreatures.Post(gun.Crew, gun.Crew.Home, way.Yaw, works: true);
                foreach (var p in _players.Values)
                    if (fort.Town.Defense != Defense.Watch && (a.Ship ? p.State.Frame == a.Key - ShipKeys : p.Id == a.Key) && fort.Told.GetValueOrDefault(p.Id) <= CurrentTick)
                    {
                        fort.Told[p.Id] = CurrentTick + TellsAgain;
                        Tell(p, gun.Warns ? TradeResult.GunsWarn : TradeResult.GunsAim);
                    }
                aims++;
                break;
            }
            if (aims > 0 && !volley)
                fort.NextAim = CurrentTick + NextAims;
        }
        if (aims > 0 && volley)
            fort.NextAim = CurrentTick + AimTicks + VolleyLoads;
    }

    /// <summary>A gun that is being aimed goes on following its target, and then fires.</summary>
    private void Follow(Fort fort, FortGun gun, int number, List<Mark> all, in Placed on)
    {
        if (gun.Settled == null)
        {
            if (!all.Exists(a => a.Key == gun.Target))
            {
                gun.FiresAt = 0;
                return;
            }
            if (Pointed(gun, all.Find(a => a.Key == gun.Target), gun.FiresAt > CurrentTick ? gun.FiresAt - CurrentTick : 0) is not { } way)
            {
                gun.FiresAt = 0;
                return;
            }
            if (CurrentTick + SettledTicks >= gun.FiresAt)
                // From here on it doesn't turn any more. Whoever now goes another way is not where it points.
                gun.Settled = Missed(way, gun.Warns ? 0f : fort.Spread, gun.Warns);
            TellAim(fort, number, gun.Settled ?? way, fires: false);
            return;
        }
        if (CurrentTick < gun.FiresAt)
            return;
        var (yaw, pitch) = gun.Settled.Value;
        Vector3 ahead = GunSpot.Way(yaw, pitch), from = on.ToWorld(gun.Spot.Middle + ahead * GunSpot.Muzzle);
        var cannon = _options.Data.ShipCannon!;
        var bolts = gun.Spot.Bolts ? _options.Data.Ballista : null;
        Launch(null, 0, ArrowFlight.Launch(CurrentTick, from, on.Out(ahead) * SpeedOf(gun.Spot) + on.VelocityAt(from)), bolts != null
            ? new Shot(bolts.Aims.Ball, FortBolt, ShotLook.Harpoon, Breaks: bolts.Aims.Damage, OnlyShips: true)
            : new Shot(cannon.Ball, FortBall, ShotLook.Cannonball, Breaks: cannon.Damage, OnlyShips: true));
        if (bolts == null)
            TellShot(from, CannonHeard, cannon: true, except: null);
        TellAim(fort, number, (yaw, pitch), fires: true);
        fort.Shots++;
        if (!gun.Warns)
            fort.Spread = MathF.Max(FortBest, fort.Spread * FortLearns);
        (gun.FiresAt, gun.Settled) = (0, null);
        gun.LoadedAt = CurrentTick + (fort.Town.Defense == Defense.Volley ? VolleyLoads : gun.Spot.Bolts ? FortBoltLoads : FortLoads) + (uint)Random.Shared.Next(SimConfig.TickRate);
    }

    private float SpeedOf(in GunSpot gun) => gun.Bolts && _options.Data.Ballista != null ? FortBoltSpeed : _options.Data.ShipCannon!.Speed;

    private (float Yaw, float Pitch)? Pointed(FortGun gun, in Mark a, uint later) => gun.Spot.Towards(SpeedOf(gun.Spot), a.At, a.Speed, later * SimConfig.TickDelta);

    /// <param name="wide">For a warning: past them, where they can see it.</param>
    private static (float, float) Missed((float Yaw, float Pitch) way, float spread, bool wide)
    {
        if (wide)
            return (way.Yaw + (Random.Shared.Next(2) == 0 ? 0.2f : -0.2f), way.Pitch + 0.05f);
        // Mostly near the middle
        float Off() => (Random.Shared.NextSingle() + Random.Shared.NextSingle() - 1f) * spread;
        return (way.Yaw + Off(), way.Pitch + Off() * 0.6f);
    }

    /// <summary>Everyone the guns of an island are for, measured from the island.</summary>
    private List<Mark> Intruders(Fort fort, Placed on)
    {
        const float far = GunSpot.Reach + 20f;
        var all = new List<Mark>();
        var defense = fort.Town.Defense;
        float reach = far + fort.Town.Guns.Max(g => new Vector2(g.At.X, g.At.Z).Length());
        void Add(uint key, Vector3 at, Vector3 speed, bool ship, bool landed)
        {
            if (defense == Defense.Warning && fort.Warned.TryGetValue(key, out uint until))
            {
                if (CurrentTick < until && fort.Guns.All(g => g.FiresAt == 0 || g.Target != key))
                    return;
                if (CurrentTick > until + TellsAgain * 5)
                    fort.Warned.Remove(key);
            }
            all.Add(new Mark(key, on.ToLocal(at), on.In(speed - on.VelocityAt(at)), ship, landed));
        }
        foreach (var ship in _ships.Values)
        {
            var under = Under(ship);
            if (Vector3.Distance(under.Middle, on.Middle) > reach || ship.Home.Pieces.Count == 0)
                continue;
            bool pirates = _pirates.TryGetValue(ship.Id, out var raider) && Alive(raider) > 0;
            if (defense == Defense.Watch ? !pirates : pirates || ship.Moored || !_players.Values.Any(p => p.State.Frame == ship.Id && MayShootAt(p)))
                continue;
            // Another piece of it for each shot, but the same one while they aim
            var piece = ship.Home.Pieces.ElementAt((int)((CurrentTick / (AimTicks * 2)) * 7 % (uint)ship.Home.Pieces.Count));
            Vector3 at = under.ToWorld(ship.Home.MiddleOf(piece));
            Add(ShipKeys + ship.Id, at, under.VelocityAt(at), true, false);
        }
        if (defense is Defense.Watch or Defense.Ships)
            return all;
        foreach (var p in _players.Values)
        {
            if (!MayShootAt(p) || Vector3.Distance(p.World, on.Middle) > reach)
                continue;
            bool flies = p.State.Flags.HasFlag(MoveFlags.Gliding) || p.State.Burden == Burden.Flyer && !p.State.Grounded, here = p.State.Frame == fort.Island.Id;
            if (here ? !flies && defense == Defense.Gauntlet : !flies || p.State.Frame != 0)
                continue;
            Add(p.Id, p.World + new Vector3(0f, 0.9f, 0f), p.State.Velocity + Frames.At(p.State.Frame, CurrentTick).VelocityAt(p.World), false, here && !flies && p.State.Grounded);
        }
        return all;
    }

    private bool MayShootAt(ServerPlayer p) => p is { Asleep: false, Vitals.Dead: false, Soars: null, Watches: null } && _options.Data.Combat is { } rules && !InPeace(p, rules);

    /// <summary>Whether a ball would get there, past the walls and the ground of the island.</summary>
    private bool Clear(FortGun gun, (float Yaw, float Pitch) way, in Mark a, in Placed on)
    {
        Vector3 ahead = GunSpot.Way(way.Yaw, way.Pitch), from = gun.Spot.Middle + ahead * GunSpot.Muzzle;
        float speed = SpeedOf(gun.Spot), until = (new Vector2(a.At.X - from.X, a.At.Z - from.Z).Length() - (a.Ship ? 7f : 0.8f)) / (speed * MathF.Cos(way.Pitch));
        int steps = Math.Max(1, (int)MathF.Ceiling(until * speed / 8f));
        Vector3 before = on.ToWorld(from);
        for (int i = 1; i <= steps && until > 0f; i++)
        {
            float t = until * i / steps;
            Vector3 next = on.ToWorld(from + ahead * speed * t - new Vector3(0f, ArrowFlight.Gravity / 2f * t * t, 0f));
            if (_collision.Ray(before, next, out _))
                return false;
            before = next;
        }
        return true;
    }

    /// <summary>Where a gun points, for everyone near, or that it fires.</summary>
    private void TellAim(Fort fort, int number, (float Yaw, float Pitch) way, bool fires)
    {
        _writer.Begin(MessageType.GunAims).UInt16(fort.Island.Id);
        _writer.Byte((byte)number);
        _writer.Single(way.Yaw);
        _writer.Single(way.Pitch);
        _writer.Bool(fires);
        SendNear(fort.Island.Id);
    }
}
