using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws arrows in the air. Those that hit something become ordinary things lying around, or are gone.</summary>
public partial class ArrowField(ClientSession session) : Node3D
{
    private readonly Dictionary<RemoteArrow, Node3D> _views = [];
    private readonly List<RemoteArrow> _gone = [];

    private static readonly Material Wood = Look.Material("cloth", ("color", new Color(0.55f, 0.4f, 0.25f)));
    private static readonly Material Feather = Look.Material("cloth", ("color", new Color(0.79f, 0.33f, 0.23f)));
    /// <summary>A faint line behind it, or nobody would see something so thin and fast.</summary>
    private static readonly StandardMaterial3D Trail = new()
    {
        AlbedoColor = new Color(1f, 1f, 1f, 0.3f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    public ArrowField() : this(null!) { }

    private static readonly Material Stone = Look.Material("cloth", ("color", new Color(0.3f, 0.31f, 0.33f)));

    private static Node3D Create(ShotLook look)
    {
        var node = new Node3D();
        if (look == ShotLook.Fire)
        {
            foreach (var (size, back, color) in new[] { (0.2f, 0f, new Color(1f, 0.85f, 0.45f)), (0.15f, 0.25f, new Color(1f, 0.6f, 0.2f)), (0.1f, 0.5f, new Color(0.9f, 0.35f, 0.12f)) })
                node.AddChild(new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = size, Height = size * 2f, RadialSegments = 10, Rings = 5 }, Position = new Vector3(0f, 0f, back), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
                });
            node.AddChild(new OmniLight3D { LightColor = new Color(1f, 0.65f, 0.3f), OmniRange = 7f, LightEnergy = 2.5f });
            return node;
        }
        if (look != ShotLook.Arrow)
        {
            float size = look == ShotLook.Cannonball ? 0.14f : 0.03f;
            node.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = size, Height = size * 2f, RadialSegments = 12, Rings = 6 }, MaterialOverride = Stone, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            float tail = look == ShotLook.Cannonball ? 5f : 9f;
            node.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = size * 0.9f, BottomRadius = 0f, Height = tail, RadialSegments = 6 }, MaterialOverride = Trail, Position = new Vector3(0f, 0f, tail / 2f),
                RotationDegrees = new Vector3(-90f, 0f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            return node;
        }
        void Part(Mesh mesh, Material material, float z) =>
            node.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = new Vector3(0, 0, z), RotationDegrees = new Vector3(-90, 0, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        Part(new CylinderMesh { TopRadius = 0.014f, BottomRadius = 0.014f, Height = 0.8f, RadialSegments = 6 }, Wood, 0.4f);
        Part(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.035f, Height = 0.12f, RadialSegments = 4 }, Wood, 0f);
        Part(new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.05f, Height = 0.16f, RadialSegments = 4 }, Feather, 0.74f);
        Part(new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0f, Height = 2.4f, RadialSegments = 4 }, Trail, 2f);
        return node;
    }

    /// <param name="tick">The moment that everyone else is shown at.</param>
    /// <param name="placed">The moment that islands are shown at.</param>
    public void Draw(double tick, double placed)
    {
        foreach (var arrow in session.Arrows)
        {
            if (!_views.TryGetValue(arrow, out var view))
                AddChild(_views[arrow] = view = Create(arrow.Look));
            view.Visible = arrow.FliesAt(tick);
            if (!view.Visible)
                continue;
            var way = arrow.Flight.VelocityAt(tick).ToGodot();
            view.Position = arrow.Shown(tick, placed, session.Frames).ToGodot();
            if (way.LengthSquared() > 0.01f)
                view.Basis = Basis.LookingAt(way, Mathf.Abs(way.Normalized().Y) > 0.99f ? Vector3.Right : Vector3.Up);
        }
        _gone.Clear();
        foreach (var arrow in _views.Keys)
            if (!Known(arrow))
                _gone.Add(arrow);
        foreach (var arrow in _gone)
        {
            _views.Remove(arrow, out var view);
            view!.QueueFree();
        }
    }

    private bool Known(RemoteArrow arrow)
    {
        foreach (var other in session.Arrows)
            if (other == arrow)
                return true;
        return false;
    }
}
