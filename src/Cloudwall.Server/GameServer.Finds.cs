using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>What found things do beyond what crafted ones can: charms that wake when something happens, balls that are thrown, and metal to forge.</summary>
public sealed partial class GameServer
{
    // --- Charms ---------------------------------------------------------------------------------

    /// <summary>How long a pause may be between two strikes in a row.</summary>
    private const uint StreakTicks = 5 * SimConfig.TickRate / 2;

    /// <summary>Wakes the charms of someone for whom something happened.</summary>
    /// <param name="who">The other person who was part of it.</param>
    /// <param name="beast">Or the animal.</param>
    /// <param name="at">Where it happened, if not where they are.</param>
    private void Stir(ServerPlayer p, Moment when, ServerPlayer? who = null, WorldCreatures.Creature? beast = null, Vector3? at = null)
    {
        if (p.Asleep || p.Vitals.Dead)
            return;
        if (when is Moment.Dodge or Moment.Third or Moment.Kill or Moment.Low)
            Rouse(p, when switch { Moment.Dodge => Cue.Dodge, Moment.Third => Cue.Third, Moment.Kill => Cue.Kill, _ => Cue.Low }, at ?? who?.World ?? (beast != null && CreatureOf(beast.Id) != null ? PlaceOf(beast, CurrentTick, CurrentTick) : null));
        // Where nobody may fight they still help whoever wears them.
        bool peace = _options.Data.Combat is { } rules && InPeace(p, rules);
        int first = p.Pack.SlotFor(WornOn.Charm);
        for (int i = 0; i < Pack.CharmSlots; i++)
        {
            if (p.Pack.All[first + i] is not { Empty: false } worn || _options.Data.KindOf(worn).Charm is not { } charm || charm.When != when || peace && charm.Does is not (CharmDeed.Ward or CharmDeed.Heal or CharmDeed.Breath or CharmDeed.Haste)
                || p.CharmRests.GetValueOrDefault(worn.Find) > CurrentTick || !Pays(p, charm))
                continue;
            // Before anything else, as what it does may wake it again. It goes by the charm, or taking it off would make it ready.
            p.CharmRests[worn.Find] = CurrentTick + (uint)(charm.Rest * SimConfig.TickRate);
            Wake(p, charm, who, beast, at ?? who?.World ?? (beast != null ? PlaceOf(beast, CurrentTick, CurrentTick) : p.World));
            _writer.Begin(MessageType.CharmWoke).Byte((byte)i);
            Send(p.Peer, Delivery.Reliable);
            SendVitals(p);
        }
    }

    /// <summary>For tests: lets a charm wake as if it was worn.</summary>
    internal void Wake(uint id, Find charm, uint other)
    {
        var p = _players[id];
        p.Pack.Restore(p.Pack.SlotFor(WornOn.Charm), new ItemStack(_options.Data.Find("found_charm")!.Index, 1, Find: charm));
        Stir(p, (Moment)charm.Deed, _players[other]);
    }

    private static bool Pays(ServerPlayer p, CharmKind charm)
    {
        if (p.God)
            return true;
        int breath = charm.Cost * Locomotion.MaxStamina / 100;
        switch (charm.Price)
        {
            case Price.Breath when p.State.Stamina > breath: p.State.Spend(breath); return true;
            case Price.Food when p.Vitals.Food >= charm.Cost: p.Vitals.Food -= charm.Cost; return true;
            case Price.Water when p.Vitals.Water >= charm.Cost: p.Vitals.Water -= charm.Cost; return true;
            // Nobody can kill themselves with it.
            case Price.Health when p.Vitals.Health > charm.Cost + 1f: p.Vitals.Health -= charm.Cost; return true;
            default: return false;
        }
    }

