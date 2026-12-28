using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Draws the bolts of ballistas that stick in ships, with their points inside, and the ropes on them: behind one in the air, tight between two ships,
/// and hanging down from one whose rope was cut. Everything here is only for the eye, and follows how ships rock.
/// </summary>
/// <param name="person">How a player is drawn, or null if they aren't.</param>
/// <param name="looks">Makes someone of a crew.</param>
public partial class TetherField(ClientSession session, ArrowField arrows, Rocking rocking, ChargeField effects, Func<uint, CharacterView?> person, Func<CreatureKind, CharacterView> looks) : Node3D
{
    private const int Parts = 18;
    /// <summary>How much rope is left on a bolt, and how long the other end takes to be pulled in.</summary>
    private const float Left = 4.5f, ReelsIn = 1.1f;
    private const float Thick = 0.05f;
    /// <summary>A little less than it takes someone of a crew to climb up a rope.</summary>
    private const float ClimbsUp = 11.8f;

    private static readonly CylinderMesh Link = new() { TopRadius = Thick, BottomRadius = Thick, Height = 1f, RadialSegments = 6, Rings = 1, Material = Arts.Stuff("bark-palm", new Color(1.3f, 1.12f, 0.82f), 0.2f) };

    /// <summary>A line of links from one place to the next.</summary>
    private sealed class Line
    {
        public readonly MultiMeshInstance3D Node = new()
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Link, InstanceCount = Parts },
            // It moves about too much to work out a box for it all the time.
            CustomAabb = new Aabb(Vector3.One * -5000f, Vector3.One * 10000f),
        };

        public void Lay(Func<int, Vector3> at)
        {
            Vector3 a = at(0);
            for (int i = 0; i < Parts; i++)
            {
                Vector3 b = at(i + 1), way = b - a, up = way.LengthSquared() < 1e-6f ? Vector3.Up : way.Normalized();
                Vector3 side = up.Cross(Mathf.Abs(up.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
                Node.Multimesh.SetInstanceTransform(i, new Transform3D(new Basis(side, up * (way.Length() + Thick), side.Cross(up)), (a + b) / 2f));
                a = b;
            }
        }
    }

    private sealed class Tether
    {
        public ShipRope Rope;
        /// <summary>The bolt before it hit anything, which may still be seen in the air.</summary>
        public uint Arrow;
        public readonly Line Line = new();
        public Node3D? Bolt;
        /// <summary>One of a crew who is pulled over.</summary>
        public CharacterView? Caught;
        public Vector3 Last;
        public bool Landed;
        /// <summary>For how long it has held, for its trembling.</summary>
        public float Held;
        /// <summary>What hangs from a bolt, as seen from the deck of its ship.</summary>
        public Vector3[]? Hangs, Before;
        public float Floor = float.MinValue;
        public Vector3 Speed;
    }

    /// <summary>The end of a cut rope that goes back to its ballista.</summary>
    private sealed class Stub
    {
        public readonly Line Line = new();
        public required Vector3[] At, Before;
        public required ushort Ship;
        public required Vector3 From;
        public float Age;
    }

    private readonly Dictionary<uint, Tether> _all = [];
    private readonly List<Stub> _stubs = [];

    private static readonly Lazy<AudioStreamWav> Thunk = new(MakeThunk), Creak = new(MakeCreak), Snap = new(MakeSnap);

    public TetherField() : this(null!, null!, null!, null!, null!, null!) { }

    /// <summary>For checks: how many hold two ships together as it is seen, how many hang loose, and how many bolts stick in something.</summary>
    public (int Tight, int Loose, int Bolts) Shown => (_all.Values.Count(t => t.Landed && t.Rope.Holds), _all.Values.Count(t => t.Landed && !t.Rope.Holds), _all.Values.Count(t => t.Bolt != null));

    public override void _Ready() => session.RopeChanged += Change;
    public override void _ExitTree() => session.RopeChanged -= Change;

    private void Change(ShipRope before, ShipRope now)
    {
        if (now.Holds || before.Holds || !_all.TryGetValue(now.Id, out var its))
            return;
        // One that flew has missed.
        if (now.Gone && its.Arrow != 0)
            Remove(now.Id);
    }

    private void Remove(uint id)
    {
        if (!_all.Remove(id, out var its))
            return;
        its.Line.Node.QueueFree();
        its.Bolt?.QueueFree();
        its.Caught?.QueueFree();
    }

    private Placed? On(ushort ship, double tick) => session.Frames.Ship(ship)?.PlacedAt(tick, session.Frames);

    /// <summary>Where something on a ship is seen.</summary>
    private Vector3 Seen(in Placed on, ushort ship, NVector3 local) => rocking.Of(ship) * on.ToWorld(local).ToGodot();

    /// <summary>The front of a ballista, where its rope comes out.</summary>
    private Vector3? FrontOf(uint ballista, ushort ship, double tick, Vector3 towards)
    {
        if (On(ship, tick) is not { } on || session.Frames.Ship(ship)!.Hull is not { } hull || hull.Find(ballista)?.Piece is not { } piece || hull.Buildings.Values.FirstOrDefault() is not { } home)
            return null;
        Vector3 middle = Seen(on, ship, ShipCannon.Middle(home, piece));
        return middle + (towards - middle).LimitLength(1f) * 0.6f;
    }

    /// <summary>Call this once it is known how ships rock, and right before all of it is drawn.</summary>
    /// <param name="tick">The moment that ships are drawn at.</param>
    public void Draw(double tick, float passed)
    {
        passed = Mathf.Min(passed, 0.05f);
        foreach (uint gone in _all.Keys.Where(id => !session.Ropes.Any(r => r.Id == id)).ToList())
        {
            if (_all[gone] is { Landed: true, Rope.Holds: true } old)
                Recoil(old, tick);
            else if (_all[gone] is { Landed: true, Rope: { Who: not 0 } or { Catch: not 0 } } let)
            {
                effects.Play(Snap.Value, let.Last, 25f, 160f);
                // Whoever has climbed up is on the ship by now.
                if (let is { Caught: { } caught, Held: < ClimbsUp })
                {
                    _fallers.Add((caught, default, 0f));
                    let.Caught = null;
                }
            }
            Remove(gone);
        }
        foreach (var rope in session.Ropes)
        {
            if (!_all.TryGetValue(rope.Id, out var its))
            {
                _all[rope.Id] = its = new Tether { Rope = rope };
                AddChild(its.Line.Node);
            }
            if (rope.Arrow != 0)
                its.Arrow = rope.Arrow;
            bool cut = its.Rope.Holds && !rope.Holds;
            if (cut && its.Landed)
                Recoil(its, tick);
            its.Rope = rope;
            if (rope.Arrow != 0 || !its.Landed && its.Arrow != 0 && arrows.TailOf(its.Arrow) != null)
                Fly(its, tick);
            else if (rope.Who != 0 || rope.Catch != 0)
                Drag(its, tick, passed);
            else
                Stick(its, tick, passed);
        }
        Fall(passed);
        for (int i = _stubs.Count - 1; i >= 0; i--)
            if (!Reel(_stubs[i], tick, passed))
            {
                _stubs[i].Line.Node.QueueFree();
                _stubs.RemoveAt(i);
            }
    }

    /// <summary>It runs out behind a bolt, in loops.</summary>
    private void Fly(Tether its, double tick)
    {
        var tail = arrows.TailOf(its.Arrow);
        var from = tail is { } towards ? FrontOf(its.Rope.Ballista, its.Rope.From, tick, towards) : null;
        its.Line.Node.Visible = tail != null && from != null;
        if (tail is not { } end || from is not { } begin)
            return;
        Vector3 way = end - begin, side = way.Cross(Vector3.Up).Normalized();
        float far = way.Length();
        its.Line.Lay(i =>
        {
            float share = i / (float)Parts, loose = share * (1f - share) * 4f;
            float turn = share * far * 0.7f - far * 0.5f;
            return begin + way * share + (side * Mathf.Sin(turn) + Vector3.Up * Mathf.Cos(turn * 1.3f)) * loose * Mathf.Min(0.35f, far * 0.02f) - Vector3.Up * loose * far * 0.03f;
        });
    }

    /// <summary>How far above their feet people are run through.</summary>
    private const float Middle = 1.05f;
    /// <summary>The same while they are dragged, and lie flat.</summary>
    private const float Flat = 0.3f;
    /// <summary>From 0 while they are dragged through the air to 1 once they hang there upright.</summary>
    private static float Upright(Vector3 chest, Vector3 over) => Mathf.Clamp(1f - (chest.DistanceTo(over) - ShipRope.Hangs) / 4f, 0f, 1f);
    private static float ChestOver(float upright) => upright < 0.6f ? Flat : Middle;

    /// <summary>Where the chest of someone is seen who hangs on a rope.</summary>
    private Vector3? ChestOf(in ShipRope rope, double tick) => Hanging(rope, tick)?.Chest;

    /// <summary>The same, and what the rope runs over beside the ship.</summary>
    private (Vector3 Chest, Vector3 Over)? Hanging(in ShipRope rope, double tick)
    {
        if (On(rope.From, tick) is not { } on || session.Data.Ballista is not { } rules || session.Frames.Ship(rope.From)!.Hull is not { } hull || hull.Find(rope.Ballista)?.Piece is not { } gun || hull.Buildings.Values.FirstOrDefault() is not { } home)
            return null;
        var goal = ShipRope.Goal(home, gun);
        Vector3 over = Seen(on, rope.From, goal);
        if (rope.Who != 0)
            return person(rope.Who) is { Visible: true } view ? (view.Position + new Vector3(0f, ChestOver(Upright(view.Position + new Vector3(0f, Middle, 0f), over)), 0f), over) : null;
        // The server is a moment ahead of when ships are seen, but this has no hurry.
        float swings = MathF.Sin((float)(tick / 30.0) * 1.9f) * 0.25f * Mathf.Min(1f, its(rope));
        return (Seen(on, rope.From, rope.CaughtAt(goal, tick, rules.Drag, 0f)) + new Vector3(swings, 0f, swings * 0.6f), over);
        float its(in ShipRope r) => _all.TryGetValue(r.Id, out var known) ? known.Held : 0f;
    }

    /// <summary>Both ends of a rope in the world, whatever is on it, or null if it can't be seen.</summary>
    public (NVector3 From, NVector3 To)? Ends(ShipRope rope, double tick) => rope.Holds ? rope.Ends(session.Frames, tick)
        : rope.Arrow == 0 && ChestOf(rope, tick) is { } chest && FrontOf(rope.Ballista, rope.From, tick, chest) is { } front ? (front.ToShared(), chest.ToShared()) : null;

    /// <summary>Someone is dragged through the air, with the bolt through them.</summary>
    private void Drag(Tether its, double tick, float passed)
    {
        var rope = its.Rope;
        var hangs = Hanging(rope, tick);
        var from = hangs is { } seen ? FrontOf(rope.Ballista, rope.From, tick, seen.Over) : null;
        its.Line.Node.Visible = from != null;
        if (from is not { } begin || hangs is not var (chest, over))
        {
            its.Bolt?.Hide();
            return;
        }
        // Dragged along the rope, and upright once they hang from it, with the bolt still across them
        float down = Upright(chest, over);
        Vector3 along = chest - over, aside = (over - begin) with { Y = 0f };
        Vector3 way = along.Normalized().Lerp((aside.Normalized() + Vector3.Down * 0.25f).Normalized(), down).Normalized();
        its.Last = chest;
        if (its.Bolt == null)
        {
            AddChild(its.Bolt = Harpoons.Bolt());
            if (rope.Catch != 0)
                AddChild(its.Caught = looks((CreatureKind)(rope.Catch - 1)));
            effects.Play(Thunk.Value, chest, 25f, 160f);
            effects.Burst(chest, 14, 0.7, 1f, 4f, -9f, ChargeField.Smoke(0.12f));
            rocking.Hit(rope.From, -way, Rocking.Hard * 0.35f);
        }
        (its.Landed, its.Held) = (true, its.Held + passed);
        its.Bolt.Show();
        var turned = Basis.LookingAt(way, Mathf.Abs(way.Y) > 0.99f ? Vector3.Right : Vector3.Up);
        its.Bolt.Transform = new Transform3D(turned, chest + way * 0.6f);
        if (its.Caught is { } caught)
        {
            // Bent over the rope, feet behind
            caught.Pose(Mathf.Atan2(way.X, way.Z), down < 0.6f ? MoveFlags.Down : MoveFlags.None, swings: false);
            caught.Position = chest - new Vector3(0f, ChestOver(down), 0f);
        }
        // Out over the side, and from there to them
        Vector3 tail = chest + way * (0.6f - ShipRope.Bolt), side = way.Cross(Vector3.Up).Normalized();
        const int first = 4;
        its.Line.Lay(i =>
        {
            if (i <= first)
                return begin.Lerp(over, i / (float)first);
            float share = (i - first) / (float)(Parts - first), middle = Mathf.Sin(share * Mathf.Pi);
            return over.Lerp(tail, share) + side * Mathf.Sin(its.Held * 40f) * 0.07f * middle * (1f - down);
        });
    }

    /// <summary>Those of a crew whose rope was cut.</summary>
    private readonly List<(CharacterView View, Vector3 Speed, float Age)> _fallers = [];

    private void Fall(float passed)
    {
        for (int i = _fallers.Count - 1; i >= 0; i--)
        {
            var (view, speed, age) = _fallers[i];
            speed += Vector3.Down * 16f * passed;
            view.Position += speed * passed;
            view.RotateX(passed * 2.2f);
            _fallers[i] = (view, speed, age + passed);
            if (age < 6f)
                continue;
            view.QueueFree();
            _fallers.RemoveAt(i);
        }
    }

    private void Stick(Tether its, double tick, float passed)
    {
        var rope = its.Rope;
        if (On(rope.To, tick) is not { } on)
        {
            its.Line.Node.Visible = false;
            return;
        }
        Vector3 way = (rocking.Of(rope.To).Basis * on.Out(rope.Way).ToGodot()).Normalized(), tail = Seen(on, rope.To, rope.Tail);
        if (its.Bolt == null)
        {
            AddChild(its.Bolt = Harpoons.Bolt());
            // Not for one that stuck there long before it came near.
            if (its.Arrow != 0)
                Land(its, tail - way * -(ShipRope.Bolt - ShipRope.Through), way);
        }
        its.Landed = true;
        its.Held += passed;
        // It quivers for a moment.
        float quiver = its.Arrow != 0 ? Mathf.Exp(-its.Held * 5f) * Mathf.Sin(its.Held * 75f) * 0.05f : 0f;
        its.Bolt.Transform = new Transform3D(Basis.LookingAt(way, Mathf.Abs(way.Y) > 0.99f ? Vector3.Right : Vector3.Up) * new Basis(Vector3.Right, quiver), Seen(on, rope.To, rope.At) + way * ShipRope.Through);
        its.Line.Node.Visible = true;
        if (!rope.Holds)
        {
            Hang(its, on, tick, passed);
            return;
        }
        if (FrontOf(rope.Ballista, rope.From, tick, tail) is not { } begin)
        {
            its.Line.Node.Visible = false;
            return;
        }
        Vector3 along = tail - begin, side = along.Cross(Vector3.Up).Normalized();
        float far = along.Length(), sag = Mathf.Min(1.2f, 0.12f + far * 0.012f), hum = Mathf.Exp(-its.Held * 1.4f) * Mathf.Min(1f, far * 0.03f);
        its.Line.Lay(i =>
        {
            float share = i / (float)Parts, middle = Mathf.Sin(share * Mathf.Pi);
            return begin + along * share + Vector3.Down * sag * middle + (side * Mathf.Sin(its.Held * 38f) + Vector3.Up * Mathf.Sin(its.Held * 31f + share * 6f)) * middle * hum * 0.4f;
        });
        // Now and then it groans while it pulls.
        if (far > 7f && (int)(its.Held / 3.7f) != (int)((its.Held - passed) / 3.7f))
            effects.Play(Creak.Value, tail, 14f, 90f);
    }

    /// <summary>A bolt goes into a ship.</summary>
    private void Land(Tether its, Vector3 at, Vector3 way)
    {
        effects.Burst(at - way * 0.2f, 26, 0.9, 2.5f, 7f, -9f, Harpoons.Splinter);
        effects.Burst(at, 12, 1.2, 0.5f, 1.8f, 0.3f, ChargeField.Smoke(0.35f));
        effects.Play(Thunk.Value, at, 45f, 320f);
        effects.Play(Creak.Value, at, 25f, 160f);
        rocking.Hit(its.Rope.To, way, Rocking.Hard);
        if (its.Rope.From != 0)
            rocking.Hit(its.Rope.From, -way, Rocking.Hard * 0.6f);
    }

    /// <summary>What is left of a cut rope hangs from its bolt, and swings.</summary>
    private void Hang(Tether its, in Placed on, double tick, float passed)
    {
        NVector3 tail = its.Rope.Tail;
        float part = Left / Parts;
        if (its.Hangs == null)
        {
            its.Hangs = new Vector3[Parts + 1];
            its.Before = new Vector3[Parts + 1];
            for (int i = 0; i <= Parts; i++)
                its.Hangs[i] = its.Before[i] = tail.ToGodot() + Vector3.Down * part * i;
            its.Speed = on.Speed.ToGodot();
        }
        if (its.Floor == float.MinValue)
            its.Floor = FloorBelow(its.Rope.To, tail);
        // As seen from the deck, everything loose is thrown back when a ship gets faster.
        Vector3 change = on.Speed.ToGodot() - its.Speed;
        its.Speed = on.Speed.ToGodot();
        float gust = (float)(tick / 30.0);
        Vector3 push = Vector3.Down * 9.8f + on.In((-change / Mathf.Max(passed, 0.001f)).LimitLength(12f).ToShared()).ToGodot()
            + on.In(new NVector3(Mathf.Sin(gust * 1.1f) + 0.4f * Mathf.Sin(gust * 2.7f), 0f, Mathf.Cos(gust * 0.8f))).ToGodot() * 1.1f - on.In(on.Speed).ToGodot() * 0.25f;
        Swing(its.Hangs, its.Before!, push, passed, part, its.Floor + Thick);
        its.Hangs[0] = tail.ToGodot();
        var placed = on;
        var points = its.Hangs;
        its.Line.Lay(i => Seen(placed, its.Rope.To, points[i].ToShared()));
    }

    /// <summary>One step of a rope whose first point is held.</summary>
    private static void Swing(Vector3[] at, Vector3[] before, Vector3 push, float passed, float part, float floor)
    {
        float keeps = Mathf.Exp(-passed * 1.1f);
        for (int i = 1; i < at.Length; i++)
        {
            Vector3 moved = (at[i] - before[i]).LimitLength(0.6f);
            before[i] = at[i];
            at[i] += moved * keeps + push * passed * passed;
        }
        for (int round = 0; round < 12; round++)
            for (int i = 1; i < at.Length; i++)
            {
                Vector3 way = at[i] - at[i - 1];
                float far = way.Length();
                if (far > part)
                {
                    Vector3 too = way * ((far - part) / far);
                    if (i == 1)
                        at[i] -= too;
                    else
                        (at[i], at[i - 1]) = (at[i] - too / 2f, at[i - 1] + too / 2f);
                }
                if (at[i].Y < floor)
                {
                    at[i].Y = floor;
                    // It lies there.
                    before[i] = before[i].Lerp(at[i], 0.3f);
                }
            }
    }

    /// <summary>The highest thing right below a place on a ship, or nothing for a long way.</summary>
    private float FloorBelow(ushort ship, NVector3 at)
    {
        float best = -1000f;
        foreach (var building in session.Frames.Ship(ship)?.Hull?.Buildings.Values ?? Enumerable.Empty<Building>())
            foreach (var piece in building.Pieces)
                if (piece.Shape is not (PieceShape.Balloon or PieceShape.Stairs))
                    foreach (var box in building.BoxesOf(piece))
                        if (box.Meets(at, at - new NVector3(0f, 30f, 0f)) is { } share && share > 0.001f)
                            best = MathF.Max(best, at.Y - share * 30f);
        return best;
    }

    /// <summary>A rope was cut: what is on the bolt falls down, and the rest is pulled in.</summary>
    private void Recoil(Tether its, double tick)
    {
        if (On(its.Rope.To, tick) is not { } on)
            return;
        Vector3 tail = Seen(on, its.Rope.To, its.Rope.Tail);
        effects.Play(Snap.Value, tail, 25f, 160f);
        if (FrontOf(its.Rope.Ballista, its.Rope.From, tick, tail) is not { } begin || On(its.Rope.From, tick) is not { } from)
            return;
        Vector3 way = tail - begin;
        float far = way.Length(), stays = Mathf.Min(Left, far * 0.5f);
        its.Hangs = new Vector3[Parts + 1];
        its.Before = new Vector3[Parts + 1];
        its.Speed = on.Speed.ToGodot();
        for (int i = 0; i <= Parts; i++)
        {
            Vector3 there = tail - way.Normalized() * stays * i / Parts;
            its.Hangs[i] = on.ToLocal(there.ToShared()).ToGodot();
            // It springs back a little.
            its.Before[i] = its.Hangs[i] - on.In(way.Normalized().ToShared()).ToGodot() * 0.05f * i / Parts;
        }
        var stub = new Stub { Ship = its.Rope.From, From = from.ToLocal(begin.ToShared()).ToGodot(), At = new Vector3[Parts + 1], Before = new Vector3[Parts + 1] };
        for (int i = 0; i <= Parts; i++)
        {
            stub.At[i] = from.ToLocal((begin + way.Normalized() * (far - stays) * i / Parts).ToShared()).ToGodot();
            stub.Before[i] = stub.At[i] + from.In(way.Normalized().ToShared()).ToGodot() * 0.12f * i / Parts;
        }
        AddChild(stub.Line.Node);
        _stubs.Add(stub);
    }

    private bool Reel(Stub stub, double tick, float passed)
    {
        stub.Age += passed;
        if (stub.Age > ReelsIn || On(stub.Ship, tick) is not { } on)
            return false;
        float length = stub.At[0].DistanceTo(stub.At[^1]);
        Swing(stub.At, stub.Before, Vector3.Down * 9.8f, passed, Mathf.Max(0.02f, Mathf.Min(length, 40f) / Parts * (1f - passed * 4f)), -1000f);
        stub.At[0] = stub.From;
        stub.Line.Lay(i => Seen(on, stub.Ship, stub.At[i].ToShared()));
        return true;
    }

    /// <summary>Iron through wood: a hard knock, a crack and a deep boom of the hull.</summary>
    private static AudioStreamWav MakeThunk()
    {
        var random = new Random(8);
        float low = 0f;
        return ChargeField.Sound(1.3f, false, t =>
        {
            float noise = random.NextSingle() * 2f - 1f;
            low += (noise - low) * (0.06f + 0.7f * MathF.Exp(-t * 45f));
            return low * 2.6f * MathF.Exp(-t * 9f) + 1.1f * MathF.Sin(MathF.Tau * (62f - 14f * t) * t) * MathF.Exp(-t * 6f)
                + 0.35f * MathF.Sin(MathF.Tau * 410f * t) * MathF.Exp(-t * 24f) + 0.12f * MathF.Sin(MathF.Tau * 1530f * t) * MathF.Exp(-t * 12f);
        });
    }

    /// <summary>Wood and rope under strain.</summary>
    private static AudioStreamWav MakeCreak()
    {
        float turn = 0f;
        return ChargeField.Sound(1.5f, false, t =>
        {
            // One little jerk after another, faster and slower
            turn += (34f + 26f * MathF.Sin(t * 5f) + 14f * MathF.Sin(t * 13f)) / 22050f;
            float jerk = MathF.Exp(-(turn % 1f) * 9f);
            return 0.5f * jerk * (MathF.Sin(MathF.Tau * 330f * t) + 0.6f * MathF.Sin(MathF.Tau * 507f * t) + 0.4f * MathF.Sin(MathF.Tau * 811f * t)) * MathF.Sin(MathF.PI * Math.Clamp(t / 1.5f, 0f, 1f));
        });
    }

    private static AudioStreamWav MakeSnap()
    {
        var random = new Random(9);
        return ChargeField.Sound(0.7f, false, t =>
        {
            float noise = random.NextSingle() * 2f - 1f;
            return noise * MathF.Exp(-t * 60f) + 0.5f * MathF.Sin(MathF.Tau * (190f - 90f * t) * t) * MathF.Exp(-t * 11f) + noise * 0.12f * MathF.Exp(-t * 7f);
        });
    }
}

