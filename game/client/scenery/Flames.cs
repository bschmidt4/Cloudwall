using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Everything that burns looks the same: tongues of flame, embers and smoke. See flame.gdshader and sparks.gdshader.</summary>
public static class Flames
{
    /// <summary>The light of fire.</summary>
    public static readonly Color Light = new(1f, 0.56f, 0.24f);

    private static readonly Lazy<QuadMesh> Card = new(() => new QuadMesh { Size = Vector2.One });
    private static readonly Lazy<ShaderMaterial> One = new(() => Look.Material("flame")), All = new(() => Look.Material("flame", ("many", true)));
    private static ShaderMaterial? _embers, _smoke, _manyEmbers, _manySmoke;

    private static ShaderMaterial Embers(bool many) => (many ? ref _manyEmbers : ref _embers) ??= Look.Material("sparks", ("many", many));

    private static ShaderMaterial Smoke(bool many) => (many ? ref _manySmoke : ref _smoke) ??= Look.Material("sparks", ("many", many), ("smoke", true), ("rise", many ? 6f : 3f), ("apart", many ? 0.8f : 0.12f), ("size", many ? 0.85f : 0.3f), ("pace", 0.28f));

    /// <summary>A flame that stands where it is put, always seen from its front.</summary>
    public static MeshInstance3D Flame(float tall, float? wide = null)
    {
        var flame = new MeshInstance3D { Mesh = Card.Value, MaterialOverride = One.Value, Scale = new Vector3(wide ?? tall * 0.75f, tall, 1f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = tall };
        Tell(flame, 1f);
        return flame;
    }

    /// <param name="strong">From 0 to 1.</param>
    /// <param name="wind">Which way it leans, and how far.</param>
    public static void Tell(GeometryInstance3D flame, float strong, Vector2 wind = default)
    {
        // Always the same for each, or a flame would jump when it is told anew.
        float own = flame.GetInstanceId() % 997 / 997f;
        flame.SetInstanceShaderParameter("own", new Vector4(own, strong, wind.X, wind.Y));
    }

    public static MeshInstance3D Embers(int count, bool smoke = false) => new()
    {
        Mesh = Bits(count), MaterialOverride = smoke ? Smoke(many: false) : Embers(many: false), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 4f,
    };

    /// <summary>Pale streaks that rise in hot air and fade, to be seen from close by. They show where a glider is carried up.</summary>
    /// <param name="rides">Whether they belong to something that moves.</param>
    public static CpuParticles3D Rising(float radius, int amount, float speed, bool rides)
    {
        _fades ??= Fades();
        return new CpuParticles3D
        {
            Mesh = _streak ??= new QuadMesh
            {
                Size = new Vector2(0.035f, 1.5f),
                Material = new StandardMaterial3D
                {
                    AlbedoColor = new Color(1f, 0.93f, 0.82f, 0.24f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.FixedY, BillboardKeepScale = true, DistanceFadeMode = BaseMaterial3D.DistanceFadeModeEnum.PixelAlpha, DistanceFadeMinDistance = 1f, DistanceFadeMaxDistance = 3f,
                },
            },
            Amount = amount, Lifetime = RisesFor, ColorRamp = _fades, EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(radius, 0.3f, radius), Direction = Vector3.Up, Spread = 2f,
            Gravity = Vector3.Zero, InitialVelocityMin = speed * 0.7f, InitialVelocityMax = speed, ScaleAmountMin = 0.5f, ScaleAmountMax = 1.1f, LocalCoords = rides, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    /// <summary>For how many seconds a streak rises.</summary>
    public const float RisesFor = 2.2f;
    private static QuadMesh? _streak;
    private static Gradient? _fades;

    private static Gradient Fades()
    {
        var ramp = new Gradient();
        ramp.SetColor(0, new Color(1f, 1f, 1f, 0f));
        ramp.SetColor(1, new Color(1f, 1f, 1f, 0f));
        ramp.AddPoint(0.25f, Colors.White);
        ramp.AddPoint(0.6f, new Color(1f, 1f, 1f, 0.7f));
        return ramp;
    }

    /// <summary>A crowd of flames, embers or puffs of smoke. Each has a transform, and as custom data what <see cref="Tell"/> says about one.</summary>
    public enum Kind { Flame, Ember, Smoke }

    public static MultiMeshInstance3D Many(Kind kind) => new()
    {
        Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = kind switch { Kind.Flame => Card.Value, Kind.Ember => Bits(4), _ => Bits(2) } },
        MaterialOverride = kind switch { Kind.Flame => All.Value, Kind.Ember => Embers(many: true), _ => Smoke(many: true) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 8f,
    };

    private static readonly Dictionary<int, ArrayMesh> Made = [];

    /// <summary>A mesh of small cards that all lie in one place. The shader puts each where it belongs.</summary>
    private static ArrayMesh Bits(int count)
    {
        if (Made.TryGetValue(count, out var made))
            return made;
        var (points, uv, which, corners) = (new Vector3[count * 4], new Vector2[count * 4], new Vector2[count * 4], new int[count * 6]);
        for (int i = 0; i < count; i++)
        {
            for (int c = 0; c < 4; c++)
            {
                uv[i * 4 + c] = new Vector2(c & 1, c >> 1);
                which[i * 4 + c] = new Vector2(i, 0f);
                points[i * 4 + c] = new Vector3((c & 1) - 0.5f, (c >> 1) - 0.5f, 0f);
            }
            int[] both = [0, 1, 2, 2, 1, 3];
            for (int c = 0; c < 6; c++)
                corners[i * 6 + c] = i * 4 + both[c];
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points;
        arrays[(int)Mesh.ArrayType.TexUV] = uv;
        arrays[(int)Mesh.ArrayType.TexUV2] = which;
        arrays[(int)Mesh.ArrayType.Index] = corners;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return Made[count] = mesh;
    }
}
