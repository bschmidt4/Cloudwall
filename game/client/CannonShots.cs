using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What a cannonball looks like: glowing hot, with a trail of smoke that hangs in the air behind it for a while.</summary>
public static partial class CannonShots
{
    private static readonly GradientTexture2D Round = new()
    {
        Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(0.5f, 0f),
        Gradient = new Gradient { Offsets = [0f, 0.25f, 0.6f, 1f], Colors = [new Color(1f, 0.97f, 0.8f), new Color(1f, 0.75f, 0.2f, 0.95f), new Color(1f, 0.35f, 0.05f, 0.5f), new Color(0.95f, 0.2f, 0f, 0f)] },
    };

    private static MeshInstance3D Glow(float size, float strong) => new()
    {
        Mesh = new QuadMesh { Size = Vector2.One * size }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        MaterialOverride = new StandardMaterial3D
        {
            AlbedoTexture = Round, AlbedoColor = new Color(1f, 1f, 1f, strong), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, BillboardKeepScale = true, DisableFog = true, RenderPriority = 2,
        },
    };

    /// <summary>How much larger something is drawn that is this far away, so that a shot can be followed all the way.</summary>
    public static float Grown(float away, float from) => Mathf.Clamp(away / from, 1f, 5f);

    public static void Size(Node3D ball, Vector3 eye)
    {
        float grown = Grown(eye.DistanceTo(ball.GlobalPosition), 24f);
        foreach (var part in ball.GetChildren())
            if (part is MeshInstance3D mesh)
                mesh.Scale = Vector3.One * grown;
    }

