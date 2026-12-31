using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Makes islands with rocks solid just as in the game, and compares that with what is drawn: whoever comes up to a rock from outside touches it where they see
/// it. Then someone walks to the chests that such rocks hide. Prints what is wrong.
/// </summary>
public partial class RockCheck(string only) : Node3D
{
    private const int Each = 5;
    /// <summary>What is this much off can be seen.</summary>
    private const float Slack = 0.05f;
    private int _frame;

    public override void _PhysicsProcess(double delta)
    {
        // The engine has to be ready for asking first.
        if (++_frame < 3)
            return;
        SetPhysicsProcess(false);
        int problems = 0;
        void Problem(string what)
        {
            problems++;
            GD.Print($"PROBLEM: {what}");
        }
        foreach (var form in new[] { Landform.Arch, Landform.Cave, Landform.Pillars, Landform.Islets, Landform.Hanging, Landform.Spores })
        {
            if (only != "" && !form.ToString().Equals(only, StringComparison.OrdinalIgnoreCase))
                continue;
            int found = 0, asked = 0, off = 0, reached = 0, ways = 0;
            for (uint seed = 1; seed < 3000 && found < Each; seed++)
            {
                float radius = 60f + seed % 30 + IslandShape.Themed;
                if (IslandShape.ThemeOf(seed, radius) != Shared.World.Towns.IslandTheme.Wild || IslandShape.Of(seed, radius) is not { Relic: { Crags.Count: > 0 } relic } shape || shape.Landform != form)
                    continue;
                found++;
                var collision = new GodotCollision(GetWorld3D().Space);
                var frames = new FrameTable();
                // Far below the ground of others, and nothing but this island
                frames.Set(new MovingFrame(1, default, default, 0, radius, shape.Depth * 1.3f, shape.Highest + 60f, seed));
                collision.PlaceFrames(frames, 0);
                foreach (var crag in relic.Crags)
                    for (int i = 0; i < crag.Corners.Length; i += 3)
                    {
                        NVector3 a = crag.Points[crag.Corners[i]], b = crag.Points[crag.Corners[i + 1]], c = crag.Points[crag.Corners[i + 2]], middle = (a + b + c) / 3f, facing = NVector3.Cross(a - c, a - b);
                        // What is below the ground or inside of another rock can't be seen.
                        if (facing.Length() < 0.02f || middle.Y < shape.GroundAt(middle.X, middle.Z) + 0.1f)
                            continue;
                        facing = NVector3.Normalize(facing);
                        asked++;
                        if (!collision.FarRay(middle + facing * 0.3f, middle - facing * 0.3f, out var at) || NVector3.Dot(at - middle, facing) < -Slack)
                            off++;
                    }
                foreach (var way in Ways(shape))
                {
                    ways++;
                    if (Walks(way, collision, frames) is { } stuck)
                        GD.Print($"[rocks]   {form} {seed} of {radius:0.##} m: stuck at {stuck} on the way to {way[^1]}");
                    else
                        reached++;
                }
                collision.Free();
            }
            GD.Print(FormattableString.Invariant($"[rocks] {form}: {found} islands, {100f * off / Math.Max(1, asked):0.0}% of {asked} places are not solid where they are drawn, {reached} of {ways} ways can be walked"));
            // The cap of another mushroom may hang low over one of the roots.
            if (ways - reached > (form == Landform.Spores ? 1 : 0))
                Problem($"{form}: only {reached} of {ways} ways can be walked");
            // Edges between triangles let a thin line through now and then.
            if (found < Each || off > asked * 0.01f)
                Problem($"{form}: {off} of {asked} places are off, on {found} islands");
        }
        GD.Print($"[rocks] RESULT problems={problems}");
        GetTree().Quit(problems == 0 ? 0 : 1);
    }

