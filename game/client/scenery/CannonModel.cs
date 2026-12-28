using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>How a barrel jumps when it is fired.</summary>
public static class Kick
{
    /// <summary>For how many seconds it goes on pointing to where the ball went.</summary>
    public const float Holds = 0.7f;
    /// <summary>How far back it is, this many seconds after the shot.</summary>
    public static float Back(float since) => since > 1f ? 0f : 0.45f * Mathf.Min(1f, since / 0.04f) * (1f - Mathf.SmoothStep(0.08f, 1f, since));
}

/// <summary>A cannon on two wheels, with shafts to pull it by. The barrel points away from those.</summary>
public partial class CannonModel : Node3D
{
    private readonly Node3D _barrel = new() { Position = new Vector3(0f, CannonRules.Pivot, 0f) };

    public CannonModel()
    {
        var wood = Arts.Stuff("beam", new Color(1.7f, 1.35f, 1.1f));
        var dark = Arts.Stuff("beam", new Color(1.2f, 1f, 0.9f));
        var metal = Arts.Stuff("iron", new Color(1.1f, 1.1f, 1.15f), 0.9f);
        static void Part(Node3D to, Mesh mesh, Material material, Vector3 at, Vector3 degrees = default) =>
            to.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees });
        const float side = CartShape.Width / 2f;
        Part(this, new BoxMesh { Size = new Vector3(0.5f, 0.2f, 1.9f) }, wood, new Vector3(0f, 0.62f, -0.4f));
        Part(this, new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.06f, Height = CartShape.Width + 0.2f, RadialSegments = 8 }, dark, new Vector3(0f, 0.5f, 0f), new Vector3(0f, 0f, 90f));
        foreach (float x in new[] { -1f, 1f })
        {
            Part(this, new BoxMesh { Size = new Vector3(0.1f, 0.5f, 0.7f) }, wood, new Vector3(x * 0.3f, 0.85f, 0f));
            Part(this, new BoxMesh { Size = new Vector3(0.07f, 0.07f, CartShape.Longest - 1f) }, dark, new Vector3(x * side * 0.6f, 0.75f, -(CartShape.Longest + 1f) / 2f));
            AddChild(Arts.Model("wheel", new Vector3(x * side, 0.55f, 0f), scale: 1.1f));
        }
        Part(_barrel, new CylinderMesh { TopRadius = 0.17f, BottomRadius = 0.25f, Height = CannonRules.Muzzle + 0.7f, RadialSegments = 16 }, metal, new Vector3(0f, 0f, (CannonRules.Muzzle - 0.7f) / 2f), new Vector3(90f, 0f, 0f));
        Part(_barrel, new CylinderMesh { TopRadius = 0.21f, BottomRadius = 0.21f, Height = 0.14f, RadialSegments = 16 }, metal, new Vector3(0f, 0f, CannonRules.Muzzle - 0.1f), new Vector3(90f, 0f, 0f));
        Part(_barrel, new CylinderMesh { TopRadius = 0.13f, BottomRadius = 0.13f, Height = 0.02f, RadialSegments = 16 }, Arts.Stuff("iron", new Color(0.12f, 0.12f, 0.12f)), new Vector3(0f, 0f, CannonRules.Muzzle), new Vector3(90f, 0f, 0f));
        AddChild(_barrel);
    }

    private Vector3? _aimed;
    private Vector3 _shot;
    private ulong _fired;

    /// <summary>Turns the barrel, or back to straight ahead.</summary>
    public void Aim(Vector3? way) => Turn(_aimed = way);

    /// <summary>Points it to where a ball just went, and kicks it back.</summary>
    public void Fired(Vector3 way)
    {
        (_shot, _fired) = (way, Time.GetTicksMsec());
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        float since = _fired == 0 ? 10f : (Time.GetTicksMsec() - _fired) / 1000f;
        Turn(since < Kick.Holds ? _shot : _aimed);
        _barrel.Position = new Vector3(0f, CannonRules.Pivot, 0f) - _barrel.Basis.Z * Kick.Back(since);
        if (since > 2f)
            SetProcess(false);
    }

    private void Turn(Vector3? way)
    {
        if (way is not { } to)
            _barrel.Rotation = Vector3.Zero;
        else
            // Looking at something turns -Z there, and the barrel points along +Z.
            _barrel.GlobalBasis = Basis.LookingAt(-to, Vector3.Up);
    }
}
