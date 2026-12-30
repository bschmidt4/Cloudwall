using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// The little birds in the sky around the player: which there are, where they come from, what frightens them, and what they see lying dead. They are only
/// there to be looked at. Nobody else sees the same ones.
/// </summary>
public partial class BirdField(ClientSession session) : Node3D
{
    /// <summary>Beyond this they are gone, and new ones come instead. Geese are seen from further away.</summary>
    private const float Gone = 210f, GoneWedge = 460f;
    private const int Most = 10;

    private readonly List<FlockView> _all = [];
    private readonly List<(Vector3 At, float Reach)> _dangers = [], _seen = [];
    private readonly PhysicsRayQueryParameters3D _down = new() { CollisionMask = GodotCollision.WorldLayer | GodotCollision.WallLayer };
    private float _untilNext, _untilWedge = 6f, _clock;
    private Vector3 _was, _pace;
    private bool _began;
    private double _tick;

    public BirdField() : this(null!) { }

    /// <summary>For checks.</summary>
    public IEnumerable<Flock> Flocks => _all.Select(v => v.Flock);
    /// <summary>For checks: how long all of them took in this frame, in milliseconds.</summary>
    public double Took { get; private set; }

    /// <summary>What was loud just now, and how far it frightens birds.</summary>
    private static readonly List<(Vector3 At, float Reach)> Bangs = [];
    public static void Bang(string sound, Vector3 at)
    {
        float reach = sound switch { "gun" or "blast" or "thunder" or "ship-breaks" => 70f, "cannon" => 110f, "tree-falls" or "boulder-breaks" or "spell-quake" => 35f, "chop" or "mine" or "hammer" or "wolf-howls" => 14f, _ => 0f };
        if (reach > 0f && Bangs.Count < 16)
            Bangs.Add((at, reach));
    }

    /// <summary>Which kinds live somewhere, with how often each of them comes. Null stands for the void and the islands in it.</summary>
    private static (BirdKind Kind, int Share)[] Living(Biome region) => region switch
    {
        Biome.Meadow => [(BirdKind.Sparrow, 5), (BirdKind.Dove, 3), (BirdKind.Starling, 3), (BirdKind.Crow, 1)],
        Biome.Forest => [(BirdKind.Sparrow, 5), (BirdKind.Dove, 2), (BirdKind.Crow, 2), (BirdKind.Starling, 1)],
        Biome.Highlands => [(BirdKind.Sparrow, 3), (BirdKind.Dove, 2), (BirdKind.Crow, 2), (BirdKind.Starling, 2)],
        Biome.Mountains => [(BirdKind.Crow, 3), (BirdKind.Dove, 1)],
        Biome.Canyon => [(BirdKind.Crow, 3), (BirdKind.Dove, 2)],
        Biome.Swamp => [(BirdKind.Egret, 4), (BirdKind.Starling, 1), (BirdKind.Crow, 1)],
        Biome.Jungle => [(BirdKind.Parrot, 6), (BirdKind.Egret, 1), (BirdKind.Sparrow, 1)],
        Biome.Volcanic => [(BirdKind.Crow, 1)],
        _ => [(BirdKind.Gull, 5), (BirdKind.Sparrow, 2), (BirdKind.Dove, 2), (BirdKind.Parrot, 1)],
    };
    private static int Usual(Biome region) => region switch { Biome.Meadow or Biome.Forest or Biome.Jungle => 7, Biome.Highlands or Biome.Swamp => 5, Biome.Volcanic => 2, _ => 4 };

