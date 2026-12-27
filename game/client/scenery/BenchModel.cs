using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A workbench with some tools on it.</summary>
public partial class BenchModel : Node3D
{
    public BenchModel()
    {
        // The tools stand above the part that is solid.
        AddChild(Arts.Fit("workbench", new Vector3(BenchShape.Width, BenchShape.Height * 1.28f, BenchShape.Depth)));
        // Longer than needed, so that they reach the ground on a slope.
        foreach (float x in new[] { -0.7f, 0.7f })
            foreach (float z in new[] { -0.28f, 0.28f })
                AddChild(new MeshInstance3D { Mesh = Handmade.Box(0.11f, 0.45f, 0.11f), MaterialOverride = Arts.Stuff("beam", new Color(1.6f, 1.2f, 0.9f)), Position = new Vector3(x, -0.18f, z) });
    }
}
