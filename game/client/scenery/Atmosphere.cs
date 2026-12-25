using Godot;
using Environment = Godot.Environment;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Sun, sky, haze and the layers of cloud filling the void.</summary>
public partial class Atmosphere : Node3D
{
    private readonly Node3D _sea = new();

    public override void _Ready()
    {
        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-38, 142, 0),
            LightColor = new Color(1f, 0.94f, 0.82f),
            LightEnergy = 1.7f,
            ShadowEnabled = true,
            ShadowBlur = 1.4f,
            DirectionalShadowMaxDistance = 180f,
        });
        AddChild(new WorldEnvironment
        {
            Environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Sky,
                Sky = new Sky { SkyMaterial = Look.Material("sky"), RadianceSize = Sky.RadianceSizeEnum.Size128 },
                AmbientLightSource = Environment.AmbientSource.Color,
                // Cool shadows against warm light carry most of the painted look.
                AmbientLightColor = new Color(0.52f, 0.63f, 0.82f),
                AmbientLightEnergy = 0.75f,
                TonemapMode = Environment.ToneMapper.Aces,
                TonemapExposure = 1.05f,
                TonemapWhite = 4f,
                FogEnabled = true,
                FogLightColor = new Color(0.74f, 0.84f, 0.92f),
                FogDensity = 0.00055f,
                FogAerialPerspective = 0.35f,
                FogSkyAffect = 0f,
                FogSunScatter = 0.12f,
                GlowEnabled = true,
                GlowIntensity = 0.35f,
                GlowBloom = 0.03f,
                SsaoEnabled = true,
                SsaoRadius = 1.4f,
                SsaoIntensity = 1.2f,
                AdjustmentEnabled = true,
                AdjustmentSaturation = 1.12f,
            },
        });
        AddChild(_sea);
        (float Y, float Cover, Vector2 Drift)[] layers =
            [(-75, 0.46f, new(2.4f, 0.8f)), (-115, 0.50f, new(1.6f, 0.9f)), (-165, 0.58f, new(1.0f, 0.4f)), (-240, 0.72f, new(0.5f, 0.3f))];
        for (int i = 0; i < layers.Length; i++)
        {
            float deep = i / 3f;
            _sea.AddChild(new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(9000, 9000), SubdivideWidth = 160, SubdivideDepth = 160 },
                Position = new Vector3(0, layers[i].Y, 0),
                MaterialOverride = Look.Material("cloud_sea",
                    ("cover", layers[i].Cover), ("drift", layers[i].Drift),
                    ("crest", new Color(0.98f, 0.96f, 0.93f).Lerp(new Color(0.70f, 0.80f, 0.90f), deep)),
                    ("trough", new Color(0.68f, 0.78f, 0.89f).Lerp(new Color(0.50f, 0.64f, 0.80f), deep))),
                SortingOffset = layers[i].Y * 10f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }

    public override void _Process(double delta)
    {
        // The sea follows the viewer, so it never ends.
        if (GetViewport().GetCamera3D() is { } camera)
            _sea.Position = new Vector3(Mathf.Snapped(camera.GlobalPosition.X, 56.25f), 0, Mathf.Snapped(camera.GlobalPosition.Z, 56.25f));
    }
}
