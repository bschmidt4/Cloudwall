using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;
using Environment = Godot.Environment;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Sun, moon, sky, haze and the layers of cloud filling the void.</summary>
public partial class Atmosphere : Node3D
{
    private readonly Node3D _sea = new();
    private readonly List<ShaderMaterial> _clouds = [];
    private readonly ShaderMaterial _flare = Look.Material("flare");
    private ShaderMaterial _sky = null!;
    private DirectionalLight3D _light = null!;
    private Environment _air = null!;
    private readonly Veil? _veil = Sward.Can ? new Veil() : null;
    private Rays? _rays;
    private RayScene? _shapes;
    private WorldEnvironment _world = null!;

    /// <summary>Begins or stops following rays. The player may change their mind while playing.</summary>
    private void Follow(bool rays)
    {
        // The picture must not use them any more before they give back what is on the card.
        var old = _shapes;
        (_rays, _shapes) = (rays ? new Rays() : null, null);
        _world.Compositor = _veil != null || _rays != null ? new Compositor { CompositorEffects = [.. new CompositorEffect?[] { _rays, _veil }.OfType<CompositorEffect>()] } : null;
        // Rays find out for themselves how open a place is.
        _air.SsaoEnabled = _rays == null;
        old?.QueueFree();
        if (_rays != null)
            AddChild(_shapes = new RayScene(_rays));
    }

    /// <summary>For measuring: how many things rays may meet.</summary>
    public int RayThings => _rays?.Things ?? 0;

    public override void _ExitTree() => _veil?.End();

    /// <summary>How far the paths of the sun and moon lean away from straight overhead.</summary>
    private static readonly float Lean = Mathf.DegToRad(40f);
    private static readonly Color DayLight = new(1f, 0.94f, 0.82f), LowLight = new(1f, 0.62f, 0.36f), MoonLight = new(0.62f, 0.75f, 1f);
    /// <summary>The sun and the light of the sky at noon, for whoever is shown apart from the world.</summary>
    public static Color Noon => DayLight;
    public static Color NoonShade => Ambient.Day;

    /// <summary>A color by day, at sunrise and sunset, and by night.</summary>
    private readonly record struct Shades(Color Day, Color Low, Color Night)
    {
        /// <param name="daylight">See <see cref="DayTime.Daylight"/>.</param>
        /// <param name="low">How close the sun is to the horizon, from 0 to 1.</param>
        public Color At(float daylight, float low) => Night.Lerp(Day, daylight).Lerp(Low, low);
    }

    private static readonly Shades
        Zenith = new(new(0.20f, 0.43f, 0.76f), new(0.24f, 0.32f, 0.55f), new(0.035f, 0.06f, 0.15f)),
        Middle = new(new(0.40f, 0.68f, 0.94f), new(0.72f, 0.58f, 0.62f), new(0.07f, 0.12f, 0.25f)),
        Horizon = new(new(0.76f, 0.89f, 0.97f), new(0.98f, 0.68f, 0.46f), new(0.15f, 0.22f, 0.36f)),
        Fog = new(new(0.60f, 0.80f, 0.97f), new(0.86f, 0.66f, 0.58f), new(0.12f, 0.18f, 0.30f)),
        // Cool shadows against warm light carry most of the painted look.
        Ambient = new(new(0.68f, 0.74f, 0.86f), new(0.60f, 0.55f, 0.62f), new(0.30f, 0.38f, 0.60f)),
        OnClouds = new(Colors.White, new(0.98f, 0.74f, 0.62f), new(0.13f, 0.18f, 0.30f));

    /// <summary>What a region does to the light: how it colors the haze, the sunlight and the shadows, and how thick the haze is.</summary>
    private readonly record struct Mood(Vector3 Haze, Vector3 Sun, Vector3 Shade, float Thick)
    {
        public Mood Lerp(in Mood to, float k) => new(Haze.Lerp(to.Haze, k), Sun.Lerp(to.Sun, k), Shade.Lerp(to.Shade, k), Mathf.Lerp(Thick, to.Thick, k));
    }

    private static readonly Mood Plain = new(Vector3.One, Vector3.One, Vector3.One, 1f);

