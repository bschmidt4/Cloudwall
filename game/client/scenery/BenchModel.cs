using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A workbench built from simple shapes.</summary>
public partial class BenchModel : Node3D
{
    public BenchModel()
    {
        var wood = Look.Material("cloth", ("color", new Color(0.61f, 0.45f, 0.27f)));
        var dark = Look.Material("cloth", ("color", new Color(0.36f, 0.25f, 0.17f)));
        var stone = Look.Material("cloth", ("color", new Color(0.55f, 0.57f, 0.59f)));
        void Box(Vector3 size, Vector3 at, Material material) => AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = at, MaterialOverride = material });
        const float top = 0.12f, leg = 0.12f, x = BenchShape.Width / 2f - leg, z = BenchShape.Depth / 2f - leg;
        Box(new Vector3(BenchShape.Width, top, BenchShape.Depth), new Vector3(0, BenchShape.Height - top / 2f, 0), wood);
        Box(new Vector3(BenchShape.Width - 0.3f, 0.06f, BenchShape.Depth - 0.2f), new Vector3(0, 0.3f, 0), wood);
        // Longer than needed, so that they reach the ground on a slope.
        foreach (var (sx, sz) in new[] { (-x, -z), (x, -z), (-x, z), (x, z) })
            Box(new Vector3(leg, BenchShape.Height + 0.4f, leg), new Vector3(sx, (BenchShape.Height - 0.4f) / 2f - 0.05f, sz), dark);
        Box(new Vector3(0.3f, 0.12f, 0.14f), new Vector3(0.45f, BenchShape.Height + 0.06f, 0), stone);
        Box(new Vector3(0.04f, 0.04f, 0.4f), new Vector3(0.45f, BenchShape.Height + 0.06f, 0.2f), dark);
    }
}
