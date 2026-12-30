using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Vines and thin falls of water that hang from the rocks of an island.</summary>
public partial class HangView : Node3D
{
    public HangView() { }

    /// <summary>What everything shines in there at night. From turquoise to violet, which shows best.</summary>
    public static Vector3 Gleam(IslandShape shape) =>
        shape.Landform is not (Landform.Hanging or Landform.Shaft or Landform.Spores) ? Vector3.Zero : Color.FromHsv(0.47f + 0.36f * new Random((int)shape.Seed + 5).NextSingle(), 0.65f, 1f).SrgbToLinear() is var c ? new Vector3(c.R, c.G, c.B) : default;

    public HangView(IslandShape shape)
    {
        var hangs = shape.Relic!.Hangs;
        var nature = shape.Nature!;
        var random = new Random((int)shape.Seed);
        var (points, normals, corners, colors, on, wide) = (new List<Vector3>(), new List<Vector3>(), new List<int>(), new List<Color>(), new List<Vector2>(), new List<Vector2>());
        foreach (var hang in hangs.Where(h => !h.Water))
        {
            float own = random.NextSingle(), lean = random.NextSingle() * 0.5f + 0.1f;
            Vector3 out1 = new(hang.Way.X, 0f, hang.Way.Y), side = out1.Cross(Vector3.Up);
            int rows = Math.Clamp((int)(hang.Length / 0.9f), 3, 14);
            // Two bands across each other, so that it is never seen from its edge
            foreach (var across in new[] { side, (out1 + side * 0.3f).Normalized() })
            {
                var facing = (across.Cross(Vector3.Up) is var f && f.Dot(out1) < 0f ? -f : f).Normalized();
                for (int r = 0; r <= rows; r++)
                {
                    float t = r / (float)rows, down = t * hang.Length;
                    // First over the edge, and from there on straight down
                    var middle = hang.At.ToGodot() + out1 * (0.25f + lean * (1f - MathF.Exp(-down * 1.4f))) + side * MathF.Sin(down * 0.8f + own * 9f) * 0.12f + Vector3.Down * down;
                    // Walls of a shaft lean, so these lie on them.
                    for (int k = 0; k < 25 && shape.Landform == Landform.Shaft && shape.GroundAt(middle.X, middle.Z) > middle.Y - 0.12f; k++)
                        middle += out1 * 0.12f;
                    foreach (int s in new[] { -1, 1 })
                    {
                        points.Add(middle + across * s * hang.Wide * 0.5f);
                        normals.Add((facing + Vector3.Up * 0.3f).Normalized());
                        colors.Add(new Color(0.7f + 0.5f * random.NextSingle() * (1f - t) + 0.25f * t, t * Math.Min(1f, hang.Length / 5f), own));
                        on.Add(new Vector2(s * hang.Wide * 0.5f, down));
                        // It gets thinner toward its end.
                        wide.Add(new Vector2(hang.Wide * 0.5f * (1f - 0.6f * t * t), 0f));
                    }
                    if (r > 0 && points.Count is var n)
                        corners.AddRange([n - 4, n - 2, n - 3, n - 3, n - 2, n - 1]);
                }
            }
        }
        if (points.Count > 0)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            (arrays[(int)Mesh.ArrayType.Vertex], arrays[(int)Mesh.ArrayType.Normal], arrays[(int)Mesh.ArrayType.Index]) = (points.ToArray(), normals.ToArray(), corners.ToArray());
            (arrays[(int)Mesh.ArrayType.Color], arrays[(int)Mesh.ArrayType.TexUV], arrays[(int)Mesh.ArrayType.TexUV2]) = (colors.ToArray(), on.ToArray(), wide.ToArray());
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = Look.Material("vine", ("leaf", nature.Grass.ToGodot()), ("bud", Gleam(shape))) });
        }

        var falls = hangs.Where(h => h.Water).ToList();
        if (falls.Count == 0)
            return;
        var (sheet, drops, last) = (new List<Vector3>(), new List<Color>(), new List<int>());
        var facings = new List<Vector3>();
        const int rowsDown = 22, across1 = 4;
        foreach (var fall in falls)
        {
            Vector3 out1 = new(fall.Way.X, 0f, fall.Way.Y), side = out1.Cross(Vector3.Up);
            // The first rows lie on the rock, where it comes from.
            for (int r = -3; r <= rowsDown; r++)
            {
                float t = Math.Max(0, r) / (float)rowsDown, down = t * t * fall.Length;
                for (int k = 0; k <= across1; k++)
                {
                    float over = k * 2f / across1 - 1f, half = fall.Wide / 2f * (r < 0 ? 1f + r * 0.28f : 1f + 0.5f * t);
                    sheet.Add(fall.At.ToGodot() + side * over * half + (r < 0 ? out1 * r * 0.55f + Vector3.Up * 0.05f : out1 * (MathF.Sqrt(down) * (0.42f - 0.1f * over * over)) + Vector3.Down * down));
                    drops.Add(new Color(1f, 1f, 1f, (r == -3 ? 0f : 1f) * (1f - Mathf.SmoothStep(0.6f, 1f, t))));
                    facings.Add(r < 0 ? Vector3.Up : out1);
                }
                if (r > -3)
                    for (int k = 0, now = sheet.Count - across1 - 1, before = now - across1 - 1; k < across1; k++)
                        last.AddRange([before + k, now + k, before + k + 1, before + k + 1, now + k, now + k + 1]);
            }
        }
        AddChild(new MeshInstance3D
        {
            Mesh = Look.Mesh(sheet, facings, last, drops), MaterialOverride = Look.Material("water", ("picture", Art.Arts.Picture("water")), ("rides", true), ("falling", 1f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }
}