    private static Mood MoodOf(Biome region) => region switch
    {
        Biome.Forest => new(new(0.86f, 0.96f, 0.84f), new(1f, 0.99f, 0.92f), new(0.96f, 1.04f, 0.94f), 1.2f),
        Biome.Highlands => new(new(1.03f, 0.99f, 0.94f), new(1.03f, 1f, 0.95f), new(1.02f, 1f, 1.02f), 0.8f),
        Biome.Mountains => new(new(0.90f, 0.98f, 1.06f), new(0.97f, 1f, 1.05f), new(0.94f, 1f, 1.08f), 0.85f),
        Biome.Canyon => new(new(1.14f, 0.92f, 0.74f), new(1.06f, 0.96f, 0.84f), new(1.06f, 0.95f, 0.90f), 1.1f),
        Biome.Swamp => new(new(0.90f, 1.00f, 0.66f), new(1.00f, 1.00f, 0.80f), new(0.96f, 1.06f, 0.84f), 2.8f),
        Biome.Jungle => new(new(0.86f, 1.02f, 0.86f), new(1.04f, 1.02f, 0.90f), new(0.94f, 1.06f, 0.94f), 1.6f),
        Biome.Volcanic => new(new(1.00f, 0.64f, 0.48f), new(1.04f, 0.92f, 0.82f), new(1.06f, 0.94f, 0.94f), 1.8f),
        _ => Plain,
    };

    private Mood _mood = Plain;
    private bool _anywhere = true;

    /// <summary>The region whose light it has. It changes slowly, except the first time.</summary>
    public void Enter(Biome region, float delta)
    {
        _mood = _mood.Lerp(MoodOf(region), _anywhere ? 1f : 1f - MathF.Exp(-delta * 0.4f));
        _anywhere = false;
    }

    private static Color Times(Color c, Vector3 by) => new(Mathf.Min(1f, c.R * by.X), Mathf.Min(1f, c.G * by.Y), Mathf.Min(1f, c.B * by.Z), c.A);

    /// <summary>The direction to something that rises at 0 and sets at 1.</summary>
    private static Vector3 Path(float part)
    {
        (float sin, float cos) = Mathf.SinCos(part * Mathf.Pi);
        return new Vector3(cos, sin * Mathf.Cos(Lean), -sin * Mathf.Sin(Lean));
    }

    /// <summary>How brightly lightning lights up everything right now, from 0 to 1.</summary>
    public float Flare { get; set; }

    private const float ClearHaze = 0.00036f;

    /// <summary>How much light there is out in the open, for things that glow by themselves.</summary>
    public Vector3 Brightness { get; private set; } = Vector3.One;

    /// <summary>The same color without most of its color, and darker.</summary>
    private static Color Dull(Color c, float how) => c.Lerp(new Color(c.Luminance * 0.96f, c.Luminance, c.Luminance * 1.05f) * 0.78f, how);

    /// <summary>A share of how strong the sun is, for where colors have to be seen as they are.</summary>
    public float Sun = 1f;

