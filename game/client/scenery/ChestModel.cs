using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>The chest of a ruin, built from simple shapes. Its lid stands open once it is empty. It isn't solid; the ruin sees to that.</summary>
public partial class ChestModel : Node3D
{
    public ChestModel() : this(CacheState.Full) { }

    public ChestModel(CacheState state)
    {
        bool full = state != CacheState.Empty;
        var wood = Look.Material("cloth", ("color", new Color(0.33f, 0.2f, 0.16f)));
        var metal = Look.Material("cloth", ("color", new Color(0.85f, 0.68f, 0.3f)));
        var inside = Look.Material("cloth", ("color", new Color(0.12f, 0.08f, 0.08f)));
        Vector3 size = IslandShape.ChestSize.ToGodot();
        float high = size.Y * 0.62f;
        static void Box(Node3D parent, Vector3 size, Vector3 at, Material material) =>
            parent.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = at, MaterialOverride = material });
        Box(this, size with { Y = high }, new Vector3(0, high / 2f, 0), wood);
        Box(this, new Vector3(size.X * 0.88f, 0.02f, size.Z * 0.8f), new Vector3(0, high, 0), inside);
        var lid = new Node3D { Position = new Vector3(0, high, -size.Z / 2f), Rotation = new Vector3(full ? 0f : -1.7f, 0, 0) };
        AddChild(lid);
        Box(lid, size with { Y = size.Y - high }, new Vector3(0, (size.Y - high) / 2f, size.Z / 2f), wood);
        foreach (float x in new[] { -0.36f, 0.36f })
        {
            Box(this, new Vector3(0.09f, high + 0.01f, size.Z + 0.03f), new Vector3(x * size.X, high / 2f, 0), metal);
            Box(lid, new Vector3(0.09f, size.Y - high + 0.02f, size.Z + 0.03f), new Vector3(x * size.X, (size.Y - high) / 2f, size.Z / 2f), metal);
        }
        Box(lid, new Vector3(0.16f, 0.18f, 0.05f), new Vector3(0, 0.02f, size.Z + 0.02f), metal);
        if (state != CacheState.Guarded)
            return;
        // Chains all around, and a lock
        var iron = Look.Material("cloth", ("color", new Color(0.25f, 0.26f, 0.29f)));
        Box(this, new Vector3(size.X + 0.06f, 0.07f, size.Z + 0.07f), new Vector3(0, size.Y * 0.45f, 0), iron);
        Box(this, new Vector3(0.08f, size.Y + 0.05f, size.Z + 0.08f), new Vector3(0, size.Y / 2f, 0), iron);
        Box(this, new Vector3(0.24f, 0.26f, 0.1f), new Vector3(0, size.Y * 0.45f, size.Z / 2f + 0.07f), Look.Material("cloth", ("color", CampModel.Red)));
    }
}
