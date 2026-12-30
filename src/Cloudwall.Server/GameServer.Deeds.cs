using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// What the powers of strange fruits do to others, and those that go off by themselves. What there is stands in Deeds.cs, and how it moves whoever
/// does it in Locomotion.Deeds.cs. Nothing here kills anyone who is unhurt at once: each has a budget, and what stays hurts one person a few times at most.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Something that a power does at a place, now or for a while.</summary>
    private sealed class Act(uint id, ServerPlayer by, Deed deed, SpellKind kind)
    {
        public readonly uint Id = id;
        public readonly ServerPlayer By = by;
        public readonly Deed Deed = deed;
        public readonly SpellKind Kind = kind;
        /// <summary>The island it is on, and where on that, and which way it goes there.</summary>
        public ushort Frame;
        public Vector3 At;
        public float Yaw;
        /// <summary>When it was announced, when it happens, and when it is over.</summary>
        public uint Begun, Starts, Ends;
        /// <summary>Whether it goes along with whoever does it.</summary>
        public bool Follows;
        public bool Happened;
        /// <summary>How often each person or animal was hit, and when they can be next.</summary>
        public readonly Dictionary<uint, (int Times, uint Next)> Hits = [];
        /// <summary>Everyone who was told about it.</summary>
        public readonly HashSet<uint> Told = [];
    }

    private readonly List<Act> _acts = [];
    private uint _nextAct = 1;
    /// <summary>Whose power is going off by itself just now, so that they don't know of it yet.</summary>
    private ServerPlayer? _byItself;
    internal int ActCount => _acts.Count;

    private const float RamReach = 1.5f, FireDepth = 0.9f, Tall = 3.5f;
    private const uint MarkStays = 10 * 60 * SimConfig.TickRate, TrailEvery = 6;
    /// <summary>What a rally makes people faster by, in percent.</summary>
    private const byte RallyHaste = 25;

    // --- Doing one ------------------------------------------------------------------------------

    /// <summary>Does what is not done by the same code as with staffs.</summary>
    private void Perform(ServerPlayer p, in PlayerInput input, SpellKind kind)
    {
        if (Deed.Of(kind.Does) is not { } deed)
            return;
        switch (deed.Shape)
        {
            case DeedShape.Self:
                if (deed.Does == Spell.Decoy)
                    Begin(p, deed, kind, p.World, FacingOf(p));
                break;
            case DeedShape.Move:
                // It happens when they come down.
                if (deed.Does == Spell.Ram)
                    Begin(p, deed, kind with { Reach = RamReach, Seconds = kind.Reach / Locomotion.RushSpeed }, p.World, input.YawRadians).Follows = true;
                break;
            case DeedShape.Trick:
                Trick(p, input, deed, kind);
                break;
            case DeedShape.Cloak:
                Begin(p, deed, kind, p.World, input.YawRadians).Follows = true;
                break;
            case DeedShape.One:
                if (LookedAt(p, input, kind.Far) is var (who, beast) && (who != null || beast != null))
                    Begin(p, deed, kind, who?.World ?? PlaceOf(beast!, CurrentTick, CurrentTick), input.YawRadians, who, beast);
                break;
            case DeedShape.Aimed or DeedShape.Far:
                Vector3 there = LooksTo(p, input, kind.Far, out ushort deck);
                Begin(p, deed, kind, there, input.YawRadians, deck: deck);
                break;
            default:
                Begin(p, deed, kind, p.World, input.YawRadians);
                break;
        }
    }

    /// <param name="deck">The ship that it happens on, which carries it along, or 0.</param>
    private Act Begin(ServerPlayer p, Deed deed, SpellKind kind, Vector3 at, float yaw, ServerPlayer? who = null, WorldCreatures.Creature? beast = null, ushort deck = 0)
    {
        ushort frame = who?.State.Frame ?? beast?.Frame ?? (at == p.World ? p.State.Frame : Frames.FrameOf(at, deck, p.State.Frame, CurrentTick));
        Placed on = Frames.At(frame, CurrentTick);
        uint starts = CurrentTick + (uint)MathF.Round(kind.Warns * SimConfig.TickRate);
        var act = new Act(_nextAct++, p, deed, kind)
        {
            Frame = frame, At = on.ToLocal(at), Yaw = on.FacingIn(yaw), Begun = CurrentTick, Starts = starts,
            Ends = deed.Does == Spell.Recall ? CurrentTick + MarkStays : starts + (deed.Lasts || deed.Shape == DeedShape.Move ? (uint)MathF.Round(kind.Seconds * SimConfig.TickRate) : 0),
        };
        if (deed.Shape == DeedShape.One)
        {
            act.Happened = true;
            if (who != null)
                Affect(act, who, Eyes(p), first: true);
            else if (beast != null)
                Affect(act, beast, Eyes(p));
        }
        _acts.Add(act);
        return act;
    }

    private Vector3 PlaceOf(Act act) => act.Follows ? act.By.World : Frames.At(act.Frame, CurrentTick).ToWorld(act.At);
    private float YawOf(Act act) => Frames.At(act.Frame, CurrentTick).FacingOut(act.Yaw);

    /// <summary>The ground where someone looks, no further away than this, and which ship that is part of.</summary>
    private Vector3 LooksTo(ServerPlayer p, in PlayerInput input, float far, out ushort deck)
    {
        Vector3 eyes = Eyes(p), way = CannonRules.Way(input.YawRadians, input.PitchRadians), to = eyes + way * far;
        if (_collision.Ray(eyes, to, out var hit))
            to = hit - way * 0.3f;
        return _collision.Ray(to + new Vector3(0f, 0.3f, 0f), to - new Vector3(0f, 30f, 0f), out var ground, out deck) ? ground : to;
    }

    /// <summary>Whoever or whatever someone looks at, or neither.</summary>
    private (ServerPlayer? Who, WorldCreatures.Creature? Beast) LookedAt(ServerPlayer p, in PlayerInput input, float far)
    {
        Vector3 eyes = Eyes(p), way = CannonRules.Way(input.YawRadians, input.PitchRadians);
        (ServerPlayer?, WorldCreatures.Creature?) found = default;
        float best = float.MaxValue;
        // Wider than an arrow would need, as there is no crosshair, and the ones closest to where they look come first
        bool Better(Vector3 at)
        {
            Vector3 to = at - eyes;
            float along = Vector3.Dot(to, way), beside = (to - way * along).Length();
            if (along <= 0f || to.Length() > far + 0.5f || beside > 1.2f + along * 0.12f || _collision.WallBetween(eyes, at) || beside + along * 0.05f >= best)
                return false;
            best = beside + along * 0.05f;
            return true;
        }
        foreach (uint id in p.Visible.Keys)
            if (_players.TryGetValue(id, out var target) && Better(target.World + new Vector3(0f, 1f, 0f)))
                found = (target, null);
        foreach (uint id in p.Creatures)
            if (CreatureOf(id) is { } c && Better(PlaceOf(c, CurrentTick, CurrentTick) + new Vector3(0f, 0.5f, 0f)))
                found = (null, c);
        return found;
    }

    // --- What lasts -----------------------------------------------------------------------------

    /// <summary>Call once per tick.</summary>
    private void UpdateActs()
    {
        if (CurrentTick % TrailEvery == 0)
            foreach (var p in _players.Values)
                if (p.State.Gift == Spell.Rewind)
                {
                    p.Trail.Enqueue((CurrentTick, p.State.Frame, p.State.Position, p.Vitals.Health));
                    while (p.Trail.Count > 60)
                        p.Trail.Dequeue();
                }
        for (int i = _acts.Count - 1; i >= 0; i--)
        {
            // Hurting someone can end others.
            if (i >= _acts.Count)
                continue;
            var act = _acts[i];
            bool gone = !_players.ContainsKey(act.By.Id) || !Frames.Has(act.Frame) || act.Follows && act.By.Asleep;
            if (gone)
            {
                EndAct(act);
                continue;
            }
            ShowAct(act, stood: false);
            if (CurrentTick < act.Starts)
                continue;
            if (!act.Happened)
            {
                act.Happened = true;
                Happen(act);
            }
            if (act.Deed.Shape == DeedShape.Runner && !RunOn(act))
            {
                EndAct(act);
                continue;
            }
            if (act.Deed.Lasts || act.Deed.Shape == DeedShape.Move)
                WorkOn(act);
            if (CurrentTick >= act.Ends)
                _acts.Remove(act);
        }
    }

    /// <summary>What happens when it begins, and to those who are hit at once.</summary>
    private void Happen(Act act)
    {
        Vector3 at = PlaceOf(act);
        float yaw = YawOf(act);
        switch (act.Deed.Does)
        {
            case Spell.Firering:
                for (int i = 0; i < 6; i++)
                    Ignite(at + CannonRules.Way(i * MathF.Tau / 6f, 0f) * act.Kind.Reach, act.By);
                break;
            case Spell.Firewall:
                for (int i = -1; i <= 1; i++)
                    Ignite(at + CannonRules.Way(yaw + MathF.PI / 2f, 0f) * (i * act.Kind.Reach * 0.7f), act.By);
                break;
            case Spell.Meteor:
                Ignite(at, act.By);
                break;
        }
        if (!act.Deed.Bursts || act.Deed.Shape == DeedShape.One)
            return;
        foreach (var target in Around(act, at))
            if (Reaches(act, at, yaw, target.World))
                Affect(act, target, at, first: true);
        foreach (var beast in BeastsAround(act))
            if (Reaches(act, at, yaw, PlaceOf(beast, CurrentTick, CurrentTick)))
                Affect(act, beast, at);
    }

    /// <summary>One tick of something that stays.</summary>
    private void WorkOn(Act act)
    {
        Vector3 at = PlaceOf(act);
        float yaw = YawOf(act);
        switch (act.Deed.Does)
        {
            case Spell.Halt or Spell.Repel:
                foreach (var arrow in _arrows.ToList())
                {
                    if (arrow.Shot.Look is not (ShotLook.Arrow or ShotLook.Fire or ShotLook.FireArrow or ShotLook.Ball) || act.Deed.Does == Spell.Repel && arrow.By == act.By || Vector3.Distance(arrow.Flight.At(arrow.Now), at) > act.Kind.Reach)
                        continue;
                    _arrows.Remove(arrow);
                    End(arrow, arrow.Now, ArrowEnd.Lost);
                    if (act.Deed.Does == Spell.Repel && arrow.Shot.Look != ShotLook.Ball)
                        Launch(act.By, 0, ArrowFlight.Launch(CurrentTick, arrow.Flight.At(arrow.Now), arrow.Flight.VelocityAt(arrow.Now) * -0.6f), arrow.Shot);
                }
                break;
            case Spell.Moonwell when (CurrentTick - act.Starts) % Deed.Every == 0:
                Mend(act.By, act.Kind, at + new Vector3(0f, 0.1f, 0f));
                return;
            case Spell.Flood:
                for (int i = -1; i <= 1; i++)
                    PutOut(at + CannonRules.Way(yaw + MathF.PI / 2f, 0f) * (i * act.Kind.Reach * 0.7f));
                break;
        }
        if (act.Deed is { Throws: Throws.None, Hex: Hex.None } && act.Kind.Hurts == 0f)
            return;
        foreach (var target in Around(act, at))
            if (Reaches(act, at, yaw, target.World) && Turn(act, target.Id))
                Affect(act, target, at, first: false);
        foreach (var beast in BeastsAround(act))
            if (Reaches(act, at, yaw, PlaceOf(beast, CurrentTick, CurrentTick)) && Turn(act, beast.Id | 0x8000_0000))
                Affect(act, beast, at);
    }

    /// <summary>Whether someone is due to be hit again. A hex alone just goes on for as long as they are there.</summary>
    private bool Turn(Act act, uint id)
    {
        var (times, next) = act.Hits.GetValueOrDefault(id);
        bool once = act.Deed.Shape is DeedShape.Runner or DeedShape.Move;
        if (CurrentTick < next || (act.Kind.Hurts > 0f || act.Deed.Throws != Throws.None) && times >= (once ? 1 : Deed.MostHits))
            return false;
        act.Hits[id] = (times + 1, CurrentTick + Deed.Every);
        return true;
    }

    /// <summary>Lets a wave run on over the ground. Returns false if something is in its way.</summary>
    private bool RunOn(Act act)
    {
        Placed on = Frames.At(act.Frame, CurrentTick);
        Vector3 from = on.ToWorld(act.At), to = from + CannonRules.Way(on.FacingOut(act.Yaw), 0f) * (act.Kind.Far / act.Kind.Seconds * SimConfig.TickDelta);
        if (_collision.Ray(from + new Vector3(0f, 1f, 0f), to + new Vector3(0f, 1f, 0f), out _))
            return false;
        // Up and down with the ground, and out over an edge as it is
        if (_collision.Ray(to + new Vector3(0f, 1f, 0f), to - new Vector3(0f, 1.5f, 0f), out var ground))
            to = ground;
        if (_collision.WaterAt(to, out _) is var surface && surface > to.Y)
            to.Y = surface;
        act.At = on.ToLocal(to);
        return true;
    }

    private void PutOut(Vector3 at)
    {
        var square = Wildfire.SquareAt(at.X, at.Z);
        if (!Frames.Fires.Squares.TryGetValue(square, out var blaze) || CurrentTick >= blaze.Until || MathF.Abs(blaze.Ground - at.Y) > Tall)
            return;
        _spreading.Remove(square);
        // It ends now rather than being forgotten, so that everyone hears of it.
        Frames.Fires.Set(square, blaze with { Until = Math.Max(CurrentTick, blaze.From) });
        _fireNews++;
    }

    private List<ServerPlayer> Around(Act act, Vector3 at)
    {
        _inTheWay.Clear();
        _grid.Query(at, MathF.Max(act.Kind.Reach, act.Deed.Shape == DeedShape.Line ? act.Kind.Far : 0f) + 2f, _inTheWay);
        return [.. _inTheWay.Where(id => id != act.By.Id && _players.ContainsKey(id)).Select(id => _players[id])];
    }

    private List<WorldCreatures.Creature> BeastsAround(Act act) => [.. act.By.Creatures.Select(CreatureOf).OfType<WorldCreatures.Creature>()];

    /// <summary>Whether something with its feet there is within reach.</summary>
    private bool Reaches(Act act, Vector3 at, float yaw, Vector3 feet)
    {
        Vector3 to = feet - at;
        float reach = act.Kind.Reach, up = to.Y;
        to.Y = 0f;
        float distance = to.Length();
        // Where nobody stands on the ground, as with a dome, the height counts just as much
        if (MathF.Abs(up) > (act.Deed.Shape is DeedShape.Around or DeedShape.Cone or DeedShape.Cloak or DeedShape.Aimed ? MathF.Max(Tall, reach) : Tall))
            return false;
        Vector3 way = CannonRules.Way(yaw, 0f);
        float along = Vector3.Dot(to, way), aside = MathF.Abs(to.X * way.Z - to.Z * way.X);
        return act.Deed.Does switch
        {
            Spell.Firering => MathF.Abs(distance - reach) < FireDepth,
            Spell.Firewall => MathF.Abs(along) < FireDepth && aside < reach,
            _ => act.Deed.Shape switch
            {
                DeedShape.Cone => distance <= reach && (distance < 1f || along >= SpellKind.GustCos * distance),
                DeedShape.Line => along > 0f && along <= act.Kind.Far && aside <= reach,
                _ => distance <= reach,
            },
        } && !_collision.WallBetween(at + new Vector3(0f, 1f, 0f), feet + new Vector3(0f, 1f, 0f));
    }

    // --- What it does to someone ----------------------------------------------------------------

    /// <param name="from">Where it comes from.</param>
    /// <param name="first">Whether it is the only time, so that they can stop it.</param>
    private void Affect(Act act, ServerPlayer target, Vector3 from, bool first)
    {
        var (p, deed, kind) = (act.By, act.Deed, act.Kind);
        if (_options.Data.Combat is not { } rules || target == p || InPeace(p, rules) || InPeace(target, rules) || target.State.Under(Spell.Shade) || deed.Low && !target.State.Grounded
            || deed.Does == Spell.Flare && !Faces(target, p.World))
            return;
        bool direct = deed.Shape is DeedShape.One or DeedShape.Cone or DeedShape.Move && kind.Hurts > 0f;
        float damage = kind.Hurts;
        var result = BlowResult.Hit;
        if (direct)
            result = Defend(p.World, heavy: false, 1f, target, ref damage);
        else if (DodgesNow(target))
            result = BlowResult.Dodged;
        else if (SafeNow(target))
            result = BlowResult.Untouched;
        // Slipping away from ice or poison is no feat.
        if (result != BlowResult.Hit && (first || direct))
            Stopped(target, result, p, null);
        if (result is BlowResult.Dodged or BlowResult.Untouched)
            return;
        if (Warded(target, ref damage) && kind.Hurts > 0f)
            return;
        if (deed.Does is Spell.Firering or Spell.Firewall)
            damage *= Weakly(target, Flaw.Fire);
        Absorb(target, ref damage);
        bool killed = false;
        if (damage > 0f)
        {
            float had = target.Vitals.Health;
            killed = Hurt(target, damage, DeathCause.Slain, from, p);
            _writer.Begin(MessageType.Hit).UInt32(p.Id);
            _writer.UInt32(target.Id);
            _writer.Bool(killed);
            _writer.Byte((byte)result);
            Send(p.Peer, Delivery.Reliable);
            Send(target.Peer, Delivery.Reliable);
            if (deed.Does == Spell.Siphon)
            {
                p.Vitals.Health = MathF.Min(p.Vitals.Most, p.Vitals.Health + MathF.Min(had, damage));
                SendVitals(p);
            }
        }
        if (killed)
        {
            Stir(p, Moment.Kill, at: target.World);
            return;
        }
        if (result != BlowResult.Hit)
            return;
        if (deed.Does == Spell.Chain)
            target.State.Daze(CombatRules.HeavyHitTicks);
        if (deed.Does == Spell.Sap)
        {
            int half = target.State.MostStamina / 2;
            target.State.Spend(Math.Min(half, target.State.Stamina));
            p.State.Stamina = (ushort)Math.Min(p.State.MostStamina, p.State.Stamina + half);
        }
        Hurl(act, target, from);
        if (deed.Hex != Hex.None)
            Curse(target, deed.Hex, kind.Holds);
    }

    private void Hurl(Act act, ServerPlayer target, Vector3 from)
    {
        if (act.Deed.Throws == Throws.None)
            return;
        Vector3 out_ = (target.World - from) with { Y = 0f }, way = CannonRules.Way(YawOf(act), 0f);
        float distance = out_.Length(), speed = act.Kind.Strength;
        out_ = distance > 0.1f ? out_ / distance : way;
        StopMaking(target);
        EndLine(target);
        if (act.Deed.Does is Spell.Vortex or Spell.Whirl)
        {
            // Dragged, not thrown over, so that they can fight against it
            if (target.State.Under(Spell.Stone))
                return;
            LetGo(target);
            target.State.Tug(Frames.At(target.State.Frame, CurrentTick).In(out_ * -MathF.Min(speed, distance * 2f) + new Vector3(0f, 2.5f, 0f)));
            return;
        }
        KnockDown(target, act.Deed.Throws switch
        {
            // Over their own head to the other side
            Throws.In => out_ * -MathF.Min(speed, distance * 1.6f) + new Vector3(0f, 6f, 0f),
            Throws.Up => way * 1.5f + new Vector3(0f, speed, 0f),
            Throws.Along => way * speed + new Vector3(0f, speed * 0.35f, 0f),
            _ => out_ * speed + new Vector3(0f, speed * 0.35f, 0f),
        });
    }

    private void Affect(Act act, WorldCreatures.Creature beast, Vector3 from)
    {
        var (p, deed, kind) = (act.By, act.Deed, act.Kind);
        if (Protected(beast, _options.Data.Combat is { } rules && InPeace(p, rules)))
            return;
        Vector3 there = PlaceOf(beast, CurrentTick, CurrentTick);
        if (kind.Hurts > 0f)
        {
            Wound(p, beast, kind.Hurts, peaceful: false);
            if (deed.Does == Spell.Siphon)
            {
                p.Vitals.Health = MathF.Min(p.Vitals.Most, p.Vitals.Health + kind.Hurts);
                SendVitals(p);
            }
        }
        if (CreatureOf(beast.Id) == null)
            return;
        var herd = HerdOf(beast);
        if (kind.Hurts == 0f && deed.Does is not (Spell.Mark or Spell.Dread))
        {
            herd.Provoke(beast, SeenFrom(beast, p), heavy: false, CurrentTick);
            Provoke(beast.Frame, p);
            if (beast.Party != null)
                Robbed(p, beast, killed: false);
        }
        Vector3 out_ = (there - from) with { Y = 0f }, way = CannonRules.Way(YawOf(act), 0f);
        float distance = out_.Length();
        Vector3 thrown = Frames.At(beast.Frame, CurrentTick).In((deed.Throws == Throws.Along ? way : distance > 0.1f ? out_ / distance : way) * (deed.Throws == Throws.In ? -1f : 1f));
        if (deed.Throws is not Throws.None || deed.Does == Spell.Dread)
            herd.Shove(beast, CurrentTick, new Vector2(thrown.X, thrown.Z), deed.Throws switch { Throws.In => MathF.Max(0f, distance - 1f), Throws.Up => 1f, _ => 3.5f });
        else if (deed.Does == Spell.Chain || deed.Hex is not (Hex.None or Hex.Marked or Hex.Silenced or Hex.Weak))
            herd.Stun(beast, CurrentTick, (uint)MathF.Max(12f, kind.Holds * SimConfig.TickRate));
    }

    /// <summary>Puts a hex on someone. What takes away all they can do can't happen to them again and again.</summary>
    internal bool Curse(ServerPlayer target, Hex hex, float seconds)
    {
        ref var state = ref target.State;
        if (target.Asleep || target.God || state.Under(Spell.Stone) || state.Under(Spell.Shade))
            return false;
        static bool Grips(Hex h) => h is Hex.Frozen or Hex.Rooted or Hex.Adrift or Hex.Confused or Hex.Silenced;
        bool grips = Grips(hex);
        ushort ticks = (ushort)Math.Clamp(MathF.Round(seconds * SimConfig.TickRate), 1f, 3000f);
        if (grips)
        {
            if (CurrentTick < target.HexFree)
                return false;
            target.HexFree = CurrentTick + ticks + (uint)(Deed.FreeSeconds * SimConfig.TickRate);
        }
        // Mud doesn't free anyone from ice, not even from the last of it.
        else if (state.HexFor > 0 && state.Hex != hex && (Grips(state.Hex) || state.HexFor > ticks))
            return false;
        if (hex is Hex.Frozen or Hex.Adrift)
            LetGo(target);
        (state.Hex, state.HexFor) = (hex, state.Hex == hex ? Math.Max(state.HexFor, ticks) : ticks);
        if (hex == Hex.Frozen)
            state.Flinch();
        return true;
    }

    /// <summary>For tests.</summary>
    internal bool Curse(uint id, Hex hex, float seconds) => Curse(_players[id], hex, seconds);

    // --- Those like no other --------------------------------------------------------------------

    private void Trick(ServerPlayer p, in PlayerInput input, Deed deed, SpellKind kind)
    {
        switch (deed.Does)
        {
            case Spell.Swap when LookedAt(p, input, kind.Far).Who is { } other && _options.Data.Combat is { } rules && !InPeace(p, rules) && !InPeace(other, rules) && other.State.Burden == Burden.None && !other.State.Under(Spell.Stone) && !DodgesNow(other):
            {
                var (mine, theirs) = ((p.State.Frame, p.World, FacingOf(p)), (other.State.Frame, other.World, FacingOf(other)));
                ShowJump(p.World);
                ShowJump(other.World);
                StopMaking(other);
                EndLine(other);
                PutOn(p, theirs.Frame, theirs.World, mine.Item3);
                PutOn(other, mine.Frame, mine.World, theirs.Item3);
                other.State.Velocity = default;
                p.State.Velocity = default;
                break;
            }
            case Spell.Shadow when LookedAt(p, input, kind.Far) is var (who, beast) && (who != null || beast != null):
            {
                Vector3 feet = who?.World ?? PlaceOf(beast!, CurrentTick, CurrentTick);
                float faces = who != null ? FacingOf(who) : Frames.At(beast!.Frame, CurrentTick).FacingOut(beast.Trail.LegAt(CurrentTick).Facing);
                Vector3 behind = CannonRules.Way(faces, 0f) * -1.4f, lifted = feet + new Vector3(0f, 0.15f, 0f);
                Vector3 there = lifted + (_collision.Sweep(lifted, behind, out var hit) ? hit.Travel : behind);
                ShowJump(p.World);
                PutOn(p, who?.State.Frame ?? beast!.Frame, there, faces);
                p.State.Velocity = default;
                ShowJump(there);
                break;
            }
            case Spell.Rewind:
            {
                var then = p.Trail.Where(t => CurrentTick - t.Tick <= kind.Seconds * SimConfig.TickRate + TrailEvery).Select(t => ((uint, ushort Frame, Vector3 At, float Health)?)t).FirstOrDefault();
                if (then is not { } back || !Frames.Has(back.Frame))
                    break;
                ShowJump(p.World);
                PutOn(p, back.Frame, Frames.At(back.Frame, CurrentTick).ToWorld(back.At), FacingOf(p));
                p.State.Velocity = default;
                p.Vitals.Health = Math.Clamp(back.Health, p.Vitals.Health, MathF.Min(p.Vitals.Most, p.Vitals.Health + kind.Strength));
                p.Trail.Clear();
                ShowJump(p.World);
                break;
            }
            case Spell.Recall:
                if (_acts.Find(a => a.By == p && a.Deed.Does == Spell.Recall) is { } mark)
                {
                    Vector3 place = PlaceOf(mark);
                    EndAct(mark);
                    if (Vector3.Distance(place, p.World) > kind.Far || !Frames.Has(mark.Frame))
                        break;
                    ShowJump(p.World);
                    PutOn(p, mark.Frame, place + new Vector3(0f, 0.05f, 0f), FacingOf(p));
                    p.State.Velocity = default;
                    ShowJump(place);
                }
                else
                    Begin(p, deed, kind with { Reach = 0.6f }, p.World, FacingOf(p));
                break;
            case Spell.Magnet:
                Objects?.Draw(p.State.Frame, p.World, kind.Reach);
                break;
            case Spell.Landrise:
                RaiseLand(p, input, kind);
                break;
            case Spell.Anchor:
                HoldIsland(p, input, kind);
                break;
            case Spell.Rally:
                foreach (var friend in _players.Values)
                    if (Vector3.Distance(friend.World, p.World) <= kind.Reach && !friend.Vitals.Dead)
                    {
                        friend.State.Stamina = friend.State.MostStamina;
                        friend.State.Set(MoveFlags.Exhausted, false);
                        (friend.HasteUntil, friend.HasteBy) = (CurrentTick + (uint)(kind.Seconds * SimConfig.TickRate), RallyHaste);
                    }
                break;
        }
        p.World = PlaceOf(p);
    }

    private void ShowJump(Vector3 at) => ShowDeed(Spell.Blink, at);

    /// <summary>Someone who plunges down lands on whoever is below.</summary>
    private void SlamDown(ServerPlayer p)
    {
        if (GiftKindOf(p) is not { Does: Spell.Slam } kind)
            return;
        p.World = PlaceOf(p);
        Vector3 at = p.World;
        var act = Begin(p, Deed.Of(Spell.Slam)!, kind, at, FacingOf(p));
        act.Happened = true;
        act.Ends = CurrentTick;
        foreach (var target in Around(act, at))
            if (Reaches(act, at, 0f, target.World))
            {
                act.Hits[target.Id] = (1, uint.MaxValue);
                Affect(act, target, at, first: true);
            }
        foreach (var beast in BeastsAround(act))
            if (Reaches(act, at, 0f, PlaceOf(beast, CurrentTick, CurrentTick)))
            {
                act.Hits[beast.Id | 0x8000_0000] = (1, uint.MaxValue);
                Affect(act, beast, at);
            }
    }

    // --- By itself ------------------------------------------------------------------------------

    /// <summary>Lets the power of someone go off if this is what sets it off.</summary>
    private void Rouse(ServerPlayer p, Cue cue, Vector3? at)
    {
        if (p.Powers.Gift.Made && p.Powers.Gift.Cue == cue)
            Trigger(p, at);
    }

    /// <summary>Whether someone's power takes them out of the way of a blow just now.</summary>
    private bool Evades(ServerPlayer p, Vector3 from) => p.Powers.Gift is { Made: true, Cue: Cue.Struck } && !p.State.Under(Hex.Frozen) && Trigger(p, from);

    /// <param name="toward">Where what set it off is, so that they do it there.</param>
    private bool Trigger(ServerPlayer p, Vector3? toward)
    {
        ref var s = ref p.State;
        if (p.Asleep || p.Vitals.Dead || _byItself == p || !s.GiftReady || s.GiftFor > 0 || s.Down > 0 || s.Under(Hex.Silenced) || s.Burden != Burden.None || s.Climbing || s.Swimming || s.Gliding || s.Rope > 0f || GiftKindOf(p) is not { } kind)
            return false;
        p.World = PlaceOf(p);
        Vector3 before = p.World, to = (toward ?? before) - before;
        bool faces = to.Length() > 0.3f;
        // Whoever jumps through the air out of the way doesn't jump at what comes.
        float yaw = !faces ? p.LooksAt : MathF.Atan2(-to.X, -to.Z) + (s.Gift == Spell.Blink ? MathF.PI : 0f), pitch = faces ? s.Gift == Spell.Blink ? 0f : MathF.Atan2(to.Y - 0.5f, new Vector2(to.X, to.Z).Length()) : p.Pitch;
        var input = PlayerInput.Create(0, 0f, 0f, yaw, Buttons.None, pitch);
        Locomotion.GoOff(ref s, input, _collision, Frames, CurrentTick);
        p.World = PlaceOf(p);
        _grid.Set(p.Id, p.World);
        // It may set off that of someone else.
        var other = _byItself;
        _byItself = p;
        try
        {
            Give(p, input, before);
        }
        finally
        {
            _byItself = other;
        }
        return true;
    }

    /// <summary>Whoever strikes or is hurt can be seen again.</summary>
    private static void Reveal(ServerPlayer p)
    {
        if (Deed.Hides(p.State.Now))
            p.State.GiftFor = 0;
    }

    /// <summary>How much of a blow someone feels in the shape they are in.</summary>
    private static float Feels(ServerPlayer p) => p.State.Now switch { Spell.Giant => 0.67f, Spell.Bear => 0.6f, Spell.Bounce => 0.75f, Spell.Fury => 1.15f, Spell.Shade => 0f, _ => 1f };

    /// <summary>How hard someone strikes in the shape they are in.</summary>
    private static float Hits(ServerPlayer p) => (p.State.Now switch { Spell.Giant => 1.35f, Spell.Fury => 1.3f, Spell.Tiny => 0.5f, _ => 1f }) * (p.State.Under(Hex.Weak) ? 0.5f : 1f);

    // --- Telling everyone -----------------------------------------------------------------------

    private void EndAct(Act act)
    {
        if (!_acts.Remove(act))
            return;
        _writer.Begin(MessageType.DeedOver).VarUInt(act.Id);
        foreach (uint id in act.Told)
            if (TryViewer(id, out var p))
                Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Ends all that someone does, such as when they die.</summary>
    private void EndActs(ServerPlayer p)
    {
        foreach (var act in _acts.Where(a => a.By == p && (a.Follows || a.Deed.Does is Spell.Decoy or Spell.Recall)).ToList())
            EndAct(act);
        p.Trail.Clear();
    }

    /// <summary>Tells everyone near who doesn't know of it yet, also whoever does it.</summary>
    private void ShowAct(Act act, bool stood)
    {
        // Whoever comes closer later sees what is still there.
        if (act.Told.Count > 0 && CurrentTick % 10 != 0)
            return;
        stood = act.Told.Count > 0;
        Vector3 place = PlaceOf(act);
        foreach (var p in _byPeer.Values)
        {
            if (Vector3.DistanceSquared(p.World, place) > CastSeen * CastSeen || act.Follows && p != act.By && !p.Visible.ContainsKey(act.By.Id) || !act.Told.Add(p.Id))
                continue;
            _writer.Begin(MessageType.DeedSeen).VarUInt(act.Id);
            _writer.Byte((byte)act.Deed.Does);
            _writer.VarUInt(act.By.Id);
            _writer.VarUInt(act.Frame);
            _writer.Vector3(act.At);
            _writer.Single(act.Yaw);
            _writer.Single(act.Kind.Reach);
            _writer.Single(act.Kind.Far);
            _writer.Single(MathF.Max(0f, ((float)act.Starts - CurrentTick) * SimConfig.TickDelta));
            _writer.Single((act.Ends - MathF.Max(act.Starts, CurrentTick)) * SimConfig.TickDelta);
            _writer.Bool(stood);
            Send(p.Peer, Delivery.Reliable);
        }
    }
}
