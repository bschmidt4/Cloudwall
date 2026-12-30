using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// What tame flying animals do while nobody rides them. One of them goes with its owner: it sits on the highest thing nearby, flies on when they
/// walk away, and comes down to them when they call.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>It follows once its owner is further away than <see cref="StaysWithin"/>, and looks for something to sit on this close to them.</summary>
    private const float StaysWithin = 26f, PerchWithin = 18f;
    /// <summary>From how far away it still finds its owner, and hears them.</summary>
    private const float Follows = 1500f, Hears = 4000f;
    /// <summary>Another place has to be this much higher to be worth it.</summary>
    private const float Higher = 1.5f;
    /// <summary>It sits still for at least this long, and this long beside someone who called it or got off.</summary>
    private const uint SitsFor = 8 * SimConfig.TickRate, WaitsFor = 45 * SimConfig.TickRate;
    private const int LooksEvery = 2 * SimConfig.TickRate;
    /// <summary>What it looks for lies at most this far above or below its owner.</summary>
    private const float LooksUp = 32f, LooksDown = 8f;
    /// <summary>Nothing may hang this low over a perch, and no other one may sit this close.</summary>
    private const float Headroom = 5f, Apart = 3.5f;
    /// <summary>Only players this near are told that one takes off. Everyone else sees it once it sits.</summary>
    private const float FlightSeen = 1000f;

    /// <param name="Since">Since when it sits there.</param>
    /// <param name="Until">Until when it waits for someone to get on.</param>
    /// <param name="Tree">The tree or boulder below it, if any.</param>
    /// <param name="Loose">Someone took away what it sat on.</param>
    private readonly record struct Sits(uint Since, uint Until, PropId? Tree, bool Loose = false);

    private readonly Dictionary<uint, Sits> _sits = [];
    private readonly Dictionary<uint, (Steed Steed, TameFlight Flight, bool Holds)> _flights = [];

    /// <summary>Where those are, in case that what they fly to or from is gone.</summary>
    private readonly Dictionary<uint, Vector3> _flown = [];

    /// <summary>For tests.</summary>
    internal IEnumerable<TameFlight> TameFlights => _flights.Values.Select(f => f.Flight);

    /// <summary>Call once a tick, after everyone moved.</summary>
    private void UpdatePerches()
    {
        if (Objects == null)
            return;
        foreach (var (id, (steed, flight, holds)) in _flights.ToList())
            if (!Frames.Has(flight.To) || flight.To != 0 && !Stays(flight.To))
                GoElsewhere(steed);
            else if (CurrentTick >= flight.Ends)
            {
                _flights.Remove(id);
                _flown.Remove(id);
                Objects.Forget(id);
                uint sits = Objects.AddFlyer(flight.To, MountShape.Pose(flight.End, flight.Facing), steed.Kind, steed.Owner, steed.Health, holds);
                _sits[sits] = new Sits(CurrentTick, CurrentTick + (holds ? 0 : WaitsFor), holds && flight.To == 0 ? TreeBelow(flight.End) : null);
            }
            else
                _flown[id] = flight.PositionAt(Frames, CurrentTick);
        if (CurrentTick % LooksEvery == 0)
        {
            foreach (uint gone in _sits.Keys.Where(id => Objects.FormOf(id) == null).ToList())
                _sits.Remove(gone);
            foreach (uint id in Objects.Flyers)
                if (!_sits.TryGetValue(id, out var sits))
                    _sits[id] = new Sits(CurrentTick, 0, Objects.FrameOf(id) == 0 ? TreeBelow(Objects.PoseOf(id)!.Value.Position) : null);
                else if (sits.Tree is { } tree && _terrain?.Map.Flora.Find(tree) == null)
                {
                    // Someone felled it. With its owner around, it finds something else at once.
                    _sits[id] = new Sits(CurrentTick, 0, null, true);
                    if (!_byPeer.Values.Any(p => MayFollow(p) && CompanionOf(p, Follows)?.Id == id))
                        Objects.WakeNear(Objects.PoseOf(id)!.Value.Position, 1f);
                }
        }
        // Not everyone in the same tick
        foreach (var p in _byPeer.Values)
            if ((CurrentTick + p.Id * 7) % LooksEvery == 0)
                KeepClose(p);
    }

    private PropId? TreeBelow(Vector3 at)
    {
        foreach (var (id, prop) in _terrain?.Map.Flora.StandingNear(at.X, at.Z, Prop.LargestTree) ?? [])
            if (at.Y > prop.Position.Y + prop.Scale * 0.8f && Vector3.Distance(at, prop.Perch(RegionAt(prop.Position))) < 1f)
                return id;
        return null;
    }

    private Biome RegionAt(Vector3 at) => _terrain!.Map.Land.BiomeAt((int)at.X, (int)at.Z);

    /// <summary>The animal of someone that goes with them, or null if none of theirs is this near.</summary>
    private (uint Id, Vector3 At)? CompanionOf(ServerPlayer p, float within)
    {
        (uint, Vector3)? best = null;
        float nearest = within;
        foreach (uint id in Objects!.Flyers)
        {
            if (Objects.FlyerOf(id).Owner != p.Key)
                continue;
            Vector3 at = Objects.PoseOf(id)!.Value.Position;
            float far = Vector3.Distance(at, p.World);
            if (far >= within)
                continue;
            if (Objects.FormOf(id)!.Value.Flyer.Seed == p.Companion)
                return (id, at);
            if (far < nearest)
                (best, nearest) = ((id, at), far);
        }
        return best;
    }

    /// <summary>Whether something could follow someone where they are.</summary>
    private bool MayFollow(ServerPlayer p) => p.Watches == null && p.State is { Down: 0, Gliding: false } && p.Steed == null && !p.Asleep && Stays(p.State.Frame) && !(p.State.Frame == 0 && Underground(p.World));

    private void KeepClose(ServerPlayer p)
    {
        if (!MayFollow(p) || _flights.Values.Any(f => f.Steed.Owner == p.Key) || CompanionOf(p, Follows) is not var (id, at) || Objects!.IsMoving(id))
            return;
        var sits = _sits.GetValueOrDefault(id, new Sits(CurrentTick, 0, null));
        bool far = new Vector2(at.X - p.World.X, at.Z - p.World.Z).Length() > StaysWithin || MathF.Abs(at.Y - p.World.Y) > LooksUp + 10f;
        if (!far && !sits.Loose && (CurrentTick < sits.Until || CurrentTick - sits.Since < SitsFor))
            return;
        if (FindPerch(p, id) is var (frame, perch, _) && (far || sits.Loose || perch.Y > at.Y + Higher))
            FlyOff(id, at, frame, perch, FacingFrom(perch, p.World), holds: true);
        else if ((far || sits.Loose) && SpotBeside(p) is var (land, spot))
            FlyOff(id, at, land, spot, FacingFrom(spot, p.World), holds: false);
        else if (sits.Loose)
        {
            _sits[id] = sits with { Loose = false };
            Objects.WakeNear(at, 1f);
        }
    }

    private static float FacingFrom(Vector3 at, Vector3 to) => MathF.Atan2(at.X - to.X, at.Z - to.Z);

    // --- Where to ------------------------------------------------------------------------------------

    /// <summary>The highest thing near someone that one can sit on, in the world.</summary>
    /// <param name="except">The animal itself.</param>
    private (ushort Frame, Vector3 At, float Worth)? FindPerch(ServerPlayer p, uint except)
    {
        Vector3 middle = p.World;
        var others = Objects!.Flyers.Where(o => o != except).Select(o => Objects.PoseOf(o)!.Value.Position)
            .Concat(_flights.Where(f => f.Key != except).Select(f => Frames.At(f.Value.Flight.To, CurrentTick).ToWorld(f.Value.Flight.End))).Where(o => Vector3.Distance(o, middle) < PerchWithin * 3f).ToList();
        (ushort Frame, Vector3 At, float Worth)? best = null;
        // Best guesses first, as looking whether anything is in the way takes time.
        var tops = new List<(Vector3 At, ushort Ship, bool Solid)>();
        if (p.State.Frame == 0 && _terrain != null)
            foreach (var (_, prop) in _terrain.Map.Flora.StandingNear(middle.X, middle.Z, PerchWithin))
                tops.Add((prop.Perch(RegionAt(prop.Position)), 0, prop.Kind == PropKind.Rock));
        else if (IslandOf(p) is { } island)
        {
            Placed lies = Frames.At(p.State.Frame, CurrentTick);
            foreach (var prop in island.Rooted)
                if (lies.ToWorld(island.PerchOf(prop)) is var top && Flat(top, middle) < PerchWithin)
                    tops.Add((top, 0, prop.Kind == PropKind.Rock));
        }
        if (Builds != null)
            Tops(Builds, default, 0);
        foreach (var ship in Frames.Ships)
            if (ship.Hull is { } hull && ship.PlacedAt(CurrentTick, Frames) is var on && Vector3.Distance(on.Middle, middle) < 100f)
                Tops(hull, on, ship.Id);
        foreach (var (at, ship, solid) in tops.Where(t => MathF.Abs(t.At.Y - middle.Y) < LooksUp).OrderByDescending(t => WorthOf(t.At)))
        {
            if (best is { } found && WorthOf(at) <= found.Worth)
                break;
            // A solid top has to be the first thing that comes from above. Leaves aren't solid, so there must only be nothing over them.
            bool free = !_collision.Ray(at + new Vector3(0f, Headroom, 0f), at + new Vector3(0f, solid ? -0.3f : 0.1f, 0f), out var hit);
            if (free != solid && (free || MathF.Abs(hit.Y - at.Y) < 0.25f))
                Take(solid ? hit : at, ship);
        }
        // The ground itself, such as the top of a cliff or of what is left of a ruin
        for (int i = 0; i < 24; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * 2.39996f);
            float away = 4f + (PerchWithin - 4f) * (i + 1f) / 24f;
            Vector3 over = middle + new Vector3(sin * away, LooksUp, cos * away);
            if (_collision.Ray(over, over - new Vector3(0f, LooksUp + LooksDown, 0f), out var ground, out ushort ship) && ship == 0 && !(_collision.WaterAt(ground, out _) > ground.Y))
                Take(ground, 0);
        }
        return best;

        float WorthOf(Vector3 at) => at.Y - 0.12f * Flat(at, middle);

        void Tops(BuildingMap map, Placed on, ushort ship)
        {
            foreach (var (building, piece, _) in map.PiecesNear(on.ToLocal(middle), PerchWithin, flat: true))
                // Nobody wants it on what they use.
                if (!(PieceForm.OnFloor(piece.Shape) || piece.Shape is PieceShape.Balloon or PieceShape.Door or PieceShape.Helm or PieceShape.Engine or PieceShape.Stairs))
                    foreach (var box in building.BoxesOf(piece))
                        tops.Add((on.ToWorld(box.Center + new Vector3(0f, HalfHeight(box), 0f)), ship, true));
        }

        void Take(Vector3 at, ushort ship)
        {
            if (best is { } found && WorthOf(at) <= found.Worth || others.Exists(o => Vector3.Distance(o, at) < Apart))
                return;
            ushort frame = Frames.FrameOf(at, ship, p.State.Frame, CurrentTick);
            if (Stays(frame))
                best = (frame, at, WorthOf(at));
        }
    }

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    /// <summary>How far the top of a box is above its middle, whichever way it is turned.</summary>
    private static float HalfHeight(in SolidBox box)
    {
        // Straight up from the middle to the first side
        Vector3 up = Vector3.Abs(Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(box.Turn)));
        return MathF.Min(MathF.Min(up.X < 1e-4f ? float.MaxValue : box.Size.X / 2f / up.X, up.Y < 1e-4f ? float.MaxValue : box.Size.Y / 2f / up.Y), up.Z < 1e-4f ? float.MaxValue : box.Size.Z / 2f / up.Z);
    }

    /// <summary>Somewhere beside someone where one can land, in the world, or null.</summary>
    private (ushort Frame, Vector3 At)? SpotBeside(ServerPlayer p)
    {
        float facing = FacingOf(p);
        foreach (float away in (ReadOnlySpan<float>)[2.6f, 1.8f, 4f])
            for (int i = 0; i < 8; i++)
            {
                // Ahead of them if possible, where they see it come, but not right before their nose
                float turn = facing + ((i & 1) == 0 ? 1f : -1f) * (0.5f + i / 2 * 0.75f);
                Vector3 way = new Vector3(-MathF.Sin(turn), 0f, -MathF.Cos(turn)) * away, chest = p.World + new Vector3(0f, Locomotion.ChestHeight, 0f);
                if (_collision.Ray(chest, chest + way, out _))
                    continue;
                bool solid = _collision.Ray(chest + way, chest + way - new Vector3(0f, 7f, 0f), out var ground, out ushort ship);
                float water = _collision.WaterAt(p.World + way, out _) - Locomotion.FlyerDraft;
                if (water > p.World.Y - 6f && !(solid && ground.Y > water))
                    return (0, (p.World + way) with { Y = water });
                if (solid && Frames.FrameOf(ground, ship, p.State.Frame, CurrentTick) is var frame && Stays(frame))
                    return (frame, ground);
            }
        return null;
    }

    // --- On its way ----------------------------------------------------------------------------------

    /// <summary>Lets one that sits somewhere fly to somewhere else. Both places are in the world.</summary>
    private void FlyOff(uint id, Vector3 from, ushort frame, Vector3 to, float facing, bool holds)
    {
        var (owner, health) = Objects!.FlyerOf(id);
        ushort leaves = Objects.FrameOf(id);
        var steed = new Steed(Objects.FormOf(id)!.Value.Flyer, id) { Owner = owner, Health = health };
        Objects.Remove(id);
        _sits.Remove(id);
        Launch(steed, leaves, from, frame, to, facing, holds);
    }

    private void Launch(Steed steed, ushort leaves, Vector3 from, ushort frame, Vector3 to, float facing, bool holds)
    {
        float far = Vector3.Distance(from, to), rise = Math.Clamp(far * 0.12f, 1.5f, 14f);
        for (int more = 0; more < 4 && !Clear(rise); more++)
            rise += 6f;
        Placed there = Frames.At(frame, CurrentTick);
        var flight = new TameFlight(steed.Id, steed.Kind.Seed, leaves, Frames.At(leaves, CurrentTick).ToLocal(from), frame, there.ToLocal(to), there.FacingIn(facing), CurrentTick, TameFlight.TicksFor(far), rise);
        _flights[steed.Id] = (steed, flight, holds);
        _flown[steed.Id] = from;
        flight.Write(_writer.Begin(MessageType.TameFlight));
        foreach (var p in _byPeer.Values)
            if (Vector3.Distance(p.World, from) < FlightSeen || Vector3.Distance(p.World, to) < FlightSeen)
                Send(p.Peer, Delivery.Reliable);

        bool Clear(float rise)
        {
            Vector3 last = At(0.08f);
            for (int i = 2; i <= 12; i++)
            {
                Vector3 next = At(i / 13f);
                if (_collision.Ray(last, next, out _))
                    return false;
                last = next;
            }
            return true;

            Vector3 At(float e) => Vector3.Lerp(from, to, e * e * (3f - 2f * e)) + new Vector3(0f, rise * 4f * e * (1f - e) + 0.7f, 0f);
        }
    }

    /// <summary>Those that wait on a ship or an island that is about to be gone, no longer there. Let them <see cref="GoElsewhere"/> once it is.</summary>
    private List<Steed> TakeOff(ushort frame)
    {
        var all = new List<Steed>();
        foreach (uint id in Objects?.Flyers.Where(id => Objects.FrameOf(id) == frame).ToList() ?? [])
        {
            var (owner, health) = Objects!.FlyerOf(id);
            all.Add(new Steed(Objects.FormOf(id)!.Value.Flyer, id) { Owner = owner, Health = health });
            _flown[id] = Objects.PoseOf(id)!.Value.Position;
            Objects.Remove(id);
            _sits.Remove(id);
        }
        return all;
    }

    /// <summary>What it flew to is gone. It is never lost because of that.</summary>
    private void GoElsewhere(Steed steed)
    {
        Vector3 here = _flown.GetValueOrDefault(steed.Id);
        if (_byPeer.Values.FirstOrDefault(p => p.Key == steed.Owner) is { } owner && MayFollow(owner) && FindPerch(owner, steed.Id) is var (frame, perch, _))
        {
            Launch(steed, 0, here, frame, perch, FacingFrom(perch, owner.World), holds: true);
            return;
        }
        // Otherwise to the nearest place where people start
        Vector3 start = default;
        if (_terrain is { Map: var map })
        {
            var near = map.Land.Starts.MinBy(s => Vector2.DistanceSquared(new(s.X, s.Z), new(here.X, here.Z)));
            start = new Vector3(near.X + 3f, map.StandingHeightAt(near.X + 3f, near.Z + 3f), near.Z + 3f);
        }
        Launch(steed, 0, here, 0, start, 0f, holds: false);
    }

    // --- Calling it ----------------------------------------------------------------------------------

    private bool OnCallBird(ServerPlayer p)
    {
        // Whistles come one after another.
        if (CurrentTick < p.CallsFrom || p.Steed != null || p.State.Down > 0 || Objects == null)
            return true;
        p.CallsFrom = CurrentTick + SimConfig.TickRate / 2;
        var way = _flights.Values.Where(f => f.Steed.Owner == p.Key).OrderByDescending(f => f.Steed.Kind.Seed == p.Companion).FirstOrDefault();
        var sits = way.Steed == null ? CompanionOf(p, Hears) : null;
        var kind = way.Steed?.Kind ?? (sits is var (one, _) ? Objects.FormOf(one)!.Value.Flyer : default);
        if (way.Steed == null && sits == null)
        {
            Tell(p, FlyerNews.Unheard, default);
            return true;
        }
        p.Companion = kind.Seed;
        // It is on its way to them already, or waits right there.
        if (way.Steed != null && !way.Holds && Vector3.Distance(Frames.At(way.Flight.To, CurrentTick).ToWorld(way.Flight.End), p.World) < 6f)
            return true;
        if (sits is var (near, at) && Vector3.Distance(at, p.World) < 4.5f)
        {
            _sits[near] = new Sits(CurrentTick, CurrentTick + WaitsFor, _sits.GetValueOrDefault(near).Tree);
            return true;
        }
        if (!Stays(p.State.Frame) || p.State.Frame == 0 && Underground(p.World) || SpotBeside(p) is not var (frame, spot))
        {
            Tell(p, FlyerNews.NoRoom, kind);
            return true;
        }
        float facing = FacingFrom(spot, p.World);
        if (way.Steed != null)
            Launch(way.Steed, 0, way.Flight.PositionAt(Frames, CurrentTick), frame, spot, facing, holds: false);
        else if (sits is var (id, from))
            FlyOff(id, from, frame, spot, facing, holds: false);
        Tell(p, FlyerNews.Comes, kind, (int)MathF.Ceiling(_flights.Values.First(f => f.Steed.Kind == kind && f.Steed.Owner == p.Key).Flight.Ticks * SimConfig.TickDelta));
        return true;
    }
}