    /// <param name="crown">The top of the leafy tree above a place on an island, or null.</param>
    /// <param name="around">Where people and animals are, and how fast they go.</param>
    /// <param name="dead">Where animals lie, and for how long already.</param>
    /// <param name="shy">Whether nothing may be there at all, as below the ground.</param>
    public void Draw(double tick, Vector3 self, ushort on, Biome region, in SkyState sky, float daylight, bool shy, Func<NVector3, float?> crown, IEnumerable<(Vector3 At, float Speed)> around, IEnumerable<(Vector3 At, float Age)> dead, float delta)
    {
        if (delta <= 0f)
            return;
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        (_tick, _clock) = (tick, _clock + delta);
        _crown = crown;
        if (_began)
            _pace = _pace.Lerp((self - _was).LimitLength(40f * delta) / delta, 1f - MathF.Exp(-2f * delta));
        _was = self;
        _seen.Clear();
        foreach (var (at, speed) in around)
            _seen.Add((at, speed < 0.3f ? 3.2f : 4.5f + MathF.Min(9f, speed * 0.9f)));
        _seen.AddRange(Bangs);
        Bangs.Clear();
        // They sleep at night, and hide from rain and storms.
        bool fair = daylight > 0.35f && sky.Falling < 0.25f && sky.Sand + sky.Ash + sky.Frost + sky.Bolts < 0.25f && sky.Mist < 0.8f;
        Visible = !shy;
        Carrion(dead, fair && !shy, self);
        Come(self, on, region, fair && !shy);
        for (int i = _all.Count - 1; i >= 0; i--)
        {
            var view = _all[i];
            var flock = view.Flock;
            if (!session.Frames.Has(view.Frame))
            {
                Drop(i);
                continue;
            }
            Placed under = session.Frames.At(view.Frame, tick);
            float far = under.ToWorld(flock.Middle.ToShared()).ToGodot().DistanceTo(self), most = flock.Kind.Wedge ? GoneWedge : Gone;
            if (far > most || flock.Aims == Flock.Aim.Leaves && far > most * 0.7f)
            {
                Drop(i);
                continue;
            }
            // Nobody stays forever, but nobody leaves while it sits, either.
            if (!fair || flock.Age > view.Stays && flock.Sitting == 0 && flock.Aims == Flock.Aim.Roams)
                flock.Leave();
            if (view.Frame == 0 && !flock.Kind.Wedge)
                flock.Home = (self, 48f);
            _dangers.Clear();
            foreach (var (at, reach) in _seen)
                if (at.DistanceSquaredTo(self) < 200f * 200f)
                    _dangers.Add((under.ToLocal(at.ToShared()).ToGodot(), reach));
            if (flock.Tired)
                Alight(flock, view.Frame, self);
            flock.Step(delta, _dangers);
            var middle = under.ToWorld(flock.Middle.ToShared()).ToGodot();
            view.Transform = new Transform3D(new Basis(Vector3.Up, under.FacingOut(0f)), middle);
            view.Draw();
            if (flock.Kind.Call is { } call && !shy && far < 160f && (view.UntilCall -= delta) <= 0f)
            {
                view.UntilCall = 5f + 11f * GD.Randf();
                Sounds.At(call, under.ToWorld(flock.Anyone.ToShared()).ToGodot());
            }
        }
        _began = true;
        Took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
    }

    private Func<NVector3, float?> _crown = _ => null;

    /// <summary>How high the leaves of a tree reach, for each square of <see cref="Cell"/> meters around its trunk.</summary>
    private static readonly Dictionary<Mesh, float[]> Crowns = [];
    private const float Cell = 0.4f;
    private const int Cells = 24;

    private static float[] CrownOf(Mesh mesh)
    {
        if (Crowns.TryGetValue(mesh, out var known))
            return known;
        var tops = new float[Cells * Cells];
        foreach (var at in mesh.GetFaces())
        {
            int x = Mathf.FloorToInt(at.X / Cell) + Cells / 2, z = Mathf.FloorToInt(at.Z / Cell) + Cells / 2;
            if (x is >= 0 and < Cells && z is >= 0 and < Cells)
                tops[z * Cells + x] = MathF.Max(tops[z * Cells + x], at.Y);
        }
        // Only corners of leaves were counted, so what lies between them is closed, and then made even.
        float Around(float[] from, int i, bool most)
        {
            float sum = 0f;
            int found = 0;
            for (int z = -1; z <= 1; z++)
                for (int x = -1; x <= 1; x++)
                    if (i % Cells + x is >= 0 and < Cells && i / Cells + z is >= 0 and < Cells && from[i + z * Cells + x] is > 0f and var high)
                        (sum, found) = (most ? MathF.Max(sum, high) : sum + high, found + 1);
            return found == 0 ? 0f : most ? sum : sum / found;
        }
        var closed = tops.Select((_, i) => Around(tops, i, true)).ToArray();
        return Crowns[mesh] = [.. closed.Select((high, i) => high < 2f ? 0f : MathF.Min(high, Around(closed, i, false)))];
    }

