using System;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>The cloud, fog or blowing sand over an island whose weather never ends, as it is seen from outside. Whoever is there sees the usual weather as well.</summary>
public partial class OwnSky : Node3D
{
    private static readonly Mesh Ball = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 16, Rings = 9 };

    public OwnSky() { }

    public OwnSky(IslandShape shape, SkyKind kind)
    {
        var sky = SkyState.Of(kind);
        bool snows = shape.Wonders.Snows;
        float radius = shape.Radius * 1.05f, area = MathF.PI * radius * radius;
        var random = new Random((int)shape.Seed);
        bool low = sky.Mist > 0f || sky.Sand > 0f;
        var tint = kind switch
        {
            SkyKind.Storm => new Color(0.36f, 0.38f, 0.45f), SkyKind.Ash => new Color(0.30f, 0.27f, 0.26f), SkyKind.Eruption => new Color(0.36f, 0.22f, 0.18f),
            SkyKind.Fog => new Color(0.93f, 0.95f, 0.97f), SkyKind.Sandstorm => new Color(0.86f, 0.68f, 0.45f), _ => snows ? new Color(0.84f, 0.88f, 0.94f) : new Color(0.55f, 0.59f, 0.67f),
        };
        var look = Look.Material("own_cloud", ("picture", Arts.Picture("sky-billow")), ("tint", tint), ("dense", low ? 0.4f : 0.93f), ("low", low ? 1f : 0f), ("drift", sky.Wind > 0.9f ? 0.12f : 0.02f));
        // High above every roof and tree
        float up = shape.Highest + (shape.Town == null ? 27f : 14f);
        float each = Math.Clamp(radius * (low ? 0.15f : 0.2f), 8f, 36f);
        int count = Math.Clamp((int)(area / (each * each) * (low ? 1.1f : 1.5f)), 6, 110);
        for (int i = 0; i < count; i++)
        {
            float away = MathF.Sqrt((i + 0.5f) / count) * (radius - each * 0.6f), turn = i * 2.39996f, size = each * (0.8f + 0.5f * random.NextSingle());
            float above = low ? size * 0.15f : up + random.NextSingle() * each * 0.35f;
            var at = new Vector3(MathF.Cos(turn) * away, above, MathF.Sin(turn) * away);
            // What lies low follows the ground.
            if (low)
            {
                float ground = shape.GroundAt(at.X, at.Z);
                if (float.IsNaN(ground))
                    continue;
                at.Y += ground;
            }
            AddChild(new MeshInstance3D { Mesh = Ball, MaterialOverride = look, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = at, Scale = new Vector3(size, size * (low ? 0.45f : 0.5f), size) });
        }
        if (sky.Falling > 0f || sky.Ash > 0f)
        {
            bool flakes = snows || sky.Ash > 0f;
            int drops = Math.Clamp((int)(area * (flakes ? 0.8f : 0.7f) * (0.5f + sky.Falling)), 400, 7000);
            var mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, InstanceCount = drops };
            mesh.Mesh = new QuadMesh
            {
                Size = Vector2.One,
                Material = Look.Material("own_fall", ("radius", radius - 3f), ("top", up), ("bottom", -14f), ("snow", flakes ? 1f : 0f), ("dense", flakes ? 0.9f : 0.3f),
                    ("tint", sky.Ash > 0f ? new Color(0.36f, 0.34f, 0.34f) : flakes ? new Color(0.95f, 0.97f, 1f) : new Color(0.78f, 0.85f, 0.93f)),
                    ("speed", flakes ? new Vector3(0f, -1.8f - sky.Wind, 0f) : new Vector3(5f * sky.Wind, -13f, 2.2f * sky.Wind))),
            };
            for (int i = 0; i < drops; i++)
            {
                mesh.SetInstanceTransform(i, Transform3D.Identity);
                mesh.SetInstanceCustomData(i, new Color(random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle()));
            }
            AddChild(new MultiMeshInstance3D
            {
                Multimesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new Vector3(-radius, -14f, -radius), new Vector3(radius * 2f, up + 14f, radius * 2f)),
            });
        }
    }
}
