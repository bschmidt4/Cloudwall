using System;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>What everything looks and sounds like while the camera is under water: far things fade into it, light from the waves plays on the bottom, and specks drift by.</summary>
public partial class Underwater(ClientSession session, Atmosphere atmosphere) : Node3D
{
    /// <summary>In the colors of the water itself, for clear water and for mud. How quickly each hides things.</summary>
    private static readonly Vector3 Clear = new(0.028f, 0.155f, 0.235f), Mud = new(0.075f, 0.095f, 0.030f);
    private const float ClearThick = 0.115f, MudThick = 0.30f;
    /// <summary>Whoever looks around in a cellar or cave below a lake is not in it.</summary>
    private const float InGround = 0.4f;

    private readonly ShaderMaterial _look = Look.Material("underwater");
    private MeshInstance3D _over = null!;
    private CpuParticles3D _specks = null!;

    public Underwater() : this(null!, null!) { }

    /// <summary>Whether the camera is under water now.</summary>
    public bool Is { get; private set; }

    public override void _Ready()
    {
        AddChild(_over = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(2f, 2f) }, MaterialOverride = _look, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 16384f, SortingOffset = 9000f, Visible = false,
        });
        var ramp = new Gradient();
        ramp.SetColor(0, new Color(1f, 1f, 1f, 0f));
        ramp.SetColor(1, new Color(1f, 1f, 1f, 0f));
        ramp.AddPoint(0.5f, Colors.White);
        AddChild(_specks = new CpuParticles3D
        {
            Amount = 70, Lifetime = 5.0, Preprocess = 4.0, LocalCoords = false, EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(5f, 3f, 5f), Direction = Vector3.Up, Spread = 180f,
            InitialVelocityMin = 0.03f, InitialVelocityMax = 0.18f, Gravity = new Vector3(0f, 0.02f, 0f), ScaleAmountMin = 0.4f, ScaleAmountMax = 1.2f, ColorRamp = ramp, Emitting = false, Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new QuadMesh
            {
                Size = Vector2.One * 0.018f,
                Material = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.75f, 0.92f, 0.90f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, VertexColorUseAsAlbedo = true,
                },
            },
        });
    }

    public override void _ExitTree() => Leave();

    /// <summary>How high the water is over a place in the world, or not a number, and whether it is muddy.</summary>
    private (float Surface, bool Mud) WaterOver(NVector3 at, double tick)
    {
        foreach (var frame in session.Frames.All)
        {
            var local = at - frame.PositionAt(tick);
            if (local.X * local.X + local.Z * local.Z > frame.Radius * frame.Radius || MathF.Abs(local.Y) > 200f)
                continue;
            var shape = IslandShape.Of(frame.ShapeSeed, frame.Radius);
            if (shape.WaterAt(local.X, local.Z, out _) is var top && local.Y < top + 1f && local.Y > shape.GroundAt(local.X, local.Z) - InGround)
                return (top + at.Y - local.Y, false);
        }
        if (session.Terrain?.Land is not { } land)
            return (float.NaN, false);
        float surface = land.WaterAt(at.X, at.Z, out _);
        return at.Y > land.SurfaceAt(at.X, at.Z) - InGround ? (surface, land.BiomeAt(Mathf.FloorToInt(at.X), Mathf.FloorToInt(at.Z)) == Biome.Swamp) : (float.NaN, false);
    }

    private void Leave()
    {
        Is = false;
        Retro.Wet = new Vector3(0f, 0f, 1f);
        Sounds.Sink(false);
    }

    /// <summary>Call once the camera is where it is for this picture.</summary>
    public void Draw(Camera3D camera, double tick)
    {
        Vector3 eye = camera.GlobalPosition;
        var (surface, muddy) = WaterOver(eye.ToShared(), tick);
        // The part of the picture that is closest to the camera decides where the edge of the water runs.
        var size = camera.GetViewport().GetVisibleRect().Size;
        float near = camera.Near, tall = near * MathF.Tan(Mathf.DegToRad(camera.Fov) / 2f), wide = tall * size.X / MathF.Max(size.Y, 1f);
        var turned = camera.GlobalBasis;
        float x = turned.X.Y * wide, y = turned.Y.Y * tall, middle = eye.Y - turned.Z.Y * near - surface;
        bool wet = !float.IsNaN(surface) && middle - MathF.Abs(x) - MathF.Abs(y) < 0f;
        _over.Visible = _specks.Visible = _specks.Emitting = wet;
        if (!wet)
        {
            if (Is || Retro.Wet.Z != 1f)
                Leave();
            return;
        }
        var line = new Vector3(2f * x, -2f * y, middle - x + y);
        Retro.Wet = line;
        if (middle < 0f != Is)
            Sounds.Sink(Is = middle < 0f);
        float light = atmosphere.Brightness.Y;
        _look.SetShaderParameter("line", line);
        _look.SetShaderParameter("surface", surface);
        _look.SetShaderParameter("light", light * (muddy ? 0.3f : 1f));
        _look.SetShaderParameter("tint", (muddy ? Mud : Clear) * light);
        _look.SetShaderParameter("thick", muddy ? MudThick : ClearThick);
        // Not above the surface
        _specks.GlobalPosition = eye with { Y = MathF.Min(eye.Y, surface - 3.2f) };
    }
}
