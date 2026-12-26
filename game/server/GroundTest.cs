using System;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Server;

/// <summary>
/// Lets many simulated people glide, fall, run and climb around on many cloud islands, and counts whoever gets through the ground from
/// above. Nobody ever may.
/// </summary>
public static class GroundTest
{
    public static bool Run(GodotCollision collision, int islands, int each)
    {
        var random = new Random(5);
        int through = 0, landed = 0, steps = 0, under = 0;
        for (int n = 1; n <= islands; n++)
        {
            float radius = 55 + n % 31;
            uint seed = (uint)n * 977;
            var shape = IslandShape.Of(seed, radius);
            var frames = new FrameTable();
            frames.Set(new MovingFrame((ushort)n, new NVector3(500, 0, 0), new NVector3(0.5f, 0, 0.5f), 0, radius, shape.Depth * 1.3f, shape.Highest + 30f, seed, default, 0f));
            for (int i = 0; i < each; i++)
            {
                NVector2 Spot(float part) => (random.NextSingle() * MathF.Tau, MathF.Sqrt(random.NextSingle()) * part * radius) is var (a, r) ? new(MathF.Cos(a) * r, MathF.Sin(a) * r) : default;
                var from = Spot(1.1f);
                var goal = Spot(0.95f);
                float height = shape.GroundAt(from.X, from.Y);
                bool glides = i % 4 != 3;
                var s = new MoveState { Frame = (ushort)n, Position = new NVector3(from.X, (float.IsNaN(height) ? 0f : height) + 2f + random.NextSingle() * 15f, from.Y), Glider = 60 };
                s.Set(MoveFlags.Gliding, glides);
                for (uint t = 1; t < 900; t++)
                {
                    if (t % 200 == 0)
                        goal = Spot(0.95f);
                    var before = s;
                    collision.PlaceFrames(frames, t);
                    var way = goal - new NVector2(s.Position.X, s.Position.Z);
                    float yaw = MathF.Atan2(-way.X, -way.Y);
                    var buttons = random.Next(40) == 0 ? Buttons.Jump : random.Next(3) == 0 ? Buttons.Sprint : Buttons.None;
                    Locomotion.Step(ref s, new PlayerInput(t, 0, 127, (ushort)(int)MathF.Round(yaw / PlayerInput.YawToRadians), buttons), collision, frames, t);
                    steps++;
                    if (s.Frame != n)
                        break;
                    landed += s.Grounded && !before.Grounded ? 1 : 0;
                    float was = shape.GroundAt(before.Position.X, before.Position.Z), now = shape.GroundAt(s.Position.X, s.Position.Z);
                    if (float.IsNaN(was) || float.IsNaN(now))
                        continue;
                    if (before.Position.Y > was - 0.4f && s.Position.Y < now - 1f)
                    {
                        through++;
                        GD.Print($"[ground] THROUGH on {shape.Name} ({seed}, {radius}): {before.Position} {before.Flags} {before.Velocity} ground {was:0.00} -> {s.Position} {s.Flags} ground {now:0.00}");
                        break;
                    }
                    if (s.Position.Y < now - 1f)
                    {
                        under++;
                        break;
                    }
                }
            }
        }
        GD.Print($"[ground] RESULT through={through} landed={landed} came-in-below-the-rim={under} steps={steps} islands={islands}");
        return through == 0;
    }
}