    /// <param name="time">See <see cref="DayTime"/>.</param>
    public void SetTime(float time, SkyState weather = default)
    {
        float gray = weather.Clouds;
        // The haze of a region lies low, so whoever climbs or flies high above it sees far.
        var mood = _mood.Lerp(Plain with { Thick = 0.35f }, Mathf.SmoothStep(110f, 320f, GetViewport()?.GetCamera3D()?.GlobalPosition.Y ?? 0f));
        float daylight = DayTime.Daylight(time);
        bool night = time >= DayTime.Sunset;
        // At night the sun goes on below the ground, so that it comes up where it should.
        Vector3 sun = Path(night ? 1f + (time - DayTime.Sunset) / (1f - DayTime.Sunset) : time / DayTime.Sunset), moon = Path((time - DayTime.Sunset) / (1f - DayTime.Sunset));
        // The sun has set once it reaches the horizon, but the sky glows for a little while before and after.
        float fromHorizon = Mathf.Min(Mathf.Min(time, 1f - time), Mathf.Abs(time - DayTime.Sunset));
        float low = 1f - Mathf.SmoothStep(0f, DayTime.Twilight * 1.6f, fromHorizon);
        low *= night ? 0.45f : 0.45f + 0.4f * Mathf.SmoothStep(0f, 0.01f, fromHorizon);
        // One light is both, because each one costs as much as drawing all shadows again. Both are out when they change places.
        float moonUp = night ? Mathf.SmoothStep(0f, 0.03f, Mathf.Min(time - DayTime.Sunset, 1f - time)) : 0f;
        _light.LookAtFromPosition(Vector3.Zero, night ? -moon : -sun);
        _light.LightColor = Times(night ? MoonLight : DayLight.Lerp(LowLight, low), mood.Sun);
        _light.LightEnergy = night ? 0.42f * moonUp : 1.7f * daylight;
        _light.LightEnergy *= (1f - 0.72f * gray) * Sun;
        _light.Visible = _light.LightEnergy > 0.001f;

        _sky.SetShaderParameter("zenith", Dull(Zenith.At(daylight, low).Lerp(Horizon.At(daylight, low), 0.45f * gray), gray));
        var middle = Times(Dull(Middle.At(daylight, low), gray), Vector3.One.Lerp(mood.Haze, 0.5f));
        _sky.SetShaderParameter("middle", middle);
        _sky.SetShaderParameter("horizon", Times(Dull(Horizon.At(daylight, low), gray), mood.Haze));
        var shine = middle.SrgbToLinear();
        RenderingServer.GlobalShaderParameterSet("sky_shine", new Vector3(shine.R, shine.G, shine.B));
        // Clouds that cover everything cast no shadows of their own.
        RenderingServer.GlobalShaderParameterSet("cloud_shade", (night ? 0.5f * moonUp : daylight) * (1f - gray));
        _sky.SetShaderParameter("to_sun", sun);
        _sky.SetShaderParameter("to_moon", moon);
        _flare.SetShaderParameter("to_sun", sun);
        _flare.SetShaderParameter("color", _light.LightColor);
        _flare.SetShaderParameter("strength", night ? 0f : daylight * (1f - gray) * (1f - Mathf.Max(weather.Sand, Mathf.Max(weather.Mist, weather.Ash))));
        _sky.SetShaderParameter("night", night ? moonUp : 0f);
        _sky.SetShaderParameter("overcast", gray);
        Color clouds = Dull(OnClouds.At(daylight, low), gray * (0.5f + 0.5f * weather.Falling));
        var onClouds = Brightness = new Vector3(clouds.R, clouds.G, clouds.B);
        _sky.SetShaderParameter("light", onClouds);
        foreach (var layer in _clouds)
            layer.SetShaderParameter("light", onClouds);
        // Between day and night, when neither the sun nor the moon shines, the sky must not leave it darker than at midnight.
        _air.AmbientLightEnergy = 0.95f + 0.9f * (1f - (night ? moonUp : daylight)) + (night ? (0.55f + 0.22f * (mood.Thick - 1f)) * moonUp : 0f);
        _air.AmbientLightColor = Times(Dull(Ambient.At(daylight, low), gray * 0.6f), night ? mood.Shade.Lerp(Vector3.One * 1.05f, 0.7f * moonUp) : mood.Shade);
        // Dark ground under thick haze would be black at night, so there the sky helps more.
        // What fills the air takes over its color, and hides everything further away.
        float bright = 0.12f + 0.88f * (night ? 0.12f * moonUp : daylight);
        Color haze = Times(Dull(Fog.At(daylight, low), gray), mood.Haze), sand = new Color(0.82f, 0.62f, 0.40f) * bright, mist = new Color(0.78f, 0.82f, 0.84f) * bright,
            snow = new Color(0.60f, 0.67f, 0.76f) * bright, ash = new Color(0.27f, 0.24f, 0.24f) * bright + new Color(0.30f, 0.09f, 0.02f) * weather.Fire;
        haze = haze.Lerp(ash, weather.Ash).Lerp(sand, weather.Sand).Lerp(snow, weather.Frost).Lerp(mist, weather.Mist);
        _air.FogLightColor = haze with { A = 1f };
        // Each squared, so that it closes in slowly at first.
        _air.FogDensity = ClearHaze * mood.Thick + 0.004f * weather.Falling + 0.10f * weather.Sand * weather.Sand + 0.06f * weather.Mist * weather.Mist + 0.06f * weather.Frost * weather.Frost + 0.018f * weather.Ash * weather.Ash;
        _air.FogSkyAffect = Mathf.Clamp(weather.Sand + weather.Mist + weather.Frost + 0.85f * weather.Ash, 0f, 1f);
        _air.AmbientLightEnergy += 1.4f * Flare;
        if (_rays == null)
            return;
        static Color Lit(Color c, float energy) => c.SrgbToLinear() is var l ? new Color(l.R * energy, l.G * energy, l.B * energy) : default;
        _rays.Light = (night ? moon : sun, Lit(_light.LightColor, _light.LightEnergy), Lit(_air.AmbientLightColor, _air.AmbientLightEnergy), Lit(_air.FogLightColor, 1f), (night ? 0.5f * moonUp : daylight) * (1f - gray));
    }