    /// <summary>The leaves above a place on the land, as they are drawn, or null.</summary>
    private float? Leaves(NVector3 at)
    {
        if (session.Terrain is not { } land)
            return null;
        float? best = null;
        foreach (var (_, tree) in land.Flora.StandingNear(at.X, at.Z, Cell * Cells / 2f * Prop.LargestTree))
        {
            if (tree.Kind is not (PropKind.Broadleaf or PropKind.Pine or PropKind.DeadTree))
                continue;
            var off = (new Vector3(at.X - tree.Position.X, 0f, at.Z - tree.Position.Z) / tree.Scale).Rotated(Vector3.Up, -tree.Yaw);
            int x = Mathf.FloorToInt(off.X / Cell) + Cells / 2, z = Mathf.FloorToInt(off.Z / Cell) + Cells / 2;
            if (x is < 0 or >= Cells || z is < 0 or >= Cells)
                continue;
            float high = CrownOf(PropField.WholeOf(land.Land, tree))[z * Cells + x] * tree.Scale;
            // They sink in a little, as leaves give way.
            if (high > 2f && tree.Position.Y + high - 0.22f is var top && (best == null || top > best))
                best = top;
        }
        return best;
    }

    private void Drop(int i)
    {
        _all[i].QueueFree();
        _all.RemoveAt(i);
    }

    /// <summary>Finds the highest thing there: the ground, a roof, or the leaves of a tree.</summary>
    private Roost? Ground(ushort frame, Vector3 local)
    {
        if (!session.Frames.Has(frame))
            return null;
        Placed under = session.Frames.At(frame, _tick);
        var at = under.ToWorld(local.ToShared());
        (_down.From, _down.To) = (new Vector3(at.X, at.Y + 45f, at.Z), new Vector3(at.X, at.Y - 130f, at.Z));
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(_down);
        float top = float.NegativeInfinity;
        bool perch = false, steep = false;
        if (hit.Count > 0)
        {
            top = hit["position"].AsVector3().Y;
            steep = hit["normal"].AsVector3().Y < 0.72f;
        }
        var land = session.Terrain;
        if (frame == 0 && land != null && land.Land.IsLand((int)MathF.Floor(at.X), (int)MathF.Floor(at.Z)))
        {
            // Far away there is nothing yet that a ray could hit.
            float ground = land.StandingHeightAt(at.X, at.Z);
            perch = top > ground + 1.2f;
            top = MathF.Max(top, ground);
        }
        if (float.IsNegativeInfinity(top))
            return null;
        var here = new NVector3(at.X, top, at.Z);
        if (frame == 0 && Leaves(here) is { } leaves && leaves > top)
            (top, perch, steep) = (leaves, true, false);
        else if (frame != 0 && _crown(here) != null)
            // Trees on islands have shapes of their own. Nobody sits in or below them.
            steep = true;
        bool wet = steep || frame == 0 && land?.Land.WaterAt(at.X, at.Z, out _) is { } water && float.IsFinite(water) && water > top - 0.05f;
        return new Roost(under.ToLocal(new NVector3(at.X, top, at.Z)).ToGodot(), perch, wet);
    }

    private FlockView Add(BirdKind kind, int count, Vector3 world, Vector3 way, Flock.Aim aim, ushort frame)
    {
        Placed under = session.Frames.At(frame, _tick);
        var island = session.Frames.Get(frame);
        var flock = new Flock(kind, count, under.ToLocal(world.ToShared()).ToGodot(), under.In(way.ToShared()).ToGodot(), aim, (int)GD.Randi())
        {
            Ground = at => Ground(frame, at),
            // On an island they stay over it. On the land they wander.
            Home = island != null ? (Vector3.Zero, island.Radius * 0.75f) : FrameTable.IsShip(frame) ? (Vector3.Zero, 28f) : null,
        };
        var view = new FlockView(flock) { Frame = frame };
        flock.Rose += (at, frightened) =>
        {
            if (session.Frames.Has(frame))
                Sounds.At("wings", session.Frames.At(frame, _tick).ToWorld(at.ToShared()).ToGodot(), frightened ? -4f : -10f, kind.Size < 0.4f ? 1.7f : 1.25f);
        };
        AddChild(view);
        _all.Add(view);
        return view;
    }

