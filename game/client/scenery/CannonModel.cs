using Cloudwall.Game.World;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A cannon on two wheels, with shafts to pull it by. The barrel points away from those.</summary>
public partial class CannonModel : Node3D
{
    private readonly Node3D _barrel = new() { Position = new Vector3(0f, CannonRules.Pivot, 0f) };

    public CannonModel()
    {
        var wood = Look.Material("cloth", ("color", new Color(0.45f, 0.31f, 0.2f)));
        var dark = Look.Material("cloth", ("color", new Color(0.3f, 0.21f, 0.15f)));
        var metal = Look.Material("cloth", ("color", new Color(0.27f, 0.28f, 0.31f)));
        static void Part(Node3D to, Mesh mesh, Material material, Vector3 at, Vector3 degrees = default) =>
            to.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees });
        const float side = CartShape.Width / 2f;
        Part(this, new BoxMesh { Size = new Vector3(0.5f, 0.2f, 1.9f) }, wood, new Vector3(0f, 0.62f, -0.4f));
        Part(this, new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.06f, Height = CartShape.Width + 0.2f, RadialSegments = 8 }, dark, new Vector3(0f, 0.5f, 0f), new Vector3(0f, 0f, 90f));
        foreach (float x in new[] { -1f, 1f })
        {
            Part(this, new BoxMesh { Size = new Vector3(0.1f, 0.5f, 0.7f) }, wood, new Vector3(x * 0.3f, 0.85f, 0f));
            Part(this, new BoxMesh { Size = new Vector3(0.07f, 0.07f, CartShape.Longest - 1f) }, dark, new Vector3(x * side * 0.6f, 0.75f, -(CartShape.Longest + 1f) / 2f));
            Part(this, new CylinderMesh { TopRadius = 0.55f, BottomRadius = 0.55f, Height = 0.12f, RadialSegments = 16 }, dark, new Vector3(x * side, 0.55f, 0f), new Vector3(0f, 0f, 90f));
        }
        Part(_barrel, new CylinderMesh { TopRadius = 0.17f, BottomRadius = 0.25f, Height = CannonRules.Muzzle + 0.7f, RadialSegments = 16 }, metal, new Vector3(0f, 0f, (CannonRules.Muzzle - 0.7f) / 2f), new Vector3(90f, 0f, 0f));
        Part(_barrel, new CylinderMesh { TopRadius = 0.21f, BottomRadius = 0.21f, Height = 0.14f, RadialSegments = 16 }, metal, new Vector3(0f, 0f, CannonRules.Muzzle - 0.1f), new Vector3(90f, 0f, 0f));
        Part(_barrel, new CylinderMesh { TopRadius = 0.13f, BottomRadius = 0.13f, Height = 0.02f, RadialSegments = 16 }, Look.Material("cloth", ("color", new Color(0.05f, 0.05f, 0.05f))), new Vector3(0f, 0f, CannonRules.Muzzle), new Vector3(90f, 0f, 0f));
        AddChild(_barrel);
    }

    /// <summary>Turns the barrel, or back to straight ahead.</summary>
    public void Aim(Vector3? way)
    {
        if (way is not { } to)
            _barrel.Rotation = Vector3.Zero;
        else
            // Looking at something turns -Z there, and the barrel points along +Z.
            _barrel.GlobalBasis = Basis.LookingAt(-to, Vector3.Up);
    }
}
