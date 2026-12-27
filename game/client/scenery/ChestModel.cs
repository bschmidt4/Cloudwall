using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>The chest of a ruin. Its lid stands open once it is empty. It isn't solid; the ruin sees to that.</summary>
public partial class ChestModel : Node3D
{
    /// <summary>How much of its height is below the lid, as in art/bake.json.</summary>
    private const float Seam = 0.7f;

    public ChestModel() : this(CacheState.Full) { }

    public ChestModel(CacheState state)
    {
        bool full = state != CacheState.Empty;
        Vector3 size = IslandShape.ChestSize.ToGodot() with { Y = IslandShape.ChestSize.Y * 1.12f };
        float high = size.Y * Seam;
        AddChild(Arts.Fit("chest-ruin-base", size with { Y = high }, 180));
        AddChild(new MeshInstance3D { Mesh = Handmade.Box(size.X * 0.92f, 0.02f, size.Z * 0.86f), MaterialOverride = Arts.Stuff("canvas", new Color(0.09f, 0.05f, 0.06f)), Position = new Vector3(0, high - 0.03f, 0) });
        var lid = new Node3D { Position = new Vector3(0, high, -size.Z / 2f), Rotation = new Vector3(full ? 0f : -1.7f, 0, 0) };
        AddChild(lid);
        var top = Arts.Fit("chest-ruin-lid", size with { Y = size.Y - high }, 180);
        top.Position += new Vector3(0, 0, size.Z / 2f);
        lid.AddChild(top);
        if (state != CacheState.Guarded)
            return;
        // Chains all around, and a lock
        var iron = Arts.Stuff("iron", new Color(1.2f, 1.2f, 1.3f), 0.5f);
        void Box(Vector3 of, Vector3 at, Material material) => AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = of }, Position = at, MaterialOverride = material });
        Box(new Vector3(size.X + 0.06f, 0.07f, size.Z + 0.07f), new Vector3(0, size.Y * 0.45f, 0), iron);
        Box(new Vector3(0.08f, size.Y + 0.05f, size.Z + 0.08f), new Vector3(0, size.Y / 2f, 0), iron);
        Box(new Vector3(0.24f, 0.26f, 0.1f), new Vector3(0, size.Y * 0.45f, size.Z / 2f + 0.07f), Arts.Stuff("iron", new Color(2.6f, 0.5f, 0.45f), 0.5f));
    }
}