    private static BirdKind Pick((BirdKind Kind, int Share)[] from)
    {
        int left = (int)(GD.Randi() % (uint)from.Sum(f => f.Share));
        foreach (var (kind, share) in from)
            if ((left -= share) < 0)
                return kind;
        return from[0].Kind;
    }

    private static int Many(BirdKind kind) => GD.RandRange(kind.Few, kind.Many);

    /// <summary>Lets new ones come from far away, mostly from where the player is going.</summary>
    private void Come(Vector3 self, ushort on, Biome region, bool fair)
    {
        if (!fair)
            return;
        bool ship = FrameTable.IsShip(on);
        // Whoever flies past an island sees the birds that live there.
        ushort home = on;
        if (on == 0 && region == Biome.Void)
            home = session.Frames.All.Where(f => NVector3.Distance(f.PositionAt(_tick), self.ToShared()) < f.Radius + 130f).MinBy(f => NVector3.Distance(f.PositionAt(_tick), self.ToShared()))?.Id ?? 0;
        else if (on != 0)
            region = Biome.Void;
        if ((_untilWedge -= _pace.Length() > 6f ? 0f : (float)GetProcessDeltaTime()) <= 0f)
        {
            _untilWedge = 50f + 90f * GD.Randf();
            // They pass by to one side, high up.
            float turn = GD.Randf() * MathF.Tau;
            Vector3 way = new(MathF.Cos(turn), 0f, MathF.Sin(turn)), aside = new(-way.Z, 0f, way.X);
            float up = MathF.Max(self.Y, session.Terrain is { } land && on == 0 && region != Biome.Void ? land.StandingHeightAt(self.X, self.Z) : self.Y) + 45f + 30f * GD.Randf();
            var from = self - way * 330f + aside * (GD.Randf() * 2f - 1f) * 110f;
            Add(BirdKind.Goose, Many(BirdKind.Goose), new Vector3(from.X, up, from.Z), way, Flock.Aim.Passes, 0);
        }
        int low = _all.Count(v => !v.Flock.Kind.Wedge && v.Flock.Aims is not (Flock.Aim.Leaves or Flock.Aim.Circles));
        if (low >= (ship ? 1 : Usual(region)) || _all.Count >= Most || (_untilNext -= (float)GetProcessDeltaTime()) > 0f && _began)
            return;
        // At first they are there already.
        bool early = !_began || _clock < 3f;
        _untilNext = early ? 0.2f : 2f + 6f * GD.Randf();
        var kind = ship || region == Biome.Void && home == 0 ? BirdKind.Gull : Pick(Living(region));
        if (_all.Any(v => v.Flock.Kind == kind) && GD.Randf() < 0.6f)
            kind = Pick(Living(region));
        // One flock of these is enough.
        if (kind == BirdKind.Starling && _all.Any(v => v.Flock.Kind == kind))
            kind = BirdKind.Sparrow;
        float angle = GD.Randf() * MathF.Tau;
        Vector3 goes = _pace with { Y = 0f }, side = new(MathF.Cos(angle), 0f, MathF.Sin(angle));
        if (goes.Length() > 3f)
            side = (goes.Normalized() + side * 0.7f).Normalized();
        float far = early ? 35f + 60f * GD.Randf() : 110f + 45f * GD.Randf();
        var at = self + side * far + Vector3.Up * (kind.High + 8f);
        if (session.Frames.Get(home) is { } island)
        {
            // From beyond its edge, or somewhere over it
            var middle = island.PositionAt(_tick).ToGodot();
            at = middle + side * island.Radius * (early ? 0.5f : 1.3f) + Vector3.Up * (kind.High + 12f);
            if (Ground(home, at - middle) is { } top)
                at.Y = MathF.Max(at.Y, middle.Y + top.At.Y + kind.High);
        }
        else if (Ground(0, at) is { } ground)
            at.Y = ground.At.Y + kind.High * (early ? 1f : 1.4f);
        if (at.DistanceTo(self) > Gone * 0.9f)
            return;
        var view = Add(kind, Many(kind), at, (self - at) with { Y = 0f }, Flock.Aim.Roams, home);
        if (early && GD.Randf() < 0.5f && kind.Lands && Place(view.Flock, home, self, least: 16f) is { } spot)
            view.Flock.Settle(spot);
    }