    public static Node3D Ball()
    {
        var ball = new Node3D();
        ball.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.26f, Height = 0.52f, RadialSegments = 14, Rings = 7 }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.13f, 0.13f), EmissionEnabled = true, Emission = new Color(1f, 0.35f, 0.08f), EmissionEnergyMultiplier = 0.5f, Roughness = 0.6f },
        });
        ball.AddChild(Glow(2.4f, 0.95f));
        ball.AddChild(new OmniLight3D { LightColor = Scenery.Flames.Light, OmniRange = 9f, LightEnergy = 2.5f });
        return ball;
    }

    /// <summary>A ball of light that swells and is gone within a moment.</summary>
    public static void Pop(Node3D to, Vector3 at, float size, float seconds)
    {
        var pop = Glow(1f, 1f);
        pop.Position = at;
        pop.Scale = Vector3.One * size * 0.35f;
        to.AddChild(pop);
        var tween = pop.CreateTween().SetParallel();
        tween.TweenProperty(pop, "scale", Vector3.One * size, seconds).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(pop.MaterialOverride, "albedo_color:a", 0f, seconds).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Quad);
        tween.Chain().TweenCallback(Callable.From(pop.QueueFree));
    }

    /// <summary>The smoke behind a ball: a ribbon that always shows its broad side, gets wider and fades.</summary>
    public partial class Trail : MeshInstance3D
    {
        private const float Lasts = 2f, Hot = 0.35f;
        private readonly List<(Vector3 At, float Since)> _points = [];
        private readonly ImmediateMesh _strip = new();
        private float _time;
        public bool Ended { get; set; }

        public Trail()
        {
            Mesh = _strip;
            CastShadow = ShadowCastingSetting.Off;
            MaterialOverride = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };
        }

        public void Add(Vector3 at) => _points.Add((at, _time));

        public override void _Process(double delta)
        {
            _time += (float)delta;
            _points.RemoveAll(p => _time - p.Since > Lasts);
            _strip.ClearSurfaces();
            if (_points.Count < 2)
            {
                if (Ended)
                    QueueFree();
                return;
            }
            Vector3 eye = GetViewport().GetCamera3D()?.GlobalPosition ?? default;
            _strip.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
            for (int i = 0; i < _points.Count; i++)
            {
                var (at, since) = _points[i];
                float age = _time - since, old = age / Lasts;
                Vector3 along = _points[Mathf.Min(i + 1, _points.Count - 1)].At - _points[Mathf.Max(i - 1, 0)].At, side = along.Cross(eye - at).Normalized();
                float wide = Mathf.Lerp(0.24f, 0.95f, Mathf.Sqrt(old)) * Grown(eye.DistanceTo(at), 35f)
                    // Narrow right beside whoever fired it
                    * Mathf.Clamp(eye.DistanceTo(at) / 16f, 0.12f, 1f);
                var color = new Color(1f, 0.55f, 0.1f, 1f).Lerp(new Color(0.3f, 0.27f, 0.28f, 0.75f), Mathf.Min(1f, age / Hot));
                color.A *= 1f - old;
                foreach (int way in new[] { -1, 1 })
                {
                    _strip.SurfaceSetColor(color);
                    _strip.SurfaceAddVertex(at + side * wide * way + Vector3.Up * age * 0.35f);
                }
            }
            _strip.SurfaceEnd();
        }
    }

    /// <summary>Flames that no smoke hides.</summary>
    private static QuadMesh Bright(float tall)
    {
        var flames = ChargeField.Flames(tall);
        flames.Material.RenderPriority = 1;
        return flames;
    }

    /// <summary>Dark smoke, which stands out from a bright sky.</summary>
    private static QuadMesh Soot(float radius)
    {
        var puff = ChargeField.Smoke(radius);
        ((StandardMaterial3D)puff.Material).AlbedoColor = new Color(0.36f, 0.31f, 0.3f, 0.85f);
        return puff;
    }

    private static BoxMesh Bits(float size, string picture, Color color) => new() { Size = new Vector3(size * 2.2f, size * 0.6f, size), Material = Arts.Stuff(picture, color, 0.3f) };

    /// <summary>Fire and smoke out of the mouth of a barrel.</summary>
    internal static void Fire(ChargeField effects, Vector3 at, Vector3 way)
    {
        effects.Flash(at + way * 0.6f, 20f, 12f);
        Pop(effects, at + way * 0.5f, 3.6f, 0.22f);
        effects.Burst(at, 26, 0.28, 3f, 13f, 0f, ChargeField.Flames(0.8f), way, 16f);
        // Thrown to all sides and soon gone, or whoever fired it would see nothing of where the ball goes.
        effects.Burst(at, 30, 0.9, 1f, 7f, 1.5f, ChargeField.Smoke(0.36f), way, 60f, fades: true);
    }

    /// <summary>Where a ball hits something solid.</summary>
    /// <param name="wood">Whether that was built, rather than ground or rock.</param>
    internal static void Hit(ChargeField effects, Vector3 at, Vector3 way, float away, bool wood)
    {
        float grown = Mathf.Min(3f, Grown(away, 35f));
        // Back towards where it came from, or most of it would be inside of what it hit.
        Vector3 back = -way.Normalized(), place = at + back * 0.9f, up = (back + Vector3.Up * 0.7f).Normalized();
        effects.Flash(place + back, 30f, 18f);
        Pop(effects, place, 9f * grown, 0.45f);
        effects.Burst(place, 60, 0.8, 3f * grown, 9f * grown, -3f, Bright(1.9f * grown), up, 80f, fades: true);
        effects.Burst(place, 45, 1.7, 5f, 14f, -14f, Bits(0.13f * Mathf.Sqrt(grown), "planks", wood ? new Color(1.1f, 0.9f, 0.7f) : new Color(0.5f, 0.42f, 0.36f)), up, 65f);
        effects.Burst(place, 60, 0.7, 6f, 18f, -9f, ChargeField.Glowing(0.07f * grown, new Color(1f, 0.8f, 0.35f)), up, 75f);
        effects.Burst(place, 40, 3f, 0.8f, 4.5f * grown, 1.2f, Soot(1.1f * grown), up, 85f, fades: true);
    }

    /// <summary>A column of water where one falls into it.</summary>
    internal static void Splash(ChargeField effects, Vector3 at, float away)
    {
        float grown = Mathf.Min(3f, Grown(away, 50f));
        effects.Burst(at, 70, 1.6, 4f, 13f, -12f, ChargeField.Glowing(0.14f * grown, new Color(0.88f, 0.96f, 1f)), Vector3.Up, 14f);
        effects.Burst(at, 24, 1.2, 1f, 5f, -4f, ChargeField.Smoke(0.6f * grown), Vector3.Up, 35f);
    }
}
