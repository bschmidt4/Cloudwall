using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>What staffs do. Whether someone can use theirs is part of moving, so that they see it at once. See Locomotion.Magic.cs.</summary>
public sealed partial class GameServer
{
    private const float CastSeen = 120f;

    /// <summary>A crash in the few seconds that it stays loses it, which is no reason to save it.</summary>
    private sealed class Ward(uint id, string by, ushort frame, Vector3 at, SpellKind kind, uint ends)
    {
        public readonly uint Id = id;
        public readonly string By = by;
        /// <summary>The island it is on, and where on that.</summary>
        public readonly ushort Frame = frame;
        public readonly Vector3 At = at;
        public readonly SpellKind Kind = kind;
        public readonly uint Ends = ends;
        public float Left = kind.Strength;
        /// <summary>Everyone who was told about it.</summary>
        public readonly HashSet<uint> Told = [];
    }

    private readonly List<Ward> _wards = [];
    private uint _nextWard = 1;
    internal int WardCount => _wards.Count;

    /// <param name="before">Where they were before, which matters for a jump.</param>
    private void Cast(ServerPlayer p, in PlayerInput input, Vector3 before)
    {
        if (p.Pack.KindIn(p.Hand) is not { Spell: { } spell } staff)
            return;
        if (spell.Does == Spell.Toss)
        {
            p.World = PlaceOf(p);
            ShowCast(p, input, before, Spell.Toss);
            Toss(p, input);
            return;
        }
        WearTool(p);
        p.World = PlaceOf(p);
        Do(p, input, before, spell, staff);
        if (staff.Way != Way.None)
        {
            Adorn(p, input, before, staff.Way, spell, staff);
            SendVitals(p);
        }
    }

    /// <summary>Lets the others see what someone does.</summary>
    private void ShowCast(ServerPlayer p, in PlayerInput input, Vector3 before, Spell deed)
    {
        _writer.Begin(MessageType.SpellCast).VarUInt(p.Id);
        _writer.Byte((byte)deed);
        _writer.Vector3(deed == Spell.Blink ? before : p.World);
        _writer.Single(input.YawRadians);
        _writer.Single(input.PitchRadians);
        foreach (var other in _byPeer.Values)
            if ((other != p ? other.Visible.ContainsKey(p.Id) : _byItself == p) && Vector3.DistanceSquared(other.World, p.World) < CastSeen * CastSeen)
                Send(other.Peer, Delivery.Reliable);
    }

    /// <param name="by">What did it, if it was a staff.</param>
    private void Do(ServerPlayer p, in PlayerInput input, Vector3 before, SpellKind spell, ItemKind by)
    {
        ShowCast(p, input, before, spell.Does);
        switch (spell.Does)
        {
            case Spell.Bolt:
                Loose(p, input, spell.Bolt!, 1f, new Shot(by, spell.Strength, ShotLook.Fire, Breaks: spell.Burns));
                break;
            case Spell.Gust or Spell.Pull or Spell.Quake:
                Blow(p, input, spell);
                break;
            case Spell.Ward:
                Protect(p, spell);
                break;
            case Spell.Mend:
                Mend(p, spell);
                break;
            default:
                Perform(p, input, spell);
                break;
        }
    }

    /// <summary>Throws back everyone in front, and turns whatever flies there. Or drags them closer, or throws back everyone around.</summary>
    /// <param name="middle">Where it comes from if not from them. Then it goes all around.</param>
    private void Blow(ServerPlayer p, in PlayerInput input, SpellKind gust, Vector3? middle = null)
    {
        Vector3 eyes = middle ?? Eyes(p), way = CannonRules.Way(input.YawRadians, input.PitchRadians), flat = CannonRules.Way(input.YawRadians, 0f);
        // How much of it gets somewhere, or 0.
        float Share(Vector3 at)
        {
            Vector3 to = at - eyes;
            float distance = to.Length();
            if (gust.Does == Spell.Quake || middle != null)
                return distance > gust.Reach ? 0f : 1f - 0.5f * distance / gust.Reach;
            return distance > gust.Reach || distance > 1f && Vector3.Dot(to, way) < SpellKind.GustCos * distance && Vector3.Dot(to, flat) < SpellKind.GustCos * distance ? 0f : 1f - 0.5f * distance / gust.Reach;
        }
        // Where something there is thrown, and how fast
        Vector3 Thrown(Vector3 at, float share)
        {
            Vector3 away = (at - eyes) with { Y = 0f };
            float distance = away.Length();
            away = distance > 0.1f ? away / distance : flat;
            // About so fast that they come to lie in front of them
            return gust.Does switch { Spell.Pull => away * -MathF.Min(gust.Strength, MathF.Sqrt(MathF.Max(0f, distance - 1.5f) * 11f)), Spell.Quake => away * (gust.Strength * share), _ => flat * (gust.Strength * share) };
        }
        if (_options.Data.Combat is { } rules && !InPeace(p, rules))
        {
            _inTheWay.Clear();
            _grid.Query(eyes, gust.Reach + 2f, _inTheWay);
            foreach (uint id in _inTheWay.ToList())
                if ((id != p.Id || middle != null && middle != p.World + new Vector3(0f, 1f, 0f)) && _players.TryGetValue(id, out var target) && !InPeace(target, rules) && !DodgesNow(target) && (id == p.Id || !SafeNow(target))
                    && target.World + new Vector3(0f, 1f, 0f) is var chest && Share(chest) is > 0f and var share && !_collision.WallBetween(eyes, chest))
                {
                    StopMaking(target);
                    EndLine(target);
                    Vector3 thrown = Thrown(chest, share);
                    KnockDown(target, thrown + new Vector3(0f, thrown.Length() * 0.4f, 0f));
                }
        }
        foreach (uint id in p.Creatures.ToList())
            if (CreatureOf(id) is { } c && PlaceOf(c, CurrentTick, CurrentTick) + new Vector3(0f, 0.4f, 0f) is var place && Share(place) is > 0f and var share && !_collision.WallBetween(eyes, place))
            {
                if (Protected(c, p.State.Frame == 0 && _options.Data.Combat is { } peace && InPeace(p, peace)))
                    continue;
                var herd = HerdOf(c);
                herd.Provoke(c, SeenFrom(c, p), heavy: false, CurrentTick);
                Provoke(c.Frame, p);
                if (c.Party != null)
                    Robbed(p, c, killed: false);
                Vector3 thrown = Thrown(place, share), along = Frames.At(c.Frame, CurrentTick).In(Vector3.Normalize(thrown + flat * 1e-3f));
                float far = gust.Does == Spell.Pull ? MathF.Max(0f, Vector2.Distance(new(place.X, place.Z), new(eyes.X, eyes.Z)) - 1.5f) : gust.Reach * 0.6f * share;
                herd.Shove(c, CurrentTick, new Vector2(along.X, along.Z), far);
            }
        if (gust.Does != Spell.Gust)
            return;
        foreach (var arrow in _arrows.ToList())
        {
            // Balls of stone are too heavy and too fast.
            if (arrow.By == p || arrow.Shot.Look is not (ShotLook.Arrow or ShotLook.Fire or ShotLook.FireArrow))
                continue;
            Vector3 at = arrow.Flight.At(arrow.Now);
            if (Share(at) <= 0f || _collision.WallBetween(eyes, at))
                continue;
            _arrows.Remove(arrow);
            End(arrow, arrow.Now, ArrowEnd.Lost);
            // From now on it belongs to whoever turned it.
            Launch(p, 0, ArrowFlight.Launch(CurrentTick, at, way * MathF.Max(10f, arrow.Flight.VelocityAt(arrow.Now).Length() * 0.6f)), arrow.Shot);
        }
    }