    /// <summary>A place where a flock could come down, best where the player sees it. Measured from the island.</summary>
    private Vector3? Place(Flock flock, ushort frame, Vector3 self, float least)
    {
        if (!session.Frames.Has(frame) || FrameTable.IsShip(frame))
            return null;
        Placed under = session.Frames.At(frame, _tick);
        var ahead = GetViewport().GetCamera3D() is { } eye ? (-eye.GlobalBasis.Z) with { Y = 0f } : Vector3.Forward;
        ahead = ahead.LengthSquared() > 0.01f ? ahead.Normalized() : Vector3.Forward;
        // High grass hides them, so they would rather sit in a tree, on a roof or on a road.
        var land = frame == 0 ? session.Terrain : null;
        var trees = land?.Flora.StandingNear(self.X, self.Z, 62f).Where(t => t.Prop.Kind is PropKind.Broadleaf or PropKind.Pine or PropKind.DeadTree).Select(t => t.Prop.Position.ToGodot())
            .Where(t => t.DistanceTo(self) > least && ahead.Dot((t - self).Normalized()) > 0.2f).ToList() ?? [];
        bool likesTrees = trees.Count > 0 && GD.Randf() < (flock.Kind == BirdKind.Egret ? 0.2f : 0.55f);
        for (int tries = 0; tries < 26; tries++)
        {
            float turn = (GD.Randf() - 0.5f) * (tries < 20 ? 1.8f : 6f), far = least + 32f * GD.Randf();
            var there = self + ahead.Rotated(Vector3.Up, turn) * far;
            if (likesTrees && tries < 4)
                there = trees[(int)(GD.Randi() % (uint)trees.Count)];
            else if (land != null && tries < 20 && !land.Land.IsRoad(Mathf.RoundToInt(there.X), Mathf.RoundToInt(there.Z)))
                continue;
            if (Ground(frame, under.ToLocal(there.ToShared()).ToGodot()) is not { Wet: false } spot)
                continue;
            var world = under.ToWorld(spot.At.ToShared()).ToGodot();
            // Each flock has a tree or a stretch of road to itself.
            if (_all.Any(v => v.Flock != flock && v.Frame == frame && v.Flock.Spot is { } taken && taken.DistanceTo(spot.At) < 11f))
                continue;
            if (_seen.All(s => s.At.DistanceTo(world) > s.Reach + 6f) && world.DistanceTo(self) < 80f)
                return spot.At;
        }
        return null;
    }

    private void Alight(Flock flock, ushort frame, Vector3 self)
    {
        if (Place(flock, frame, self, least: 14f) is not { } spot || !flock.Land(spot))
            flock.Wait();
    }

    /// <summary>Crows find what is dead. They circle over it first, and then come down to eat.</summary>
    private void Carrion(IEnumerable<(Vector3 At, float Age)> dead, bool fair, Vector3 self)
    {
        var lies = dead.Where(d => d.Age > 3f && d.At.DistanceTo(self) < 130f).ToList();
        foreach (var view in _all)
        {
            if (view.Flock.Aims != Flock.Aim.Circles || view.Meal is not { } meal || !session.Frames.Has(view.Frame))
                continue;
            var at = session.Frames.At(view.Frame, _tick).ToWorld(meal.ToShared()).ToGodot();
            int still = lies.FindIndex(d => d.At.DistanceTo(at) < 4f);
            if (still < 0)
                view.Flock.Circle(null);
            else
                lies.RemoveAt(still);
        }
        if (!fair || lies.Count == 0 || _all.Count >= Most + 2 || _all.Count(v => v.Flock.Aims == Flock.Aim.Circles) >= 2)
            return;
        var over = lies.MinBy(d => d.At.DistanceSquaredTo(self)).At;
        float turn = GD.Randf() * MathF.Tau;
        ushort frame = session.Frames.IslandFor(over.ToShared(), 0, _tick);
        var from = over + new Vector3(MathF.Cos(turn) * 75f, 26f, MathF.Sin(turn) * 75f);
        var crows = Add(BirdKind.Crow, GD.RandRange(6, 9), from, over - from, Flock.Aim.Roams, frame);
        crows.Meal = session.Frames.At(frame, _tick).ToLocal(over.ToShared()).ToGodot();
        crows.Flock.Circle(crows.Meal);
        crows.UntilCall = 2f;
    }
}