/// <summary>What the bolts of ballistas look like.</summary>
public static class Harpoons
{
    public static readonly QuadMesh Splinter = new()
    {
        Size = new Vector2(0.05f, 0.3f), Material = new StandardMaterial3D { AlbedoColor = new Color(0.85f, 0.62f, 0.36f), BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
    };

    private static Mesh? _bolt;

    /// <summary>A long one with barbs. Its point is at the middle of the node and looks ahead, and the rest is behind that.</summary>
    public static Node3D Bolt() => new MeshInstance3D { Mesh = _bolt ??= Make() };

    private static ArrayMesh Make()
    {
        SurfaceTool wood = new(), iron = new(), cord = new();
        foreach (var tool in new[] { wood, iron, cord })
            tool.Begin(Mesh.PrimitiveType.Triangles);
        const float length = ShipRope.Bolt;
        foreach (float turn in new[] { 0f, Mathf.Pi / 4f })
            BuildingField.AddBox(wood, new Vector3(0, 0, 0.42f + (length - 0.42f) / 2f), new Vector3(0.095f, 0.095f, length - 0.42f), new Basis(Vector3.Back, turn));
        // The head: a point of two crossed blades, and four barbs that keep it from coming out
        foreach (float turn in new[] { 0f, Mathf.Pi / 2f })
        {
            var around = new Basis(Vector3.Back, turn);
            foreach (float side in new[] { -1f, 1f })
            {
                BuildingField.AddBox(iron, around * new Vector3(side * 0.055f, 0, 0.17f), new Vector3(0.06f, 0.035f, 0.38f), around * new Basis(Vector3.Up, side * 0.3f));
                BuildingField.AddBox(iron, around * new Vector3(side * 0.13f, 0, 0.42f), new Vector3(0.04f, 0.04f, 0.3f), around * new Basis(Vector3.Up, side * 0.62f));
            }
        }
        BuildingField.AddBox(iron, new Vector3(0, 0, 0.42f), new Vector3(0.14f, 0.14f, 0.16f), Basis.Identity);
        BuildingField.AddBox(iron, new Vector3(0, 0, length - 0.06f), new Vector3(0.15f, 0.15f, 0.1f), Basis.Identity);
        for (int i = 0; i < 4; i++)
            BuildingField.AddBox(cord, new Vector3(0, 0, length - 0.3f + i * 0.055f), new Vector3(0.16f, 0.16f, 0.045f), new Basis(Vector3.Back, i * 0.4f));
        var whole = new ArrayMesh();
        foreach (var tool in new[] { wood, iron, cord })
            Scenery.Look.Commit(tool, whole);
        whole.SurfaceSetMaterial(0, Arts.Stuff("beam", new Color(1.35f, 1.15f, 0.95f)));
        whole.SurfaceSetMaterial(1, Arts.Stuff("iron", new Color(1.2f, 1.2f, 1.25f), 0.4f));
        whole.SurfaceSetMaterial(2, Arts.Stuff("bark-palm", new Color(1.3f, 1.12f, 0.82f), 0.2f));
        return whole;
    }
}
