using System.Collections.Generic;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws the surface of lakes and rivers.</summary>
public partial class Water : Node3D
{
    public Water() { }

    public Water(LandMap land)
    {
        var material = Look.Material("water");
        const int size = 64;
        int range = (int)(land.Radius / size) + 1;
        for (int tz = -range; tz < range; tz++)
            for (int tx = -range; tx < range; tx++)
            {
                var vertices = new List<Vector3>();
                var normals = new List<Vector3>();
                var colors = new List<Color>();
                var indices = new List<int>();
                var seen = new Dictionary<(int, int), int>();
                int Point(int x, int z)
                {
                    if (seen.TryGetValue((x, z), out int i))
                        return i;
                    float y = land.WaterAt(x, z);
                    land.WaterAt(x, (float)z, out var flow);
                    vertices.Add(new Vector3(x, y, z));
                    normals.Add(Vector3.Up);
                    // Current in red and green, depth in blue
                    colors.Add(new Color(flow.X / 8f + 0.5f, flow.Z / 8f + 0.5f, Mathf.Clamp((y - land.SurfaceAt(x, z)) / 4f, 0f, 1f)));
                    return seen[(x, z)] = vertices.Count - 1;
                }
                for (int z = tz * size; z < (tz + 1) * size; z++)
                    for (int x = tx * size; x < (tx + 1) * size; x++)
                        if (land.HasWater(x, z) && land.HasWater(x + 1, z) && land.HasWater(x, z + 1) && land.HasWater(x + 1, z + 1))
                            indices.AddRange([Point(x, z), Point(x + 1, z), Point(x, z + 1), Point(x + 1, z), Point(x + 1, z + 1), Point(x, z + 1)]);
                if (indices.Count > 0)
                    AddChild(new MeshInstance3D
                    {
                        Mesh = Look.Mesh(vertices, normals, indices, colors), MaterialOverride = material,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
            }
    }
}