    public override void _Ready()
    {
        AddChild(_light = new DirectionalLight3D
        {
            ShadowEnabled = true,
            ShadowBlur = 1.4f,
            DirectionalShadowMaxDistance = 180f,
        });
        AddChild(_world = new WorldEnvironment
        {
            Environment = _air = new Environment
            {
                BackgroundMode = Environment.BGMode.Sky,
                Sky = new Godot.Sky { SkyMaterial = _sky = Look.Material("sky", ("clouds", Art.Arts.Picture("sky-clouds")), ("moon_picture", Art.Arts.Picture("moon"))), RadianceSize = Godot.Sky.RadianceSizeEnum.Size128 },
                AmbientLightSource = Environment.AmbientSource.Color,
                TonemapMode = Environment.ToneMapper.Aces,
                TonemapExposure = 1.05f,
                TonemapWhite = 4f,
                FogEnabled = true,
                FogDensity = ClearHaze,
                FogAerialPerspective = 0.35f,
                FogSkyAffect = 0f,
                FogSunScatter = 0.12f,
                GlowEnabled = true,
                GlowIntensity = 0.35f,
                GlowBloom = 0.03f,
                SsaoRadius = 1.4f,
                SsaoIntensity = 1.2f,
                AdjustmentEnabled = true,
                AdjustmentSaturation = 1.12f,
            },
        });
        AddChild(_sea);
        Follow(Rays.On);
        AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(2f, 2f) }, MaterialOverride = _flare, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // The shader spreads it over the whole picture, wherever it is.
            ExtraCullMargin = 16384f, SortingOffset = 10000f,
        });
        (float Y, float Cover, Vector2 Drift)[] layers =
            [(-75, 0.46f, new(2.4f, 0.8f)), (-115, 0.50f, new(1.6f, 0.9f)), (-165, 0.58f, new(1.0f, 0.4f)), (-240, 0.72f, new(0.5f, 0.3f))];
        for (int i = 0; i < layers.Length; i++)
        {
            float deep = i / 3f;
            var material = Look.Material("cloud_sea", ("picture", Art.Arts.Picture("sky-billow")),
                ("cover", layers[i].Cover), ("drift", layers[i].Drift),
                ("crest", new Color(0.98f, 0.96f, 0.93f).Lerp(new Color(0.70f, 0.80f, 0.90f), deep)),
                ("trough", new Color(0.68f, 0.78f, 0.89f).Lerp(new Color(0.50f, 0.64f, 0.80f), deep)));
            _clouds.Add(material);
            _sea.AddChild(new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(9000, 9000), SubdivideWidth = 160, SubdivideDepth = 160 },
                Position = new Vector3(0, layers[i].Y, 0),
                MaterialOverride = material,
                SortingOffset = layers[i].Y * 10f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        SetTime(DayTime.Always);
    }

    public override void _Process(double delta)
    {
        if (Rays.On != (_rays != null))
            Follow(Rays.On);
        _light.ShadowEnabled = Settings.Shadows > 0;
        // The sea follows the viewer, so it never ends.
        if (GetViewport().GetCamera3D() is { } camera)
            _sea.Position = new Vector3(Mathf.Snapped(camera.GlobalPosition.X, 56.25f), 0, Mathf.Snapped(camera.GlobalPosition.Z, 56.25f));
    }
}