    /// <summary>The ways that the rocks of an island are there for, each as places to go to one after the other.</summary>
    private static IEnumerable<List<NVector3>> Ways(IslandShape shape)
    {
        NVector3 On(NVector2 at) => new(at.X, shape.GroundAt(at.X, at.Y), at.Y);
        var relic = shape.Relic!;
        switch (shape.Landform)
        {
            case Landform.Cave when relic.Plots.Count == 1:
                var way = new NVector2(MathF.Sin(relic.Plots[0].Yaw), MathF.Cos(relic.Plots[0].Yaw));
                if (shape.Chests.Where(c => NVector2.Distance(new(c.At.X, c.At.Z), relic.Plots[0].At) < 6f).Select(c => c.At).ToList() is [var hides, ..])
                    yield return [On(relic.Plots[0].At + way * 11f), On(relic.Plots[0].At + way * 5f), hides];
                break;
            case Landform.Arch:
                NVector2 left = relic.Plots[0].At, right = relic.Plots[1].At, ahead = NVector2.Normalize(new(right.Y - left.Y, left.X - right.X));
                yield return [On((left + right) / 2f + ahead * 5f), On((left + right) / 2f), On((left + right) / 2f - ahead * 5f)];
                break;
            case Landform.Hanging:
                var tops = relic.Crags.Select(c => c.Points[0]).ToList();
                int last = tops.FindIndex(t => NVector3.Distance(t, relic.Chests[0].At) < 0.5f);
                NVector2 start = relic.Plots[0].At;
                yield return [On(start - NVector2.Normalize(start) * 1.5f), On(start), .. tops.Take(last + 1)];
                break;
            case Landform.Islets:
                foreach (var plot in relic.Plots)
                    if (relic.Crags.Select(c => c.Points[0]).MinBy(t => MathF.Abs(MathF.Atan2(t.X * plot.At.Y - t.Z * plot.At.X, t.X * plot.At.X + t.Z * plot.At.Y))) is var top)
                        yield return [On(plot.At - NVector2.Normalize(plot.At) * 1.5f), On(plot.At), top];
                break;
            case Landform.Spores when relic.Crags.ToList().FindIndex(c => c.Skin == CragSkin.Mushroom) is >= 0 and var first && relic.Crags.Count > first + 1:
                // The root around the first mushroom, along its top
                var root = relic.Crags[first + 1].Points.Where((_, i) => i % 12 == 3).ToList();
                yield return [.. root.SkipWhile(p => p.Y < shape.GroundAt(p.X, p.Z) + 0.1f).Where((_, i) => i % 3 == 0)];
                break;
        }
    }

    /// <summary>Where someone gets stuck who walks along a way, or null if they get to its end. A jump now and then is fine.</summary>
    private static NVector3? Walks(List<NVector3> way, GodotCollision collision, FrameTable frames)
    {
        var s = new MoveState { Frame = 1, Position = way[0] + new NVector3(0f, 0.3f, 0f), Stamina = Locomotion.MaxStamina };
        uint sequence = 0;
        int still = 0;
        for (int next = 1; next < way.Count; next++)
        {
            // Something may stand at the end, or in the middle of a rock.
            float close = next == way.Count - 1 ? 1.8f : 0.7f;
            for (int t = 0; ; t++)
            {
                var to = way[next] - s.Position;
                if (new NVector2(to.X, to.Z).Length() < close && MathF.Abs(to.Y) < 1.2f)
                    break;
                if (t > 30 * SimConfig.TickRate || s.Position.Y < way.Min(p => p.Y) - 5f)
                    return s.Position;
                var was = s.Position;
                Locomotion.Step(ref s, PlayerInput.Create(++sequence, 0f, 1f, MathF.Atan2(-to.X, -to.Z), still > 10 ? Buttons.Jump : Buttons.None), collision, frames, 0);
                still = NVector3.Distance(was, s.Position) < 0.02f ? still + 1 : Math.Max(0, still - 1);
            }
        }
        return null;
    }
}
