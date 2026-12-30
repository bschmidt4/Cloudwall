using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Tests;

/// <summary>Adds the hulls of all ships to a world. Only boxes that lie straight are solid, which is all but stairs and roofs.</summary>
internal sealed class FleetCollision(ICollisionWorld land) : ICollisionWorld
{
    private sealed class Solid(ShipFrame ship)
    {
        public readonly ShipFrame Ship = ship;
        public Placed At;
        public int Pieces = -1;
        public SolidBox[] Boxes = [];
        public BoxCollision Hull = new();
        /// <summary>What nobody can see through.</summary>
        public SolidBox[] Walls = [];
    }

    private readonly SortedDictionary<ushort, Solid> _ships = [];

    public void PlaceFrames(FrameTable frames, double tick)
    {
        land.PlaceFrames(frames, tick);
        foreach (ushort gone in _ships.Keys.Where(id => frames.Ship(id) != _ships[id].Ship).ToList())
            _ships.Remove(gone);
        foreach (var ship in frames.Ships)
        {
            if (!_ships.TryGetValue(ship.Id, out var its))
                _ships[ship.Id] = its = new Solid(ship);
            its.At = ship.PlacedAt(tick, frames);
            // A door that opens changes it too.
            int pieces = ship.Hull?.Buildings.Values.Sum(b => b.Pieces.Sum(p => (int)p.Id * 2 + (p.Open ? 1 : 0))) ?? 0;
            if (pieces == its.Pieces)
                continue;
            its.Pieces = pieces;
            var all = ship.Hull!.Buildings.Values.SelectMany(b => b.Pieces.SelectMany(p => b.BoxesOf(p).Select(box => (p.Shape, Box: box)))).ToList();
            its.Boxes = [.. all.Select(a => a.Box)];
            its.Walls = [.. all.Where(a => !PieceForm.SeenPast(a.Shape)).Select(a => a.Box)];
            its.Hull = new BoxCollision([.. its.Boxes.Select(Straight).OfType<(Vector3, Vector3)>()]);
        }
    }

    private static (Vector3, Vector3)? Straight(SolidBox box)
    {
        Vector3 half = Vector3.Abs(Vector3.Transform(box.Size / 2f, box.Turn));
        Vector3 up = Vector3.Transform(Vector3.UnitY, box.Turn);
        return MathF.Abs(up.Y) > 0.99f ? (box.Center - half, box.Center + half) : null;
    }

    private static bool Sweep(Solid ship, Vector3 feet, Vector3 motion, out SweepHit hit)
    {
        bool any = ship.Hull.Sweep(ship.At.ToLocal(feet), ship.At.In(motion), out hit);
        hit = hit with { Travel = ship.At.Out(hit.Travel), Normal = ship.At.Out(hit.Normal) };
        return any;
    }

    private bool Sweep(ushort without, Vector3 feet, Vector3 motion, out SweepHit hit)
    {
        bool any = land.Sweep(feet, motion, out hit);
        foreach (var (id, ship) in _ships)
            if (id != without && Sweep(ship, feet, motion, out var other) && (!any || other.Travel.LengthSquared() < hit.Travel.LengthSquared()))
                (any, hit) = (true, other);
        return any;
    }

    public bool Sweep(Vector3 feet, Vector3 motion, out SweepHit hit) => Sweep(0, feet, motion, out hit);
    public bool SweepBeside(ushort ship, Vector3 feet, Vector3 motion, out SweepHit hit) => Sweep(ship, feet, motion, out hit);
    public float? Reaches(ushort ship, Vector3 feet, Vector3 motion) => _ships.TryGetValue(ship, out var its) && Sweep(its, feet, motion, out var hit) ? hit.Travel.Length() : null;

    public bool Ray(Vector3 from, Vector3 to, out Vector3 at) => Ray(from, to, out at, out _);

    public bool Ray(Vector3 from, Vector3 to, out Vector3 at, out ushort ship)
    {
        bool any = land.Ray(from, to, out at, out ship);
        float nearest = any ? Vector3.Distance(from, at) / Vector3.Distance(from, to) : float.MaxValue;
        foreach (var (id, its) in _ships)
            foreach (var box in its.Boxes)
                if (box.Meets(its.At.ToLocal(from), its.At.ToLocal(to)) is { } far && far < nearest)
                    (any, nearest, at, ship) = (true, far, Vector3.Lerp(from, to, far), id);
        return any;
    }

    public bool Blocks(in SolidBox box, out ushort island) => land.Blocks(box, out island);
    public bool WallBetween(Vector3 from, Vector3 to) => land.WallBetween(from, to) || _ships.Values.Any(s => s.Walls.Any(b => b.Meets(s.At.ToLocal(from), s.At.ToLocal(to)) != null));

    public bool Hook(Vector3 from, Vector3 to, out Vector3 at, out ushort frame)
    {
        if (land.Hook(from, to, out at, out frame))
            return true;
        return Ray(from, to, out at, out frame) && frame != 0;
    }

    public bool HookHolds(Vector3 at) => _ships.Values.Any(s => s.Boxes.Any(b => b.DistanceTo(s.At.ToLocal(at)) < 0.1f)) || land.HookHolds(at);

    public bool OnSnow(Vector3 feet) => land.OnSnow(feet);
    public ICollisionWorld Riding => _ships.Count == 0 ? land.Riding : this;
    public bool SweepWheels(Vector3 axle, Vector3 motion, out SweepHit hit)
    {
        bool any = land.SweepWheels(axle, motion, out hit);
        foreach (var ship in _ships.Values)
            if (Sweep(ship, axle, motion, out var other) && (!any || other.Travel.LengthSquared() < hit.Travel.LengthSquared()))
                (any, hit) = (true, other);
        return any;
    }
    public bool OnRoad(Vector3 feet) => land.OnRoad(feet);
    public float GroundAt(Vector3 feet) => land.GroundAt(feet);
    public float WaterAt(Vector3 feet, out Vector3 flow) => land.WaterAt(feet, out flow);
}
