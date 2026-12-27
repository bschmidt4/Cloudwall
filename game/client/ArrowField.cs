using System.Collections.Generic;
using Cloudwall.Game.Client.Art;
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
    /// <summary>What each looked like when it was made. One that flies through a fire looks different from there on.</summary>
    private readonly Dictionary<RemoteArrow, ShotLook> _looks = [];
    /// <summary>Those that have gone through the surface of water already.</summary>
    private readonly HashSet<RemoteArrow> _wet = [];

    /// <summary>A faint line behind it, or nobody would see something so thin and fast.</summary>
    private static readonly StandardMaterial3D Trail = new()
    {
        AlbedoColor = new Color(1f, 1f, 1f, 0.3f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    public ArrowField() : this(null!) { }

    private static Material Stone => Arts.Stuff("iron", meters: 0.4f);

    private static Node3D Create(ShotLook look)
    {
        var node = new Node3D();
        if (look == ShotLook.Fire)
        {
            foreach (var (size, back) in new[] { (0.8f, 0f), (0.65f, 0.3f), (0.45f, 0.65f), (0.3f, 1f) })
                Burn(node, size, new Vector3(0f, -size * 0.35f, back));
            node.AddChild(Flames.Embers(10));
            node.AddChild(new OmniLight3D { LightColor = Flames.Light, OmniRange = 7f, LightEnergy = 2.5f });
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
        var arrow = Arts.Model("arrow", new Vector3(0, 0, 0.4f));
        arrow.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        node.AddChild(arrow);
        if (look == ShotLook.FireArrow)
        {
            foreach (var (size, back) in new[] { (0.42f, -0.35f), (0.34f, -0.1f), (0.24f, 0.15f) })
                Burn(node, size, new Vector3(0f, -size * 0.3f, back));
            node.AddChild(Flames.Embers(6));
            node.AddChild(new OmniLight3D { LightColor = Flames.Light, OmniRange = 5f, LightEnergy = 1.6f });
            return node;
        }
        node.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0f, Height = 2.4f, RadialSegments = 4 }, MaterialOverride = Trail, Position = new Vector3(0, 0, 2f), RotationDegrees = new Vector3(-90, 0, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        return node;
    }

    private static void Burn(Node3D to, float size, Vector3 at)
    {
        var flame = Flames.Flame(size, size * 0.8f);
        flame.Position = at;
        to.AddChild(flame);
    }

    /// <param name="tick">The moment that everyone else is shown at.</param>
    /// <param name="placed">The moment that islands are shown at.</param>
    public void Draw(double tick, double placed)
    {
        foreach (var arrow in session.Arrows)
        {
            if (!_views.TryGetValue(arrow, out var view) || _looks[arrow] != arrow.Look)
            {
                view?.QueueFree();
                AddChild(_views[arrow] = view = Create(arrow.Look));
                _looks[arrow] = arrow.Look;
            }
            view.Visible = arrow.FliesAt(tick);
            if (!view.Visible)
                continue;
            var way = arrow.Flight.VelocityAt(tick).ToGodot();
            view.Position = arrow.Shown(tick, placed, session.Frames).ToGodot();
            // The server ends its flight there, maybe before it has been drawn below the surface.
            if (!_wet.Contains(arrow) && Ripples.Pierce(view.Position - way * 0.03f, view.Position + way * 0.05f, arrow.Look == ShotLook.Cannonball ? 11f : 2f, arrow.Look == ShotLook.Cannonball ? 0.7f : 0.15f))
                _wet.Add(arrow);
            if (way.LengthSquared() > 0.01f)
                view.Basis = Basis.LookingAt(way, Mathf.Abs(way.Normalized().Y) > 0.99f ? Vector3.Right : Vector3.Up);
        }
        _gone.Clear();
        foreach (var arrow in _views.Keys)
            if (!Known(arrow))
                _gone.Add(arrow);
        foreach (var arrow in _gone)
        {
            _wet.Remove(arrow);
            _looks.Remove(arrow);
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
