using System;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Petals, seeds, leaves or glowing motes in the air of an island, around whoever is there. The wind carries them, not the island.</summary>
public partial class Drifting(Nature nature, float radius, Drift instead = Drift.None) : Node3D
{
    private const float Reach = 22f;
    private readonly Drift _drift = instead != Drift.None || nature == null ? instead : nature.Drift;
    private CpuParticles3D? _all;

    public Drifting() : this(null!, 0f) { }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        var eye = ToLocal(camera.GlobalPosition);
        bool here = new Vector2(eye.X, eye.Z).Length() < radius + Reach && MathF.Abs(eye.Y) < radius * 0.5f + 40f;
        if (here && _all == null)
            AddChild(_all = Make());
        else if (!here && _all != null)
        {
            _all.QueueFree();
            _all = null;
        }
        if (_all != null)
            _all.Position = eye + new Vector3(0f, 3f, 0f);
    }

    private CpuParticles3D Make()
    {
        var leaf = nature.Trees.Count > 0 ? nature.Trees[0] : null;
        System.Numerics.Vector3 light = _drift switch
        {
            Drift.Petals => leaf is { Dyed: > 0.5f } ? leaf.Leaf : nature.Petals, Drift.Leaves => leaf is { Dyed: > 0.5f } ? leaf.Leaf * 0.8f : new(0.35f, 0.3f, 0.06f), Drift.Motes => nature.Petals * 0.7f + new System.Numerics.Vector3(0.3f), _ => new(0.9f, 0.9f, 0.85f),
        };
        var color = new Color(MathF.Min(1f, light.X), MathF.Min(1f, light.Y), MathF.Min(1f, light.Z)).LinearToSrgb();
        bool motes = _drift == Drift.Motes;
        float size = _drift switch { Drift.Petals => 0.09f, Drift.Leaves => 0.13f, Drift.Motes => 0.05f, _ => 0.045f };
        var look = new StandardMaterial3D
        {
            AlbedoColor = color, CullMode = BaseMaterial3D.CullModeEnum.Disabled, Roughness = 1f,
            ShadingMode = motes ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerVertex,
            BillboardMode = _drift is Drift.Petals or Drift.Leaves ? BaseMaterial3D.BillboardModeEnum.Disabled : BaseMaterial3D.BillboardModeEnum.Particles,
        };
        Mesh shape = _drift is Drift.Petals or Drift.Leaves ? new QuadMesh { Size = new Vector2(size, size * 0.6f), Material = look } : new SphereMesh { Radius = size / 2f, Height = size, RadialSegments = 6, Rings = 3, Material = look };
        return new CpuParticles3D
        {
            Mesh = shape, Amount = nature.Full >= Fullness.Rich ? 220 : 120, Lifetime = 9f, Preprocess = 9f, Randomness = 0.6f, LocalCoords = false,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(Reach, 6f, Reach),
            Direction = new Vector3(1f, 0.05f, 0.45f), Spread = 25f, InitialVelocityMin = 0.4f, InitialVelocityMax = motes ? 0.7f : 1.6f,
            Gravity = _drift switch { Drift.Petals or Drift.Leaves => new Vector3(0f, -0.12f, 0f), Drift.Motes => new Vector3(0f, 0.04f, 0f), _ => new Vector3(0f, -0.01f, 0f) },
            AngleMin = -180f, AngleMax = 180f, AngularVelocityMin = -140f, AngularVelocityMax = 140f, ScaleAmountMin = 0.7f, ScaleAmountMax = 1.4f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }
}