    private void Protect(ServerPlayer p, SpellKind spell) => Protect(p, spell, p.State.Frame, p.State.Position);

    private void Protect(ServerPlayer p, SpellKind spell, ushort frame, Vector3 at)
    {
        // Everyone has one at a time.
        if (_wards.Find(w => w.By == p.Key) is { } old)
            EndWard(old);
        var ward = new Ward(_nextWard++, p.Key, frame, at, spell, CurrentTick + (uint)(spell.Seconds * SimConfig.TickRate));
        _wards.Add(ward);
        ShowWard(ward, stood: false);
    }

    private Vector3 PlaceOf(Ward ward) => Frames.At(ward.Frame, CurrentTick).ToWorld(ward.At);

    private void EndWard(Ward ward)
    {
        _wards.Remove(ward);
        ward.Left = 0f;
        TellWard(ward);
    }

    private void TellWard(Ward ward)
    {
        _writer.Begin(MessageType.WardStruck).VarUInt(ward.Id);
        _writer.Byte(ShareOf(ward));
        foreach (uint id in ward.Told)
            if (TryViewer(id, out var p))
                Send(p.Peer, Delivery.Reliable);
    }

    private static byte ShareOf(Ward ward) => (byte)Math.Clamp(MathF.Ceiling(ward.Left / ward.Kind.Strength * 100f), 0f, 100f);

    /// <summary>Tells everyone near a ward who doesn't know of it yet.</summary>
    /// <param name="stood">Whether it has been there for a while.</param>
    private void ShowWard(Ward ward, bool stood)
    {
        Vector3 place = PlaceOf(ward);
        foreach (var p in _byPeer.Values)
        {
            if (Vector3.DistanceSquared(p.World, place) > CastSeen * CastSeen || !ward.Told.Add(p.Id))
                continue;
            _writer.Begin(MessageType.WardRaised).VarUInt(ward.Id);
            _writer.VarUInt(ward.Frame);
            _writer.Vector3(ward.At);
            _writer.Single(ward.Kind.Reach);
            _writer.Single((ward.Ends - CurrentTick) * SimConfig.TickDelta);
            _writer.Bool(stood);
            Send(p.Peer, Delivery.Reliable);
            if (!stood)
                continue;
            _writer.Begin(MessageType.WardStruck).VarUInt(ward.Id);
            _writer.Byte(ShareOf(ward));
            Send(p.Peer, Delivery.Reliable);
        }
    }

    /// <summary>Call once per tick. Everyone was told how long they stay, so nobody needs to hear of the end.</summary>
    private void FadeWards()
    {
        _wards.RemoveAll(w => CurrentTick >= w.Ends || !Frames.Has(w.Frame));
        // Whoever comes closer or logs in sees those that already stand.
        if (CurrentTick % 10 == 0)
            foreach (var ward in _wards)
                ShowWard(ward, stood: true);
    }

    /// <summary>Lets wards around someone take a blow for them. Returns whether nothing is left of it.</summary>
    private bool Warded(ServerPlayer target, ref float damage)
    {
        if (damage <= 0f)
            return false;
        Vector3 chest = target.World + new Vector3(0f, 1f, 0f);
        foreach (var ward in _wards.ToList())
        {
            if (Vector3.DistanceSquared(PlaceOf(ward), chest) > ward.Kind.Reach * ward.Kind.Reach)
                continue;
            float taken = MathF.Min(ward.Left, damage);
            (ward.Left, damage) = (ward.Left - taken, damage - taken);
            if (ward.Left <= 0.01f)
                EndWard(ward);
            else
                TellWard(ward);
            if (damage <= 0.01f)
            {
                damage = 0f;
                return true;
            }
        }
        return false;
    }
}
