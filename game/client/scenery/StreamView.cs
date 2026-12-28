using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A river of water or lava on an island, and how it falls off the edge.</summary>
public partial class StreamView : Node3D
{
    private const int Across = 8, Rows = 26;
    private static readonly Color Glowing = new(1f, 0.42f, 0.12f);

    public StreamView() { }

    public StreamView(IslandShape shape)
    {
        var steps = shape.Stream;
        bool lava = shape.Wonders.Stream == StreamKind.Lava;
        Material Made(bool falls) => Look.Material("water", ("picture", Art.Arts.Picture(lava ? "ground-lava" : "water")), ("rides", true), ("molten", lava), ("falling", falls ? 1f : 0f));
        var (points, colors, corners) = (new List<Vector3>(), new List<Color>(), new List<int>());
        NVector2 Way(int i) => NVector2.Normalize(steps[Math.Min(i + 1, steps.Count - 1)].At - steps[Math.Max(i - 1, 0)].At);
        void Row(NVector2 at, NVector2 way, float half, float level)
        {
            for (int k = 0; k <= Across; k++)
            {
                var spot = at + new NVector2(-way.Y, way.X) * ((k * 2f / Across - 1f) * (half + 0.8f));
                float ground = shape.GroundAt(spot.X, spot.Y);
                points.Add(new Vector3(spot.X, level, spot.Y));
                // As on the land: the current in red and green, and the depth in blue
                colors.Add(new Color(way.X * 1.6f / 8f + 0.5f, way.Y * 1.6f / 8f + 0.5f, float.IsNaN(ground) ? 0.12f : Mathf.Clamp((level - ground) / 4f, 0f, 1f)));
            }
            if (points.Count > Across + 1)
                for (int k = 0, now = points.Count - Across - 1, last = now - Across - 1; k < Across; k++)
                    corners.AddRange([last + k, now + k, last + k + 1, last + k + 1, now + k, now + k + 1]);
        }
        // It springs from a round pool.
        for (int i = 3; i > 0; i--)
            Row(steps[0].At - Way(0) * steps[0].Half * i / 3f, Way(0), steps[0].Half * MathF.Sqrt(1f - i * i / 9f) - 0.8f * i / 3f, steps[0].Level);
        for (int i = 0; i < steps.Count; i++)
            Row(steps[i].At, Way(i), steps[i].Half, steps[i].Level);
        AddChild(new MeshInstance3D { Mesh = Look.Mesh(points, Enumerable.Repeat(Vector3.Up, points.Count), corners, colors), MaterialOverride = Made(false), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        var end = steps[^1];
        var ahead = Way(steps.Count - 1);
        Vector3 outward = new(ahead.X, 0f, ahead.Y), side = new(-ahead.Y, 0f, ahead.X), lip = new(end.At.X, end.Level, end.At.Y);
        float deep = shape.Depth * 1.5f + 25f;
        (points, colors, corners) = ([], [], []);
        for (int r = 0; r <= Rows; r++)
        {
            float t = r / (float)Rows, down = t * t * deep;
            for (int k = 0; k <= Across; k++)
            {
                float over = k * 2f / Across - 1f;
                // The middle shoots out furthest.
                points.Add(lip + outward * (MathF.Sqrt(down) * (1.15f - 0.25f * over * over) + 1.2f * t) + side * over * (end.Half * (0.92f + 0.25f * t)) + Vector3.Down * down);
                colors.Add(new Color(1f, 1f, 1f, 1f - Mathf.SmoothStep(0.62f, 1f, t)));
            }
            if (r > 0)
                for (int k = 0, now = points.Count - Across - 1, last = now - Across - 1; k < Across; k++)
                    corners.AddRange([last + k, now + k, last + k + 1, last + k + 1, now + k, now + k + 1]);
        }
        AddChild(new MeshInstance3D { Mesh = Look.Mesh(points, Enumerable.Repeat(outward, points.Count), corners, colors), MaterialOverride = Made(true), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        // Drops, or sparks, that fly off where it falls
        var bead = new StandardMaterial3D { AlbedoColor = lava ? new Color(1f, 0.55f, 0.15f) : new Color(0.93f, 0.98f, 1f), ShadingMode = lava ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerVertex };
        AddChild(new CpuParticles3D
        {
            Position = lip + outward * 0.6f, Mesh = new SphereMesh { Radius = 0.05f, Height = 0.1f, RadialSegments = 6, Rings = 3, Material = bead }, Amount = lava ? 50 : 140, Lifetime = 2.4f, Preprocess = 2.4f, LocalCoords = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(MathF.Abs(side.X), 0.02f, MathF.Abs(side.Z)) * end.Half + new Vector3(0.2f, 0.1f, 0.2f),
            Direction = outward + Vector3.Up * 0.5f, Spread = 22f, InitialVelocityMin = 1.2f, InitialVelocityMax = 3.4f, Gravity = new Vector3(0f, -9f, 0f), ScaleAmountMin = 0.5f, ScaleAmountMax = 1.6f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 140f,
        });
        if (!lava)
            return;
        for (int i = 0, apart = Math.Max(8, steps.Count / 7); i < steps.Count; i += apart)
        {
            var light = Glows.Light(Glowing, steps[i].Half * 3.2f + 5f, 3.2f, 110f);
            light.Position = new Vector3(steps[i].At.X, steps[i].Level + 1.6f, steps[i].At.Y);
            AddChild(light);
        }
    }

    /// <summary>A picture of the whole island: where it is burnt in red, and how close lava is in green. Two meters to a dot.</summary>
    public static (ImageTexture Picture, float Span)? Scorched(IslandShape shape)
    {
        bool lava = shape.Wonders.Stream == StreamKind.Lava;
        if (!lava && shape.Embers == null)
            return null;
        int wide = (int)MathF.Ceiling(shape.Radius / 2f) * 2 + 2;
        var dots = new byte[wide * wide * 2];
        for (int z = 0; z < wide; z++)
            for (int x = 0; x < wide; x++)
            {
                var at = new NVector2((x + 0.5f - wide / 2) * 2f, (z + 0.5f - wide / 2) * 2f);
                if (shape.Embers?.Squares.ContainsKey(Shared.Sim.Wildfire.SquareAt(at.X, at.Y)) == true)
                    dots[(z * wide + x) * 2] = 255;
                for (int reach = 0; lava && reach < 4; reach++)
                    if (shape.ByStream(at, reach * 1.2f))
                    {
                        dots[(z * wide + x) * 2 + 1] = (byte)(255 - reach * 70);
                        break;
                    }
            }
        return (ImageTexture.CreateFromImage(Image.CreateFromData(wide, wide, false, Image.Format.Rg8, dots)), wide * 2f);
    }
}
