using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Things that decide by luck. Dice, coins and jars are really thrown, and what they do goes by how they come to lie. Bad luck is dangerous, but it never
/// takes anything away from anyone, and never kills someone who is well by itself.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Dice, a coin or a jar on its way.</summary>
    private sealed class Throw(ServerPlayer by, Find find, uint begun)
    {
        public readonly ServerPlayer By = by;
        public readonly Find Find = find;
        public readonly uint Begun = begun;
        /// <summary>What was thrown. 0 for something that is gone.</summary>
        public readonly List<uint> Things = [];
        /// <summary>When all of it is taken away again, once it lies still.</summary>
        public uint? Until;
        public Vector3 Speed;
        /// <summary>Where it was last.</summary>
        public Vector3 At;
    }

    /// <summary>A music box that plays.</summary>
    private sealed class Stand(ServerPlayer by, Find find, ushort frame, Vector3 at, float yaw, uint ends, byte roll)
    {
        public readonly ServerPlayer By = by;
        public readonly Find Find = find;
        public readonly ushort Frame = frame;
        public readonly Vector3 At = at;
        public readonly float Yaw = yaw;
        public readonly uint Ends = ends;
        public readonly byte Roll = roll;
        public readonly HashSet<uint> Told = [];
    }

    private readonly List<Throw> _throws = [];
    private readonly List<Stand> _stands = [];
    /// <summary>When the luck of someone is back, for each sort of thing. By their key, or logging in again would bring it back.</summary>
    private readonly Dictionary<(string Key, BladeForm Form), uint> _luckRests = [];
    internal int ThrowCount => _throws.Count;
    internal int StandCount => _stands.Count;

    private const uint LongestThrow = 9 * SimConfig.TickRate, LiesFor = 4 * SimConfig.TickRate;
    private const byte HasteOfLuck = 25;
    private const float FoeNear = 40f;

    private bool OnTryLuck(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16();
        if (!r.Complete)
            return false;
        ref var s = ref p.State;
        if (!Holds(p, slot, item) || _options.Data.Luck is not { } rules || _options.Data.KindOf(p.Pack.All[slot]) is not { Family: FindSort.Luck, Toy: false, Find: { Made: true } find }
            || p.Asleep || p.Vitals.Dead || s.Burden != Burden.None || s.Climbing || s.Swimming || s.Gliding || s.Down > 0 || Deed.Handless(s.Now) || s.Under(Hex.Frozen) || Objects == null)
            return true;
        if (_options.Data.Combat is { } combat && InPeace(p, combat))
        {
            TellRest(p, 0);
            return true;
        }
        var key = (p.Key, find.Form);
        if (!p.God && _luckRests.GetValueOrDefault(key) is var ready && ready > CurrentTick)
        {
            TellRest(p, ready - CurrentTick);
            return true;
        }
        if (!RoomFor(4))
            return true;
        _luckRests[key] = CurrentTick + (uint)(rules.RestOf(find.Form) * SimConfig.TickRate);
        p.World = PlaceOf(p);
        switch (find.Form)
        {
            case BladeForm.Dice:
                Hurl(p, find, 2, 4.2f, 2.2f);
                break;
            case BladeForm.TwoFates:
                Hurl(p, find, 1, 1.2f, 6.5f);
                break;
            case BladeForm.Jar:
                p.Pack.UseUp(slot);
                PackChanged(p);
                Hurl(p, find, 1, 13f, 3f);
                break;
            case BladeForm.MusicBox:
                Put(p, find, rules.BoxSeconds, (byte)Luck.OfBox(find));
                break;
            case BladeForm.Deck:
                Draw(p, slot, find);
                break;
        }
        return true;
    }

    private void TellRest(ServerPlayer p, uint ticks)
    {
        _writer.Begin(MessageType.LuckRests).UInt16((ushort)Math.Min(ushort.MaxValue, (ticks + SimConfig.TickRate - 1) / SimConfig.TickRate));
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Tells everyone near what luck did.</summary>
    private void ShowLuck(ServerPlayer by, in Find find, ushort frame, Vector3 at, float yaw, byte roll, Fate fate, float seconds, HashSet<uint>? told = null)
    {
        Vector3 place = Frames.At(frame, CurrentTick).ToWorld(at);
        foreach (var p in _players.Values)
        {
            if (Vector3.DistanceSquared(p.World, place) > CastSeen * CastSeen || told?.Add(p.Id) == false)
                continue;
            _writer.Begin(MessageType.LuckSeen).VarUInt(by.Id);
            find.Write(_writer);
            _writer.VarUInt(frame);
            _writer.Vector3(at);
            _writer.Single(yaw);
            _writer.Byte(roll);
            _writer.Byte((byte)fate);
            _writer.Single(seconds);
            Send(p.Peer, Delivery.Reliable);
        }
    }

    // --- Throwing -------------------------------------------------------------------------------

    /// <summary>Lets something roll or fly out of a hand.</summary>
    private void Hurl(ServerPlayer p, in Find find, int count, float ahead, float up)
    {
        var toy = _options.Data.Items.First(i => i is { Toy: true, Family: FindSort.Luck });
        float yaw = p.LooksAt;
        Vector3 way = CannonRules.Way(yaw, 0f), side = new(-way.Z, 0f, way.X), hand = p.World + new Vector3(0f, 1.15f, 0f), out_ = way * 0.45f;
        if (_collision.WallBetween(hand, hand + way * 0.6f) || _collision.Ray(hand, hand + way * 0.6f, out _))
            out_ = default;
        // A jar goes where they look.
        if (find.Form == BladeForm.Jar)
            way = CannonRules.Way(yaw, Math.Clamp(p.Pitch, -1.2f, 1.2f));
        // A little to the right, where whoever threw them doesn't stand in front of them.
        if (find.Form == BladeForm.Dice)
            way = CannonRules.Way(yaw, 0f) * 0.94f + side * 0.34f;
        var it = new Throw(p, find, CurrentTick) { At = p.World };
        static float Any() => 2f * Random.Shared.NextSingle() - 1f;
        for (int i = 0; i < count; i++)
        {
            Vector3 speed = way * (ahead * (1f + 0.15f * Any())) + side * (count > 1 ? (i - 0.5f) * 1.2f + 0.4f * Any() : 0f) + new Vector3(0f, up * (1f + 0.1f * Any()), 0f) + Frames.At(p.State.Frame, CurrentTick).VelocityAt(p.World);
            var turn = Quaternion.Normalize(new Quaternion(Any(), Any(), Any(), Any() + 1e-3f));
            // A coin goes over and over around its side, and dice in every way.
            Vector3 spin = find.Form == BladeForm.TwoFates ? side * (18f + 8f * Random.Shared.NextSingle()) + new Vector3(Any(), Any(), Any()) * 2f : new Vector3(Any(), Any(), Any()) * 14f - side * 9f;
            if (find.Form == BladeForm.TwoFates)
                turn = Quaternion.CreateFromAxisAngle(side, Random.Shared.NextSingle() * MathF.Tau);
            it.Things.Add(Objects!.Cast(p.State.Frame, hand + out_ + side * (count > 1 ? (i - 0.5f) * 0.2f : 0f), [new ItemStack(toy.Index, 1, Find: find)], speed, turn, spin));
        }
        _throws.Add(it);
    }

    /// <summary>What was thrown has another number now, as it fell off an island or onto one.</summary>
    private void FollowThrown(uint old, uint next)
    {
        foreach (var it in _throws)
            for (int i = 0; i < it.Things.Count; i++)
                if (it.Things[i] == old)
                    it.Things[i] = next;
    }

    /// <summary>Call once per tick.</summary>
    private void UpdateLuck()
    {
        for (int i = _throws.Count - 1; i >= 0; i--)
        {
            var it = _throws[i];
            if (it.Until is { } until)
            {
                if (CurrentTick < until && _players.ContainsKey(it.By.Id))
                    continue;
                TakeAway(it);
                continue;
            }
            bool there = it.Things.All(id => Objects!.PoseOf(id) != null);
            if (there)
                it.At = Objects!.PoseOf(it.Things[0])!.Value.Position;
            if (!_players.ContainsKey(it.By.Id) || it.By.Asleep)
                TakeAway(it);
            else if (!there || it.At.Y < _options.VoidHeight)
            {
                // Over the edge. They find their way back into the pocket, and nothing comes of it.
                TakeAway(it);
                ShowLuck(it.By, it.Find, it.By.State.Frame, it.By.State.Position, 0f, byte.MaxValue, Fate.Nothing, 0f);
            }
            else if (it.Find.Form == BladeForm.Jar ? Breaks(it) : it.Things.All(id => !Objects!.IsMoving(id)) || CurrentTick - it.Begun > LongestThrow)
                Comes(it);
        }
        for (int i = _stands.Count - 1; i >= 0; i--)
        {
            var stand = _stands[i];
            if (!Frames.Has(stand.Frame) || !_players.ContainsKey(stand.By.Id))
            {
                _stands.RemoveAt(i);
                continue;
            }
            if (CurrentTick % 10 == 0)
                ShowLuck(stand.By, stand.Find, stand.Frame, stand.At, stand.Yaw, stand.Roll, Fate.Nothing, (stand.Ends - CurrentTick) * SimConfig.TickDelta, stand.Told);
            Play(stand);
            if (CurrentTick >= stand.Ends)
                _stands.RemoveAt(i);
        }
    }

    private void TakeAway(Throw it)
    {
        foreach (uint id in it.Things)
            Objects!.Remove(id);
        _throws.Remove(it);
    }

    /// <summary>A jar breaks on whatever it hits first, which is where its speed changes at once.</summary>
    private bool Breaks(Throw it)
    {
        Vector3 speed = Objects!.VelocityOf(it.Things[0]), before = it.Speed;
        it.Speed = speed;
        return CurrentTick - it.Begun > 3 && ((speed - before).Length() > 2f || !Objects.IsMoving(it.Things[0])) || CurrentTick - it.Begun > LongestThrow;
    }

    /// <summary>It lies still, and decides.</summary>
    private void Comes(Throw it)
    {
        var p = it.By;
        var poses = it.Things.ConvertAll(id => Objects!.PoseOf(id)!.Value);
        ushort frame = Objects!.FrameOf(it.Things[0]);
        Vector3 local = Frames.At(frame, CurrentTick).ToLocal(it.At);
        it.Until = CurrentTick + LiesFor;
        switch (it.Find.Form)
        {
            case BladeForm.Dice:
                int number = poses.Sum(pose => Luck.FaceOf(pose.Rotation));
                var fate = Luck.OfThrow(it.Find, number);
                ShowLuck(p, it.Find, frame, local, 0f, (byte)number, fate, 0f);
                Bring(p, fate);
                break;
            case BladeForm.TwoFates:
                bool heads = Luck.Heads(poses[0].Rotation);
                ShowLuck(p, it.Find, frame, local, 0f, (byte)(heads ? 1 : 0), Luck.OfCoin(it.Find), 0f);
                Flip(p, Luck.OfCoin(it.Find), heads);
                break;
            default:
                TakeAway(it);
                fate = Luck.OfJars[Random.Shared.Next(Luck.OfJars.Length)];
                ShowLuck(p, it.Find, frame, local, 0f, 0, fate, 0f);
                Bring(p, fate, it.At, frame);
                break;
        }
    }

    /// <summary>Heads is for whoever flipped it, and tails for whoever they fight.</summary>
    private void Flip(ServerPlayer p, Fate fate, bool heads)
    {
        var (who, beast) = FoeOf(p);
        if (heads)
            Bring(p, fate);
        else if (who != null)
            Bring(who, fate, foe: p);
        else if (beast != null)
            beast.Health = beast.Most;
        else
            // Nobody else is there for it to help.
            Bring(p, Fate.Hurled);
    }

    /// <summary>Whoever someone fights with just now.</summary>
    private (ServerPlayer? Who, WorldCreatures.Creature? Beast) FoeOf(ServerPlayer p)
    {
        const uint lately = 20 * SimConfig.TickRate;
        var who = _players.Values.Where(o => o != p && !o.Vitals.Dead && Vector3.Distance(o.World, p.World) < FoeNear && (p.HurtBy is { } by && by.Key == o.Key && CurrentTick - by.Tick < lately || o.HurtBy is { } mine && mine.Key == p.Key && CurrentTick - mine.Tick < lately))
            .MinBy(o => Vector3.Distance(o.World, p.World));
        return who != null ? (who, null) : (null, p.Creatures.Select(CreatureOf).OfType<WorldCreatures.Creature>().Where(c => c.Mood is WorldCreatures.Mood.Warning or WorldCreatures.Mood.Hunting && Vector3.Distance(PlaceOf(c, CurrentTick, CurrentTick), p.World) < FoeNear)
            .MinBy(c => Vector3.Distance(PlaceOf(c, CurrentTick, CurrentTick), p.World)));
    }

    // --- Boxes and cards ------------------------------------------------------------------------

    private void Put(ServerPlayer p, in Find find, float seconds, byte roll)
    {
        ushort frame = p.State.Frame;
        float yaw = p.LooksAt;
        Vector3 way = CannonRules.Way(yaw, 0f), at = p.World, ahead = way * 1.1f + new Vector3(-way.Z, 0f, way.X) * 0.6f, lifted = p.World + new Vector3(0f, 0.6f, 0f);
        if (!_collision.Ray(lifted, lifted + ahead * 1.2f, out _) && _collision.Ray(lifted + ahead, lifted + ahead - new Vector3(0f, 2.5f, 0f), out var ground, out ushort deck))
            (at, frame) = (ground, Frames.FrameOf(ground, deck, p.State.Frame, CurrentTick));
        Placed on = Frames.At(frame, CurrentTick);
        var stand = new Stand(p, find, frame, on.ToLocal(at), on.FacingIn(yaw), CurrentTick + (uint)(seconds * SimConfig.TickRate), roll);
        _stands.Add(stand);
        ShowLuck(p, find, frame, stand.At, stand.Yaw, roll, Fate.Nothing, seconds, stand.Told);
    }

    private void Draw(ServerPlayer p, int slot, in Find find)
    {
        var stack = p.Pack.All[slot];
        var left = Luck.CardsLeft(find, stack.Wear);
        if (left.Count == 0)
            return;
        int card = left[Random.Shared.Next(left.Count)];
        // The last one takes the deck with it.
        if (left.Count == 1)
            p.Pack.UseUp(slot);
        else if (!p.Pack.Endless)
            p.Pack.Restore(slot, stack with { Wear = (ushort)(stack.Wear | 1 << card) });
        PackChanged(p);
        var fate = Luck.OfDeck(find)[card];
        ShowLuck(p, find, p.State.Frame, p.State.Position, FacingOf(p), (byte)card, fate, 0f);
        Bring(p, fate);
    }

    private const uint HopEvery = 2 * SimConfig.TickRate;

    /// <summary>One tick of a tune. It asks nobody whether they want to dance.</summary>
    private void Play(Stand box)
    {
        if ((box.Ends - CurrentTick) % SimConfig.TickRate != 0 || _options.Data.Luck is not { } rules)
            return;
        Vector3 at = Frames.At(box.Frame, CurrentTick).ToWorld(box.At);
        var tune = Luck.OfBox(box.Find);
        if (tune == Tune.Calm)
        {
            foreach (var herd in Herds)
                foreach (var c in herd.All.Values.Where(c => c.Party == null && Vector3.Distance(PlaceOf(c, CurrentTick, CurrentTick), at) < rules.BoxReach).ToList())
                    herd.Stun(c, CurrentTick, SimConfig.TickRate + 4);
            return;
        }
        foreach (var p in _players.Values)
        {
            if (p.Vitals.Dead || Vector3.Distance(p.World, at) > rules.BoxReach || tune is not (Tune.Haste or Tune.Mend) && _options.Data.Combat is { } combat && InPeace(p, combat))
                continue;
            switch (tune)
            {
                case Tune.Hop when (box.Ends - CurrentTick) % HopEvery == 0: Hop(p, 7f); break;
                case Tune.Haste: (p.HasteUntil, p.HasteBy) = (Math.Max(p.HasteUntil, CurrentTick + 2 * SimConfig.TickRate), HasteOfLuck); break;
                case Tune.Mend:
                    p.Vitals.Health = MathF.Min(p.Vitals.Most, p.Vitals.Health + 2f);
                    SendVitals(p);
                    break;
                case Tune.Weary: Curse(p, Hex.Weak, 2f); break;
                case Tune.Drift: Curse(p, Hex.Adrift, 3f); break;
            }
        }
    }

    private void Hop(ServerPlayer p, float speed)
    {
        if (p.State.Swimming || p.State.Burden != Burden.None || p.State.Under(Spell.Stone))
            return;
        LetGo(p);
        p.State.Tug(p.State.Velocity with { Y = speed });
    }

    // --- What luck brings -----------------------------------------------------------------------

    /// <summary>For tests.</summary>
    internal void Bring(uint id, Fate fate) => Bring(_players[id], fate);

    /// <summary>For tests: as well and as free as they can be.</summary>
    internal void MakeWell(uint id)
    {
        var p = _players[id];
        KeepWhole(p);
        (p.State.Hex, p.State.HexFor, p.State.Down) = (Hex.None, 0, 0);
    }

    /// <param name="at">Where, if not where they are.</param>
    /// <param name="foe">Whom it should strike, if that is known.</param>
    private void Bring(ServerPlayer p, Fate fate, Vector3? at = null, ushort? on = null, ServerPlayer? foe = null)
    {
        if (p.Vitals.Dead || _options.Data.Luck is not { } rules || Luck.ToneOf(fate) <= Tone.Bad && p.God && at == null)
            return;
        p.World = PlaceOf(p);
        ushort frame = on ?? p.State.Frame;
        Vector3 place = at ?? p.World;
        ref var s = ref p.State;
        switch (fate)
        {
            case Fate.Mend:
                (p.Vitals.Health, p.Vitals.Poison) = (p.Vitals.Most, 0f);
                ShowDeed(Spell.Mend, place);
                break;
            case Fate.Haste:
                (p.HasteUntil, p.HasteBy) = (CurrentTick + 60 * SimConfig.TickRate, HasteOfLuck);
                break;
            case Fate.Feast:
                (p.Vitals.Food, p.Vitals.Water) = (Vitals.Full, Vitals.Full);
                break;
            case Fate.Breath:
                s.Stamina = s.MostStamina;
                s.Set(MoveFlags.Exhausted, false);
                break;
            case Fate.Shelter:
                Protect(p, new SpellKind(Spell.Ward, 0, 0f, 150f, 4f, Seconds: 15f));
                break;
            case Fate.Burst:
                ShowDeed(Spell.Quake, place);
                Blow(p, default, new SpellKind(Spell.Quake, 0, 0f, 14f, 9f), p.World + new Vector3(0f, 1f, 0f));
                break;
            case Fate.Thunder:
                Smite(p, foe);
                break;
            case Fate.Gold:
                Scatter(frame, place, rules.Gold, 1);
                break;
            case Fate.Riches:
                Scatter(frame, place, rules.Riches, 4);
                break;
            case Fate.Treasure:
                var kinds = _options.Data.Items.Where(k => k is { Found: true, Fruit: false, Toy: false } && k.Family != FindSort.Luck).ToList();
                var kind = kinds[Random.Shared.Next(kinds.Count)];
                var dice = new Dice((uint)Random.Shared.Next());
                Leave(frame, place + new Vector3(0f, 1.6f, 0f), [new ItemStack(kind.Index, 1, Find: Find.Roll(kind, dice.Next(5) == 0 ? FindGrade.Wonder : FindGrade.Relic, Craftwork.Any(true, ref dice), ref dice))], new Vector3(0f, 3f, 0f));
                break;
            case Fate.Steed:
                var form = ObjectForm.HorseOf(Objects!.NewId());
                if (frame == 0 && !Underground(p.World) && SpotForMount(p, form) is { } spot)
                    Objects.Add(spot, resting: false, form);
                else
                    Scatter(frame, place, rules.Riches, 4);
                break;
            case Fate.Hop:
                foreach (var other in _players.Values)
                    if (Vector3.Distance(other.World, place) < 15f && !other.Vitals.Dead && !(_options.Data.Combat is { } peace && InPeace(other, peace)))
                        Hop(other, 8f);
                break;
            case Fate.Together:
                ShowDeed(Spell.Pull, place);
                Blow(p, default, new SpellKind(Spell.Pull, 0, 0f, 12f, 14f), p.World + new Vector3(0f, 1f, 0f));
                break;
            case Fate.Fish:
                var fish = _options.Data.Items.Where(i => i.Id is "trout" or "carp" or "moonfin").ToList();
                for (int i = 0; i < 6 && fish.Count > 0 && RoomFor(1); i++)
                {
                    float turn = Random.Shared.NextSingle() * MathF.Tau, away = 0.8f + 2.5f * Random.Shared.NextSingle();
                    Vector3 over = place + new Vector3(MathF.Cos(turn) * away, 0.5f, MathF.Sin(turn) * away), high = over + new Vector3(0f, 5f + i * 0.8f, 0f);
                    if (_collision.Ray(over, high, out var roof))
                        high = roof - new Vector3(0f, 0.4f, 0f);
                    Leave(frame, high, [new ItemStack(fish[Random.Shared.Next(fish.Count)].Index, 1)], default);
                }
                break;
            case Fate.Hares:
                Appear(p, CreatureKind.Rabbit, 6, place, frame, 4f);
                break;
            case Fate.Hunger:
                (p.Vitals.Food, p.Vitals.Water) = (MathF.Min(p.Vitals.Food, 15f), MathF.Min(p.Vitals.Water, 15f));
                break;
            case Fate.Weak: Curse(p, Hex.Weak, 30f); break;
            case Fate.Dizzy: Curse(p, Hex.Confused, 8f); break;
            case Fate.Frozen: Curse(p, Hex.Frozen, 3f); break;
            case Fate.Hurled:
                KnockDown(p, CannonRules.Way(FacingOf(p), 0f) * -8f + new Vector3(0f, 6f, 0f));
                break;
            case Fate.Flames:
                for (int i = 0; i < 6; i++)
                    Ignite(place + CannonRules.Way(i * MathF.Tau / 6f, 0f) * 2.2f, p);
                foreach (var burnt in _players.Values.Where(o => Vector3.Distance(o.World, place) < 2.6f && !(_options.Data.Combat is { } calm && InPeace(o, calm))).ToList())
                    Hurt(burnt, 15f, DeathCause.Burnt, place, burnt == p ? null : p);
                break;
            case Fate.Bolt or Fate.Rock when _options.Data.Weather != null:
                // Everyone sees where it comes down, so there is time to run. Out of a jar comes a whole storm.
                Vector3 local = Frames.At(frame, CurrentTick).ToLocal(place);
                for (int i = 0; i < (at == null ? 1 : 3); i++)
                    Announce(fate == Fate.Rock ? StrikeKind.Rock : StrikeKind.Lightning, frame, i == 0 ? local : local + CannonRules.Way(i * MathF.PI + FacingOf(p), 0f) * (StrikeApart + 1f));
                break;
            case Fate.Bear when Appear(p, CreatureKind.Bear, 1, place, frame, 7f): break;
            case Fate.Wolves when Appear(p, CreatureKind.Wolf, 3, place, frame, 8f): break;
            case Fate.Swarm when Appear(p, CreatureKind.Scorpion, 3, place, frame, at == null ? 5f : 1.5f): break;
            case Fate.Halved or Fate.Bolt or Fate.Rock or Fate.Bear or Fate.Wolves or Fate.Swarm when at == null:
                // Also where nothing can come from. It never kills.
                p.Vitals.Hurt(p.Vitals.Health / 2f, _options.Data.Combat?.HealDelay ?? 0f);
                break;
        }
        SendVitals(p);
    }

    /// <summary>Coins that jump out of the air.</summary>
    private void Scatter(ushort frame, Vector3 at, int most, int piles)
    {
        if (_options.Data.Find("coin") is not { } coin)
            return;
        int all = most / 2 + Random.Shared.Next(most / 2 + 1);
        for (int i = 0; i < piles && RoomFor(1); i++)
        {
            float turn = Random.Shared.NextSingle() * MathF.Tau;
            int count = all / piles + (i == 0 ? all % piles : 0);
            if (count > 0)
                Leave(frame, at + new Vector3(0f, 1.6f, 0f), [new ItemStack(coin.Index, (ushort)count)], new Vector3(MathF.Cos(turn) * 2.4f, 3.5f, MathF.Sin(turn) * 2.4f));
        }
    }

    /// <summary>Lightning on whoever is after someone, or the animals that are.</summary>
    private void Smite(ServerPlayer p, ServerPlayer? foe)
    {
        var thunder = Deed.Of(Spell.Thunder)!;
        var kind = new SpellKind(Spell.Thunder, 0, 0f, Reach: 3f, Hurts: 48f, Warns: 1f);
        if ((foe ?? FoeOf(p).Who) is { } who)
            Begin(p, thunder, kind, who.World, 0f);
        foreach (var c in p.Creatures.Select(CreatureOf).OfType<WorldCreatures.Creature>().Where(c => c.Mood is WorldCreatures.Mood.Warning or WorldCreatures.Mood.Hunting && Vector3.Distance(PlaceOf(c, CurrentTick, CurrentTick), p.World) < FoeNear).Take(3).ToList())
            Begin(p, thunder, kind, PlaceOf(c, CurrentTick, CurrentTick), 0f);
    }

    /// <summary>Lets animals come out of nowhere. The fierce ones are after whoever is closest.</summary>
    /// <returns>Whether there was a place for them.</returns>
    private bool Appear(ServerPlayer p, CreatureKind kind, int count, Vector3 at, ushort frame, float away)
    {
        if (Creatures == null || FrameTable.IsShip(frame) || frame != 0 && !_herds.ContainsKey(frame) || _options.Data.Animals!.Kinds.FirstOrDefault(k => k.Kind == kind) is not { } rules)
            return false;
        var herd = frame != 0 ? _herds[frame] : Creatures;
        uint cave = frame == 0 && Underground(at) ? _terrain!.Map.Inside(at)?.Cellar.Id ?? 0 : 0;
        // Lower down there is little room.
        away = cave != 0 ? MathF.Min(away, 3f) : away;
        float first = Random.Shared.NextSingle() * MathF.Tau;
        for (int i = 0; i < 8; i++)
        {
            Vector3 there = at + CannonRules.Way(first + i * MathF.Tau / 8f, 0f) * away, up = new(0f, 1f, 0f);
            if (_collision.WallBetween(at + up, there + up) || !_collision.Ray(there + up * 2f, there - up * 3f, out var ground) || _collision.WaterAt(ground, out _) > ground.Y + 0.4f)
                continue;
            Vector3 local = Frames.At(frame, CurrentTick).ToLocal(ground);
            var prey = _players.Values.Where(o => !o.Vitals.Dead && o.State.Frame == frame).MinBy(o => Vector3.Distance(o.World, at)) ?? p;
            for (int k = 0; k < count; k++)
            {
                var c = herd.Add(rules, new Vector2(local.X, local.Z) + new Vector2(k % 3 - 1, k / 3) * 0.9f, CurrentTick, cave: cave);
                c.Conjured = true;
                if (rules.Attack != null)
                    herd.Provoke(c, SeenFrom(c, prey), heavy: true, CurrentTick);
            }
            return true;
        }
        return false;
    }
}
