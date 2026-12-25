using System;
using System.Collections.Generic;
using Cloudwall.Shared.World;
using Godot;
using Noise = Cloudwall.Shared.World.Noise;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>The rock wall under the edge of the land, falling away into the clouds.</summary>
public partial class Cliffs : MeshInstance3D
{
    public Cliffs() { }

    public Cliffs(LandShape land)
    {
        const float spacing = 2.5f;
        // How far out from the edge, and how far down, each row of the wall sits.
        (float Out, float Down)[] profile =
            [(-6f, 0.35f), (-2f, 0.04f), (0.3f, 0.06f), (1.2f, 1.2f), (1.0f, 4f), (2.2f, 9f), (0.5f, 16f), (1.5f, 26f), (-2f, 40f), (-1f, 60f), (-8f, 85f), (-14f, 120f), (-30f, 170f), (-55f, 240f)];
        int around = (int)(MathF.Tau * land.Radius / spacing);
        var noise = new Noise(land.Seed ^ 77u);
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        for (int s = 0; s <= around; s++)
        {
            float angle = MathF.Tau * (s % around) / around;
            (float sin, float cos) = MathF.SinCos(angle);
            float edge = land.EdgeRadius(cos, sin), top = land.SurfaceAt(cos * edge, sin * edge);
            for (int row = 0; row < profile.Length; row++)
            {
                var (outward, down) = profile[row];
                float rough = Math.Clamp((down - 0.5f) / 8f, 0f, 1f);
                float arc = angle * land.Radius;
                // Tall buttresses and gullies, plus finer broken rock.
                float bulge = (noise.Fractal(cos * 14f, sin * 14f + down * 0.004f, 3) * 14f + noise.Fractal(arc * 0.16f, down * 0.13f, 2) * 5f) * rough;
                float r = edge + outward + MathF.Min(bulge, 3f + down * 0.05f);
                // The rim lies flush with the ground, hiding the squared-off edge of the ground mesh.
                float y = row < 3 ? land.SurfaceAt(cos * r, sin * r) - down : top - down;
                tool.AddVertex(new Vector3(cos * r, y, sin * r));
            }
        }
        int rows = profile.Length;
        for (int s = 0; s < around; s++)
            for (int row = 0; row < rows - 1; row++)
            {
                int a = s * rows + row, b = a + 1, c = a + rows, d = c + 1;
                foreach (int i in new[] { a, b, c, b, d, c })
                    tool.AddIndex(i);
            }
        tool.GenerateNormals();
        Mesh = tool.Commit();
        MaterialOverride = Look.Material("rock");
    }
}
