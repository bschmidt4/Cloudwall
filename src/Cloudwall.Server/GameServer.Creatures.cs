using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Server;

/// <summary>Animals: telling players about the ones nearby, and hunting them.</summary>
public sealed partial class GameServer
{
    private const float SeeCreatures = 110f, LoseCreatures = 130f;
    private const int CreaturesEvery = 15;

    /// <summary>Null where no animals live.</summary>
    public WorldCreatures? Creatures { get; private set; }
    /// <summary>The animals of each cloud island.</summary>
    private readonly Dictionary<ushort, WorldCreatures> _herds = [];
    /// <summary>With nobody this close to the middle of an island, its animals stand still.</summary>
    private const float HerdSleeps = 260f;
    private uint _nextCreature = 1;
    private readonly List<Vector3> _people = [];
    private readonly List<WorldCreatures.Person> _scary = [], _prey = [];
    /// <summary>What a guard costs that stops an animal, compared with a blow of a person.</summary>
    private const float AnimalCrush = 1.5f;

    private void StartCreatures()
    {
        if (_terrain == null || _options.Data.Animals is not { } rules)
            return;
        Creatures = new WorldCreatures(_terrain.Map, rules, _collision.WallBetween, (at, reach) => Objects?.NearestFire(at, reach, _ => true) != null, _options.Tame, ids: () => _nextCreature++);
        Follow(Creatures);
        StartTraders();
        StartBands();
    }

    private void SettleHerd(WorldIslands.Island island)
    {
        if (_herds.ContainsKey(island.Id) || Creatures == null)
            return;
        Vector3 Here() => Frames.At(island.Id, CurrentTick).Middle;
        var herd = _herds[island.Id] = new WorldCreatures(_terrain!.Map, _options.Data.Animals!, (a, b) => _collision.WallBetween(a + Here(), b + Here()),
            (at, reach) => Objects?.NearestFire(at + Here(), reach, _ => true) != null, _options.Tame, island.Shape, island.Id, () => _nextCreature++);
        Follow(herd);
        herd.Settle(CurrentTick);
        SettleHideout(island, herd);
        SettleTown(island, herd);
    }

    private void LoseHerd(ushort island)
    {
        if (_hideouts.Remove(island, out var hideout))
        {
            _campings.Remove(hideout);
            _welcomed.RemoveWhere(w => w.Island == island);
        }
        _orders.Remove(island);
        _forts.Remove(island);
        _beasts.Remove(island);
        _presents.RemoveWhere(p => p.Island == island);
        if (!_herds.Remove(island, out var herd))
            return;
        foreach (var c in herd.All.Values)
            Vanish(c, killed: false);
    }

    /// <summary>All animals, of the land and of every island.</summary>
    private IEnumerable<WorldCreatures> Herds => Creatures == null ? [] : _herds.Values.Prepend(Creatures);

    private WorldCreatures HerdOf(WorldCreatures.Creature c) => c.Frame != 0 ? _herds[c.Frame] : Creatures!;

    private WorldCreatures.Creature? CreatureOf(uint id)
    {
        foreach (var herd in Herds)
            if (herd.All.TryGetValue(id, out var c))
                return c;
        return null;
    }

    /// <summary>For tests: the animals of an island.</summary>
    internal WorldCreatures? HerdOn(ushort island) => _herds.GetValueOrDefault(island);

    /// <summary>Where an animal is in the world.</summary>
    /// <param name="tick">When it was in that place.</param>
    /// <param name="island">The moment for which to say where its island is.</param>
    private Vector3 PlaceOf(WorldCreatures.Creature c, double tick, double island) => Frames.At(c.Frame, island).ToWorld(HerdOf(c).PositionOf(c, tick));

    private void Vanish(WorldCreatures.Creature c, bool killed)
    {
        _writer.Begin(MessageType.CreaturesLeave).Bool(killed);
        _writer.VarUInt(1);
        _writer.VarUInt(c.Id);
        SendToWatchers(c.Id);
        foreach (var p in _byPeer.Values)
            p.Creatures.Remove(c.Id);
    }

