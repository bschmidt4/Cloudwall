using System;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A campfire: a ring of stones and some wood, with flames and light while it burns.</summary>
public partial class FireModel : Node3D
{
    private const float LightReach = 14f;
    private static readonly Material Flame = Glowing(new Color(1f, 0.45f, 0.1f), 2.2f), Core = Glowing(new Color(1f, 0.82f, 0.35f), 3f);

    private readonly OmniLight3D _light = new()
    {
        LightColor = new Color(1f, 0.62f, 0.3f), OmniRange = LightReach, OmniAttenuation = 0.9f, Position = new Vector3(0, 1.1f, 0),
        DistanceFadeEnabled = true, DistanceFadeBegin = 70f, DistanceFadeLength = 25f,
    };
    private readonly Node3D _flames = new();
    private readonly float _start = GD.Randf() * 100f;
    private float _strength = 1f;

    private static StandardMaterial3D Glowing(Color color, float energy) => new()
    {
        AlbedoColor = color, EmissionEnabled = true, Emission = color, EmissionEnergyMultiplier = energy, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    public FireModel()
    {
        var stone = Look.Material("cloth", ("color", new Color(0.45f, 0.46f, 0.48f)));
        var wood = Look.Material("cloth", ("color", new Color(0.25f, 0.17f, 0.12f)));
        const int stones = 8;
        for (int i = 0; i < stones; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * MathF.Tau / stones);
            AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.13f, Height = 0.22f, RadialSegments = 7, Rings = 4 }, MaterialOverride = stone,
                Position = new Vector3(cos, 0, sin) * (FireShape.Width / 2f - 0.1f) + new Vector3(0, 0.06f, 0), Rotation = new Vector3(0, i * 1.7f, 0),
            });
        }
        for (int i = 0; i < 4; i++)
            AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.035f, BottomRadius = 0.05f, Height = 0.6f, RadialSegments = 6, Rings = 1 }, MaterialOverride = wood,
                Position = new Vector3(0, 0.17f, 0), Basis = new Basis(Vector3.Up, i * MathF.Tau / 4f) * new Basis(Vector3.Right, 1.05f),
            });
        for (int i = 0; i < 5; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * 2.4f);
            float tall = i == 0 ? 0.75f : 0.45f + i * 0.04f;
            _flames.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0f, BottomRadius = i == 0 ? 0.13f : 0.11f, Height = tall, RadialSegments = 6, Rings = 1 },
                MaterialOverride = i == 0 ? Core : Flame, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = i == 0 ? new Vector3(0, tall / 2f, 0) : new Vector3(cos * 0.14f, tall / 2f, sin * 0.14f),
            });
        }
        _flames.Position = new Vector3(0, 0.12f, 0);
        AddChild(_flames);
        AddChild(_light);
        Burn(0f);
    }

    /// <param name="secondsLeft">0 once it is out. It shrinks a little shortly before.</param>
    public void Burn(float secondsLeft)
    {
        _strength = secondsLeft <= 0f ? 0f : Mathf.Clamp(0.55f + secondsLeft / 130f, 0f, 1f);
        _flames.Visible = _light.Visible = _strength > 0f;
    }

    public override void _Process(double delta)
    {
        if (_strength <= 0f)
            return;
        float t = _start + Time.GetTicksMsec() / 1000f;
        float flicker = 0.9f + 0.06f * MathF.Sin(t * 9.1f) + 0.04f * MathF.Sin(t * 23.7f);
        _light.LightEnergy = 3.2f * _strength * flicker;
        for (int i = 0; i < _flames.GetChildCount(); i++)
        {
            float wave = MathF.Sin(t * (7f + i) + i * 1.9f);
            ((Node3D)_flames.GetChild(i)).Rotation = new Vector3(wave * 0.12f, 0, MathF.Sin(t * (6f + i) + i) * 0.12f);
        }
        _flames.Scale = new Vector3(1f, 0.92f + 0.12f * MathF.Sin(t * 11f), 1f) * _strength;
    }
}
