using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Draws the rock wall under the edge of the land, and the rivers pouring over it.</summary>
public partial class Cliffs : Node3D
{
    public Cliffs() { }

    public Cliffs(LandMap land)
    {
        var shape = new CliffShape(land);
        var rock = Look.Material("rock");
        for (int i = 0; i < shape.Sectors; i++)
        {
            var (vertices, normals, indices) = shape.Sector(i);
            AddChild(new MeshInstance3D
            {
                Mesh = Look.Mesh(vertices.Select(v => v.ToGodot()), normals.Select(v => v.ToGodot()), indices), MaterialOverride = rock,
            });
        }

        var water = Look.Material("water", ("falling", 1f), ("picture", Art.Arts.Picture("water")));
        foreach (var mouth in land.Places.Where(p => p.Name.StartsWith("River mouth")))
        {
            var outward = new Vector3(mouth.X, 0, mouth.Z).Normalized();
            var side = new Vector3(-outward.Z, 0, outward.X);
            float top = land.WaterAt((int)mouth.X, (int)mouth.Z);
            float edge = land.EdgeRadius(outward.X, outward.Z);
            const int rows = 24;
            var vertices = Enumerable.Range(0, (rows + 1) * 2).Select(i =>
            {
                float t = i / 2 / (float)rows, down = t * t * 230f;
                float away = edge - 1.5f + Mathf.Sqrt(down) * 1.4f + 1.5f * Mathf.Min(1f, t * 4f);
                return outward * away + side * ((i % 2 * 2 - 1) * (9f + t * 5f)) + new Vector3(0, top - down, 0);
            });
            var indices = Enumerable.Range(0, rows).SelectMany(r => new[] { r * 2, r * 2 + 1, r * 2 + 2, r * 2 + 1, r * 2 + 3, r * 2 + 2 });
            AddChild(new MeshInstance3D
            {
                Mesh = Look.Mesh(vertices, Enumerable.Repeat(outward, (rows + 1) * 2), indices), MaterialOverride = water,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }
}