    private void Wake(ServerPlayer p, CharmKind charm, ServerPlayer? who, WorldCreatures.Creature? beast, Vector3 at)
    {
        p.World = PlaceOf(p);
        bool alive = beast != null && CreatureOf(beast.Id) == beast && !Protected(beast, false);
        switch (charm.Does)
        {
            case CharmDeed.Push or CharmDeed.Drag:
                ShowDeed(charm.Spell!.Does, p.World);
                Blow(p, default, charm.Spell, p.World + new Vector3(0f, 1f, 0f));
                break;
            case CharmDeed.Ward:
                Protect(p, charm.Spell!, p.State.Frame, p.State.Position);
                break;
            case CharmDeed.Flame:
                // Not right under their own feet, if there is somewhere else
                Ignite(Vector3.Distance(at, p.World) > 1f ? at : p.World + CannonRules.Way(FacingOf(p), 0f) * 1.5f, p);
                break;
            case CharmDeed.Heal:
                ShowDeed(Spell.Mend, p.World);
                p.Vitals.Health = MathF.Min(p.Vitals.Most, p.Vitals.Health + charm.Health);
                break;
            case CharmDeed.Breath:
                p.State.Stamina = (ushort)Math.Min(p.State.MostStamina, p.State.Stamina + charm.Breath * Locomotion.MaxStamina / 100);
                if (p.State.Stamina >= p.State.MostStamina / 3)
                    p.State.Set(MoveFlags.Exhausted, false);
                break;
            case CharmDeed.Haste:
                (p.HasteUntil, p.HasteBy) = (CurrentTick + (uint)(CharmKind.HasteSeconds * SimConfig.TickRate), (byte)charm.HastePercent);
                break;
            case CharmDeed.Daze:
                if (who is { Asleep: false } && !SafeNow(who))
                    who.State.Daze((byte)MathF.Round(charm.DazeSeconds * SimConfig.TickRate));
                if (alive)
                    HerdOf(beast!).Stun(beast!, CurrentTick, (uint)(2f * charm.DazeSeconds * SimConfig.TickRate));
                break;
            case CharmDeed.Venom:
                if (who is { Asleep: false } && !SafeNow(who) && charm.Health > who.Vitals.Poison)
                    (who.Vitals.Poison, who.PoisonedBy) = (charm.Health, p);
                if (alive)
                    Wound(p, beast!, charm.Health, peaceful: false);
                break;
            case CharmDeed.Bite:
                if (who != null && !who.Vitals.Dead)
                    Hurt(who, charm.Health, DeathCause.Slain, p.World, p);
                if (alive)
                    Wound(p, beast!, charm.Health, peaceful: false);
                break;
        }
    }

    /// <summary>A blow of theirs landed. Counts how many did in a row.</summary>
    private void Landed(ServerPlayer p, bool heavy, ServerPlayer? who, WorldCreatures.Creature? beast)
    {
        p.Streak = CurrentTick - p.StreakTick <= StreakTicks ? p.Streak + 1 : 1;
        p.StreakTick = CurrentTick;
        if (p.State.Under(Spell.Leech) && GiftKindOf(p) is { } leech)
        {
            p.Vitals.Health = MathF.Min(p.Vitals.Most, p.Vitals.Health + leech.Strength);
            SendVitals(p);
        }
        if (heavy)
            Stir(p, Moment.Heavy, who, beast);
        if (p.Streak < 3)
            return;
        p.Streak = 0;
        Stir(p, Moment.Third, who, beast);
    }

    /// <summary>What they did against a blow.</summary>
    private void Stopped(ServerPlayer p, BlowResult how, ServerPlayer? who, WorldCreatures.Creature? beast)
    {
        if (how is BlowResult.Parried or BlowResult.Blocked or BlowResult.Dodged)
            Stir(p, how switch { BlowResult.Parried => Moment.Parry, BlowResult.Blocked => Moment.Block, _ => Moment.Dodge }, who, beast);
    }

    /// <summary>Lets everyone near see what happens at a place without anybody doing it there.</summary>
    private void ShowDeed(Spell deed, Vector3 at)
    {
        _writer.Begin(MessageType.SpellCast).VarUInt(0);
        _writer.Byte((byte)deed);
        _writer.Vector3(at);
        _writer.Single(0f);
        _writer.Single(0f);
        SendAround(at, CastSeen);
    }

    // --- Balls ----------------------------------------------------------------------------------

    /// <summary>One that is slower than this stays where it is.</summary>
    private const float Settles = 4f;

    /// <summary>Throws the ball in hand. From then on it is anybody's.</summary>
    private void Toss(ServerPlayer p, in PlayerInput input)
    {
        if (p.Pack.KindIn(p.Hand) is not { Orb: { } orb } kind)
            return;
        var ball = p.Pack.UseUp(p.Hand) with { Count = 1 };
        PackChanged(p);
        Placed on = Frames.At(p.State.Frame, CurrentTick);
        Vector3 feet = on.ToWorld(p.State.Position), from = ArrowFlight.Shoulder(feet, input.YawRadians, p.State.Crouching);
        if (_collision.Ray(ArrowFlight.Head(feet, p.State.Crouching), from, out _))
            from = ArrowFlight.Head(feet, p.State.Crouching);
        Vector3 way = CannonRules.Way(input.YawRadians, input.PitchRadians) * orb.Speed + on.VelocityAt(feet);
        double view = SeenBy(p);
        // Whoever has everything still keeps theirs, so what lies there afterwards is one too many.
        Launch(p, 0, ArrowFlight.Launch(view, from, way, orb.Weight), new Shot(kind, orb.Damage, kind.Snow ? ShotLook.Snow : ShotLook.Orb, Orb: orb, Ball: p.Pack.Endless || kind.Snow ? default : ball, Left: orb.Bounces), CurrentTick - view);
    }