    private void Follow(WorldCreatures herd)
    {
        herd.Strikes += Maul;
        herd.Wields = c => (c.Look != 0 && !WorldCreatures.IsMimic(c.Rules.Kind) ? Caravan.Of(c.Rules.Kind, c.Look) : ShapeOf(c.Frame)?.People)?.ArmsOf(c.Rules.Kind, c.Look != 0 ? c.Number : c.Id).Weapon.Family ?? FindSort.Blade;
        herd.Left += Vanish;
        herd.Bitten += c =>
        {
            _writer.Begin(MessageType.CreatureHurt).VarUInt(c.Id);
            _writer.Bool(false);
            SendToWatchers(c.Id);
        };
        herd.Turned += c =>
        {
            _writer.Begin(MessageType.CreatureGo).VarUInt(c.Id);
            c.Trail.Latest.Write(_writer);
            SendToWatchers(c.Id);
        };
    }

    private void SendToWatchers(uint id)
    {
        foreach (var p in _byPeer.Values)
            if (p.Creatures.Contains(id))
                Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Whether animals and people behave as at night.</summary>
    private bool IsNight => _options.Data.Living is { } living && DayTime.Daylight(DayTime.At(DaySeconds, living.DayMinutes)) < 0.3f;

    private void UpdateCreatures()
    {
        if (Creatures == null)
            return;
        _people.Clear();
        _scary.Clear();
        _prey.Clear();
        foreach (var p in _players.Values)
        {
            // From an island people see the animals on the shore, which must not come or go before their eyes.
            _people.Add(p.World);
            if (p.State.Frame != 0)
                continue;
            // Nobody in a cellar scares anything, but the animals above are still there when they come up.
            bool below = Underground(p.World);
            _prey.Add(PreyOf(p, below));
            if (!below)
                _scary.Add(_prey[^1]);
        }
        bool night = IsNight;
        Creatures.Update(CurrentTick, _people, _scary, _prey, night);
        foreach (var (island, herd) in _herds)
        {
            var on = Frames.At(island, CurrentTick);
            Vector3 here = on.Middle;
            // Those behind guns see whoever they could shoot at.
            float sleeps = _forts.TryGetValue(island, out var fort) ? MathF.Max(HerdSleeps, fort.Island.Frame.Radius + GunSpot.Reach + 20f) : HerdSleeps;
            if (herd.All.Count == 0 || !_players.Values.Any(p => Vector3.DistanceSquared(p.World, here) < sleeps * sleeps))
                continue;
            _people.Clear();
            _prey.Clear();
            foreach (var p in _players.Values)
                if (p.State.Frame == island)
                {
                    _people.Add(p.State.Position);
                    _prey.Add(PreyOf(p, below: false));
                }
                else if (FrameTable.IsShip(island) && Vector3.DistanceSquared(p.World, here) < CrewSees * CrewSees)
                    _prey.Add(PreyOf(p, below: p.State.Frame == 0 && Underground(p.World)) with { At = on.ToLocal(p.World), Elsewhere = true, Facing = null });
            herd.Update(CurrentTick, _people, _prey, _prey, night);
        }
        // The same for everyone who is shown them now, so it is worked out only once.
        _where.Clear();
        foreach (var herd in Herds)
            foreach (var c in herd.All.Values)
                _where.Add((c, c.Frame, c.Trail.At(CurrentTick)));
        foreach (var p in _byPeer.Values)
            if ((p.Id + CurrentTick) % CreaturesEvery == 0)
                ShowCreatures(p);
    }

    /// <summary>How much closer clothes let someone come to animals. Each takes its share of what the others leave.</summary>
    private float HiddenBy(Pack pack)
    {
        float seen = 1f;
        foreach (var s in pack.Worn)
            if (!s.Empty)
                seen *= 1f - _options.Data.KindOf(s).Hides;
        return MathF.Min(0.8f, 1f - seen);
    }

    private WorldCreatures.Person PreyOf(ServerPlayer p, bool below) => new(p.Id, p.State.Position,
        p.State.Swimming || _options.Data.Combat is not { } rules || InPeace(p, rules), below ? _terrain!.Map.Inside(p.World)?.Cellar.Id ?? uint.MaxValue : 0, p.State.Gliding || p.State is { Burden: Burden.Flyer, Grounded: false },
        1f - (1f - HiddenBy(p.Pack)) * Weakly(p, Flaw.Noise), p.LooksAt, OfferedBy(p), Does: DoingOf(p), Pace: new Vector2(p.State.Velocity.X, p.State.Velocity.Z).Length(), Says: p.Gesture, SaysSince: p.GestureSince, Sneaks: p.State.Crouching, InGrass: p.State.Crouching && !below && InGrass(p));

    /// <summary>What whoever fights them can see them do.</summary>
    private static WorldCreatures.Act DoingOf(ServerPlayer p)
    {
        var does = p.State.Has(MoveFlags.Guarding) ? WorldCreatures.Act.Guards : WorldCreatures.Act.None;
        var held = p.Pack.KindIn(p.Hand);
        bool shoots = held?.Bow != null || held?.Loads != null;
        if (p.State.Has(MoveFlags.Winding))
            does |= WorldCreatures.Act.Winds | (shoots ? WorldCreatures.Act.Aims : 0);
        return p.State.Has(MoveFlags.Down) ? does | WorldCreatures.Act.Lies : does;
    }

    /// <summary>An animal strikes at everyone in front of it. Sleepers are left alone.</summary>
    private void Maul(WorldCreatures.Creature c)
    {
        if (_options.Data.Combat is not { } rules || c.Rules.Attack is not { } attack)
            return;
        if (attack.Range > 0f)
        {
            LooseAt(c, attack);
            return;
        }
        var leg = c.Trail.LegAt(CurrentTick);
        Vector3 at = PlaceOf(c, CurrentTick, CurrentTick);
        // On a ship it faces along the deck.
        (float sin, float cos) = MathF.SinCos(Frames.At(c.Frame, CurrentTick).FacingOut(leg.Facing));
        var forward = new Vector3(-sin, 0f, -cos);
        // People strike like players do, but beasts just at whatever is in front of them.
        Strike? strike = IsPerson(c.Rules.Kind) || c.Rules.Kind == CreatureKind.Mimic && !c.Ambushes ? c.Strike : null;
        var kind = (strike ?? default).Kind();
        float wide = strike == null ? AttackHalfAngleCos : kind.Cos, further = strike == Cloudwall.Shared.Sim.Strike.Thrust ? WorldCreatures.SpearFurther : 0f;
        foreach (var p in _players.Values.ToList())
        {
            if (p.State.Frame != c.Frame || c.Struck.Contains(p.Id) || InPeace(p, rules))
                continue;
            Vector3 to = p.World - at;
            if (MathF.Abs(to.Y) > WorldCreatures.Tall)
                continue;
            to.Y = 0f;
            float distance = to.Length();
            if (distance > (c.Ambushes ? MathF.Max(c.Reach, WorldCreatures.Lunge) : c.Reach) + further + (c.Thrusts ? WorldCreatures.ThrustReach : 0f) || distance > 0.5f && !c.Lands && !InTheWay(distance, Vector3.Dot(to, forward) / distance, wide, Locomotion.CapsuleRadius)
                || _collision.WallBetween(at + new Vector3(0f, 0.6f, 0f), p.World + new Vector3(0f, 1f, 0f)))
                continue;
            c.Struck.Add(p.Id);
            bool above = strike == Cloudwall.Shared.Sim.Strike.Overhead;
            float damage = attack.Damage * (c.Ambushes ? MathF.Min(1.2f, c.Strength) : c.Strength) * (above ? WorldCreatures.OverheadDamage : 1f);
            var result = Defend(at, attack.Breaks || above, AnimalCrush * kind.Crush, p, ref damage, kind.Leak);
            if (result == BlowResult.Parried)
            {
                HerdOf(c).Stun(c, CurrentTick, CombatRules.ParriedCreatureTicks);
                Shield(p);
            }
            if (Warded(p, ref damage))
                result = BlowResult.Warded;
            Absorb(p, ref damage);
            // The surprise alone kills nobody.
            if (c.Ambushes)
                damage = MathF.Min(damage, MathF.Max(0f, p.Vitals.Health - 5f));
            _writer.Begin(MessageType.Hit).UInt32(0);
            _writer.UInt32(p.Id);
            _writer.Bool(false);
            _writer.Byte((byte)result);
            Send(p.Peer, Delivery.Reliable);
            ShowBlow(new BlowNews(0, c.Id, p.Id, 0, result, strike), p, c.Id);
            Stopped(p, result, null, c);
            // What a guard lets through is a scratch, and no sting.
            if (damage > 0f && attack.Poison > p.Vitals.Poison && result is BlowResult.Hit or BlowResult.Broken)
                (p.Vitals.Poison, p.PoisonedBy) = (attack.Poison, null);
            if (Hurt(p, damage, c.Band?.Kind == WorldCreatures.BandKind.Order ? DeathCause.Warrior : CauseOf(c.Rules.Kind), at))
                continue;
            Push(p, distance > 0.1f ? to / distance : forward, result, strike);
            if (result != BlowResult.Hit)
                continue;
            if (c.Rules.Kind == CreatureKind.Boar || c.Ambushes && c.Rules.Kind == CreatureKind.Mimic)
                KnockDown(p, forward * 5f + new Vector3(0f, 3f, 0f));
        }
    }

    private static DeathCause CauseOf(CreatureKind kind) => kind switch
    {
        CreatureKind.Boar => DeathCause.Boar, CreatureKind.Wolf => DeathCause.Wolf, CreatureKind.Bear => DeathCause.Bear,
        CreatureKind.Scorpion => DeathCause.Scorpion, CreatureKind.Cat => DeathCause.Cat, CreatureKind.Toad => DeathCause.Toad, CreatureKind.Lizard => DeathCause.Lizard,
        CreatureKind.Guard => DeathCause.Guard, CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief => DeathCause.Bandit, CreatureKind.Villager => DeathCause.Stone, CreatureKind.Mimic or CreatureKind.Snapper => DeathCause.Mimic, _ => DeathCause.Crawler,
    };

    private bool OnSummon(ServerPlayer p, ref PacketReader r)
    {
        var kind = (CreatureKind)r.Byte();
        if (!r.Complete)
            return false;
        if (kind == CreatureKind.Trader && p.State.Frame == 0 && Creatures?.Parties.Count > 0)
        {
            Creatures.Fetch(new Vector2(p.World.X, p.World.Z), 20f, CurrentTick, _options.Caravans?.Invoke(Biome.Meadow) ?? 0);
            return true;
        }
        if (kind is CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief)
        {
            SummonBandits(p, kind);
            return true;
        }
        if (Creatures == null || p.State.Frame != 0 && !_herds.ContainsKey(p.State.Frame) || _options.Data.Animals!.Kinds.FirstOrDefault(k => k.Kind == kind) is not { } rules)
            return true;
        (float sin, float cos) = MathF.SinCos(FacingOf(p));
        var herd = p.State.Frame != 0 ? _herds[p.State.Frame] : Creatures;
        var there = new Vector2(p.State.Position.X - sin * 12f, p.State.Position.Z - cos * 12f);
        uint cave = p.State.Frame == 0 && Underground(p.World) ? _terrain!.Map.Inside(p.World)?.Cellar.Id ?? 0 : 0;
        // Close by in a tunnel, or it would be inside the rock.
        if (cave != 0)
            there = new Vector2(p.World.X - sin * 4f, p.World.Z - cos * 4f);
        for (int i = rules.Attack?.PackLeast ?? 1; i > 0; i--)
            herd.Add(rules, there + new Vector2(i - 1, 0f), CurrentTick, cave: cave);
        return true;
    }

    private readonly List<WorldCreatures.Creature> _appeared = [];
    private readonly List<uint> _vanished = [];

    /// <summary>Where every animal is on its frame at this tick.</summary>
    private readonly List<(WorldCreatures.Creature Animal, ushort Frame, Vector2 At)> _where = [];

    private void ShowCreatures(ServerPlayer p)
    {
        _appeared.Clear();
        _vanished.Clear();
        // They stand here herd by herd, and each herd is on one frame.
        ushort frame = 0;
        Vector3 there = p.World;
        foreach (var (c, on, at) in _where)
        {
            if (on != frame)
                (frame, there) = (on, Frames.At(on, CurrentTick).ToLocal(p.World));
            float distance = Vector2.DistanceSquared(at, new Vector2(there.X, there.Z));
            // Most are far from everyone.
            if (distance >= LoseCreatures * LoseCreatures && p.Creatures.Count == 0)
                continue;
            bool known = p.Creatures.Contains(c.Id);
            float limit = known ? LoseCreatures : SeeCreatures;
            bool near = distance < limit * limit;
            if (near && !known)
                _appeared.Add(c);
            else if (!near && known)
                _vanished.Add(c.Id);
        }
        if (_vanished.Count > 0)
        {
            _writer.Begin(MessageType.CreaturesLeave).Bool(false);
            _writer.VarUInt((uint)_vanished.Count);
            foreach (uint id in _vanished)
            {
                p.Creatures.Remove(id);
                _writer.VarUInt(id);
            }
            Send(p.Peer, Delivery.Reliable);
        }
        if (_appeared.Count == 0)
            return;
        _writer.Begin(MessageType.CreaturesEnter).VarUInt((uint)_appeared.Count);
        foreach (var c in _appeared)
        {
            p.Creatures.Add(c.Id);
            _writer.VarUInt(c.Id);
            _writer.Byte((byte)c.Rules.Kind);
            _writer.VarUInt(c.Cave);
            _writer.VarUInt(c.Frame);
            _writer.VarUInt(c.Look);
            if (c.Look != 0)
                _writer.Byte(c.Number);
            _writer.Byte((byte)Math.Clamp(MathF.Round((c.Strength - 1f) * 100f), 0f, 255f));
            c.Trail.Latest.Write(_writer);
        }
        Send(p.Peer, Delivery.Reliable);
    }

    private static bool IsPerson(CreatureKind kind) => Islanders.IsPerson(kind);

    /// <summary>Everything that someone wore and held, as worn as it was.</summary>
    private List<ItemStack> GearOf(WorldCreatures.Creature c)
    {
        var all = new List<ItemStack>();
        // Those of stone wear nothing that anyone could take off.
        if (!IsPerson(c.Rules.Kind) || c.Party?.Folk == IslandFolk.Haunted || (c.Look != 0 ? Caravan.Of(c.Rules.Kind, c.Look) : ShapeOf(c.Frame)?.People) is not { } looks)
            return all;
        uint who = c.Look != 0 ? c.Number : c.Id;
        void Take(string id, Find find)
        {
            if (id == "" || _options.Data.Find(id) is not { } item)
                return;
            var stack = GameData.New(item, 1) with { Find = find };
            int uses = _options.Data.KindOf(stack).Uses;
            all.Add(stack with { Wear = (ushort)(uses * (0.35f + 0.5f * Random.Shared.NextSingle())) });
        }
        var (arms, worn) = (looks.ArmsOf(c.Rules.Kind, who), looks.OutfitOf(c.Rules.Kind, who));
        Take(arms.Held, arms.Weapon);
        Take(arms.Shield, arms.Guard);
        foreach (var find in new[] { worn.Hat, worn.Top, worn.Legs, worn.Feet, worn.Hands, worn.Back })
            if (find.Made)
                Take(find.ItemId, find);
        // Bandits have theirs in rules.json.
        if (c.Rules is { Kind: CreatureKind.Guard, Attack.Range: > 0f } && _options.Data.Items.FirstOrDefault(i => i.Arrow != null) is { } arrow)
            all.Add(new ItemStack(arrow.Index, (ushort)Random.Shared.Next(4, 11)));
        return all;
    }

    /// <summary>How much of a blow gets past the claws of a scorpion.</summary>
    private const float PastClaws = 0.2f;
    private const uint BrokenGuardTicks = 36;

    /// <summary>The animal in front that a blow reaches, where the attacker saw it: whichever they aim at, or else the nearest.</summary>
    private (WorldCreatures.Creature Animal, float Distance, bool Aimed)? CreatureInFront(ServerPlayer p, double view, Vector3 forward, float reach, float wide)
    {
        (WorldCreatures.Creature Animal, float Distance, bool Aimed)? best = null;
        foreach (uint id in p.Creatures)
        {
            if (CreatureOf(id) is not { } c)
                continue;
            // Both stand on the same island, wherever that is by now.
            var at = PlaceOf(c, view, CurrentTick);
            Vector3 to = at - p.World;
            // Someone can reach up to the ceiling of a cave.
            if (MathF.Abs(to.Y) > MathF.Max(Locomotion.CapsuleHeight, Leg.Ceiling + 0.3f))
                continue;
            to.Y = 0f;
            var (radius, height) = ArrowFlight.SizeOf(c.Rules.Kind, c.Grown);
            // Large ones are reached where they begin, and not in their middle.
            float middle = to.Length(), distance = MathF.Max(0f, middle - radius + 0.3f), ahead = middle > 0.3f ? Vector3.Dot(to / middle, forward) : 1f;
            bool aimed = ahead >= AimedCos;
            if (distance > reach || !InTheWay(middle, ahead, wide, radius) || best is { } other && (aimed != other.Aimed ? other.Aimed : distance >= other.Distance)
                || !Sees(p, at + new Vector3(0f, height / 2f, 0f)))
                continue;
            best = (c, distance, aimed);
        }
        return best;
    }

    private void HitCreature(ServerPlayer p, WorldCreatures.Creature target)
    {
        if (WeaponOf(p) != null)
            WearTool(p);
        Tire(p);
        bool heavy = WeaponOf(p) != null && p.State.Has(MoveFlags.Heavy);
        Strike? strike = StrikeOf(p);
        _strike = strike;
        Wound(p, target, DamageOf(p, _options.Data.Combat ?? Harmless), heavy, surprise: p.State.Crouching ? Surprise : 0f);
        if (strike?.Runs() == true)
            Recover(p);
        if (CreatureOf(target.Id) != null)
            Landed(p, heavy, null, target);
        _strike = null;
    }

    /// <summary>What someone strikes an animal with in this moment, or null if it isn't a weapon.</summary>
    private Strike? _strike;

    /// <summary>Someone as an animal sees them. Whoever shoots from outside its island is out of its reach.</summary>
    private WorldCreatures.Person SeenFrom(WorldCreatures.Creature c, ServerPlayer p)
    {
        var by = PreyOf(p, p.State.Frame == 0 && Underground(p.World));
        return p.State.Frame == c.Frame ? by : by with { At = Frames.At(c.Frame, CurrentTick).ToLocal(p.World), Safe = true };
    }

    /// <summary>Not even traders can be harmed where new players arrive, nor from there, as nobody could fight back.</summary>
    private bool Protected(WorldCreatures.Creature c, bool peaceful) => c.Party != null && (peaceful || c.Frame == 0 && AtPeace(c.Trail.At(CurrentTick)));

    /// <summary>How much harder a blow is for someone who sleeps.</summary>
    private const float Unaware = 2.5f;
    /// <summary>The same for one that has no idea that someone sneaked up to it, and for an arrow that it never saw coming.</summary>
    private const float Surprise = 3f, FarSurprise = 2f;

    /// <summary>Hurts an animal, and leaves behind what it gives if that kills it.</summary>
    /// <param name="heavy">Whether it was a heavy strike.</param>
    /// <param name="peaceful">Whether it came from where nobody can be hurt. If left out, that is where the attacker is now.</param>
    /// <param name="surprise">How much harder it is if they crouched and the other has no idea of them, or 0 if that makes no difference.</param>
    private void Wound(ServerPlayer p, WorldCreatures.Creature target, float damage, bool heavy = false, bool? peaceful = null, float surprise = 0f)
    {
        if (Protected(target, peaceful ?? _options.Data.Combat is { } rules && InPeace(p, rules)))
            return;
        var herd = HerdOf(target);
        Vector3 where = PlaceOf(target, CurrentTick, CurrentTick), island = Frames.At(target.Frame, CurrentTick).Middle, there = Frames.At(target.Frame, CurrentTick).ToLocal(p.World);
        bool guarded = WorldCreatures.Guards(target, new Vector2(there.X, there.Z), CurrentTick);
        if (guarded && heavy && target.Rules.Kind == CreatureKind.Chief)
        {
            // No shield stops that.
            herd.Stun(target, CurrentTick, BrokenGuardTicks);
            guarded = false;
        }
        if (guarded)
            damage *= PastClaws;
        bool unseen = surprise > 0f && !guarded && herd.IsUnaware(target, SeenFrom(target, p) with { Sneaks = true }, CurrentTick);
        if (unseen || target.Asleep)
            damage *= MathF.Max(unseen ? surprise : 0f, target.Asleep ? Unaware : 0f);
        bool caught = TakeBack(p, target);
        _writer.Begin(MessageType.CreatureHurt).VarUInt(target.Id);
        _writer.Bool(guarded);
        SendToWatchers(target.Id);
        if (_strike != null || heavy || unseen)
            ShowBlow(new BlowNews(p.Id, 0, 0, target.Id, guarded ? BlowResult.Blocked : unseen ? BlowResult.Surprised : BlowResult.Hit, _strike), p, target.Id);
        if (!herd.Hurt(target, Math.Max(1, (int)MathF.Round(damage)), CurrentTick))
        {
            Provoke(target.Frame, p);
            herd.Provoke(target, SeenFrom(target, p), heavy && !guarded, CurrentTick);
            if (_strike is { } strike && !guarded)
                herd.Reel(target, CurrentTick, target.Trail.At(CurrentTick) - new Vector2(there.X, there.Z), strike.Kind());
            // Nobody holds it against someone that they caught a thief, nor another blow while it still runs.
            if (target.Party != null && !caught && CurrentTick >= target.RunsUntil)
                Robbed(p, target, killed: false);
            return;
        }
        p.LeftAMark = true;
        Provoke(target.Frame, p);
        Hunted(p, target.Rules.Kind);
        var loot = GearOf(target);
        loot.AddRange(KeptBy(target));
        if (target.Party != null)
            loot.AddRange(Robbed(p, target, killed: true));
        if (target.Band != null)
            Slew(p, target, where);
        foreach (var (item, count) in target.Rules.Gives)
            // Strong ones give more. A part of one more is a matter of luck.
            loot.Add(new ItemStack(item.Index, (ushort)Math.Min(count + (int)(count * MathF.Max(0f, target.Strength - 1f) + Random.Shared.NextSingle()), item.Stack)));
        if (RoomFor(1))
            Burst(target.Frame, where + new Vector3(0f, IsPerson(target.Rules.Kind) ? 0.9f : 0.5f, 0f), loot);
        Stir(p, Moment.Kill, at: where);
    }
}