    /// <summary>A ball hit something, or stopped. It jumps off, or does what it does and lies there.</summary>
    /// <param name="flying">How fast it was.</param>
    private void Bounce(Arrow ball, ArrowEnd how, ushort struck, Vector3 place, Vector3 flying, double when, bool soft)
    {
        var orb = ball.Shot.Orb!;
        float speed = flying.Length();
        Vector3 out_ = speed > 0.1f ? -flying / speed : Vector3.UnitY;
        if (how == ArrowEnd.Stuck)
        {
            Vector3 normal = Slope(place, flying);
            Vector3 back = (flying - 2f * Vector3.Dot(flying, normal) * normal) * orb.Keeps;
            out_ = normal;
            if (ball.Shot.Left > 0 && back.Length() > Settles)
            {
                Launch(ball.By, 0, ArrowFlight.Launch(when, place + normal * 0.12f, back, orb.Weight), ball.Shot with { Left = ball.Shot.Left - 1 }, ball.Lead);
                return;
            }
        }
        Vector3 rests = place + out_ * 0.25f;
        ushort on = Frames.FrameOf(rests, struck, 0, when + ball.Lead);
        rests = Frames.Carry(on, rests, when + ball.Lead, CurrentTick);
        if (orb.Lands is { } does && !ball.Peaceful && ball.By is { } by && place.Y > _options.VoidHeight)
        {
            ShowDeed(does.Does, rests);
            switch (does.Does)
            {
                case Spell.Bolt: Ignite(place, by); break;
                case Spell.Ward: Protect(by, does, on, Frames.At(on, CurrentTick).ToLocal(rests)); break;
                case Spell.Mend: Mend(by, does, rests); break;
                default: Blow(by, default, does, rests + new Vector3(0f, 0.4f, 0f)); break;
            }
        }
        Lay(ball, on, rests, how == ArrowEnd.Stuck && !soft ? default : new Vector3(0f, 1f, 0f));
    }

    /// <summary>Puts a ball down where someone can pick it up again. Only the void keeps what falls into it.</summary>
    private void Lay(Arrow ball, ushort on, Vector3 at, Vector3 speed)
    {
        if (!ball.Shot.Ball.Empty && Objects != null && at.Y > _options.VoidHeight)
            Leave(on, at, [ball.Shot.Ball], speed);
    }

    /// <summary>Which way the surface faces that something flew into.</summary>
    private Vector3 Slope(Vector3 place, Vector3 flying)
    {
        Vector3 way = Vector3.Normalize(flying), aside = Vector3.Normalize(Vector3.Cross(way, MathF.Abs(way.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY)), over = Vector3.Cross(aside, way);
        const float apart = 0.08f, before = 0.4f, beyond = 0.6f;
        Vector3? Meets(Vector3 by) => _collision.Ray(place + by - way * before, place + by + way * beyond, out var at) ? at : null;
        // Three points on it make a plane. At an edge some of them miss, and then it simply comes back.
        if (Meets(over * apart) is { } a && Meets(aside * apart - over * apart) is { } b && Meets(-aside * apart - over * apart) is { } c && Vector3.Cross(b - a, c - a) is var normal && normal.LengthSquared() > 1e-9f)
            return Vector3.Normalize(Vector3.Dot(normal, way) > 0f ? -normal : normal);
        return -way;
    }

    /// <summary>Lays down all that are in the air, so that saving loses none.</summary>
    private void LayBalls()
    {
        foreach (var ball in _arrows.Where(a => a.Shot.Orb != null).ToList())
        {
            _arrows.Remove(ball);
            Vector3 at = ball.Flight.At(ball.Now);
            End(ball, ball.Now, ArrowEnd.Lost);
            Lay(ball, Frames.IslandFor(at, 0, CurrentTick), at, default);
        }
    }

    // --- Metal ----------------------------------------------------------------------------------

    /// <summary>What someone is about to forge, or none if nothing found goes into it. Ask before anything is used up.</summary>
    private Find Forged(ServerPlayer p, Recipe? recipe)
    {
        if (recipe is not { Makes.Found: true })
            return default;
        var metal = recipe.Needs.FirstOrDefault(n => n.Kind.Family == FindSort.Metal).Kind is { } kind ? p.Pack.NextMetal(kind.Index) : default;
        var dice = new Dice((uint)Random.Shared.Next());
        return metal.Made ? Find.Forge(recipe.Makes, metal, ref dice) : AnyFind(recipe.Makes);
    }
}
