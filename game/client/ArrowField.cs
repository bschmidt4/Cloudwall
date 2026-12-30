using System;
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

    private sealed class Heavy
    {
        public readonly CannonShots.Trail Trail = new();
        /// <summary>How far from its own way it is drawn, as ships are shown at a later moment than whatever flies.</summary>
        public System.Numerics.Vector3 Off;
        public ushort From;
        public bool Fired;
    }

    private readonly Dictionary<RemoteArrow, Heavy> _heavy = [];
    /// <summary>A cannonball or the bolt of a ballista leaves the barrel in what is seen, there and that way.</summary>
    public event Action<Vector3, Vector3, ShotLook>? Fired;
    /// <summary>One hits something solid.</summary>
    public event Action<Vector3, Vector3, ShotLook>? Hit;
    private static bool FromGun(ShotLook look) => look is ShotLook.Cannonball or ShotLook.Harpoon;

    /// <summary>The end of the bolt with this number, where the rope is tied to it, as long as it is seen in the air.</summary>
    public Vector3? TailOf(uint id)
    {
        foreach (var (arrow, view) in _views)
            if (arrow.Id == id && view.Visible)
                return view.Position + view.Basis.Z * ShipRope.Bolt;
        return null;
    }
    /// <summary>One falls into water.</summary>
    public event Action<Vector3>? Splashed;
    private float _passed;

    /// <summary>A faint line behind it, or nobody would see something so thin and fast.</summary>
    private static readonly StandardMaterial3D Trail = new()
    {
        AlbedoColor = new Color(1f, 1f, 1f, 0.3f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    public ArrowField() : this(null!) { }

    private static Material Stone => Arts.Stuff("iron", meters: 0.4f);

    private static Node3D Create(RemoteArrow arrow)
    {
        if (arrow.Look == ShotLook.Snow)
            return Snowball();
        if (arrow.Look != ShotLook.Orb)
            return Create(arrow.Look);
        var ball = new Node3D();
        ball.AddChild(new MeshInstance3D { Mesh = Blades.Of(arrow.Find) });
        if (arrow.Find.Deed != 0 || arrow.Find.Of.Glow > 0f)
            ball.AddChild(new OmniLight3D { LightColor = Blades.ColorOf(arrow.Find.Of.Color), OmniRange = 3f, LightEnergy = 0.8f });
        return ball;
    }

    /// <summary>With a few flakes that come off on the way.</summary>
    private static Node3D Snowball()
    {
        var ball = new Node3D();
        ball.AddChild(Arts.Model("snowball"));
        ball.AddChild(new CpuParticles3D
        {
            Amount = 14, Lifetime = 0.45, LocalCoords = false, Mesh = new SphereMesh { Radius = 0.014f, Height = 0.026f, RadialSegments = 4, Rings = 2, Material = SnowField.Powder() }, Spread = 180f, InitialVelocityMin = 0.1f, InitialVelocityMax = 0.6f,
            Gravity = new Vector3(0f, -4f, 0f), ScaleAmountMin = 0.4f, ScaleAmountMax = 1.2f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        return ball;
    }

    private static Node3D Create(ShotLook look)
    {
        if (look == ShotLook.Cannonball)
            return CannonShots.Ball();
        if (look == ShotLook.Harpoon)
            return Harpoons.Bolt();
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
            const float size = 0.03f, tail = 9f;
            node.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = size, Height = size * 2f, RadialSegments = 12, Rings = 6 }, MaterialOverride = Stone, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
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
    public void Draw(double tick, double placed, float delta)
    {
        _passed = delta;
        foreach (var arrow in session.Arrows)
        {
            if (!_views.TryGetValue(arrow, out var view) || _looks[arrow] != arrow.Look)
            {
                view?.QueueFree();
                if (view == null && arrow.Look is ShotLook.Arrow or ShotLook.FireArrow && tick - arrow.Flight.Birth < 15)
                    Sounds.At("bow-shot", arrow.Flight.From.ToGodot());
                AddChild(_views[arrow] = view = Create(arrow));
                _looks[arrow] = arrow.Look;
            }
            view.Visible = arrow.FliesAt(tick);
            if (!view.Visible)
                continue;
            var way = arrow.Flight.VelocityAt(tick).ToGodot();
            view.Position = FromGun(arrow.Look) ? Roll(arrow, view, tick, placed) : arrow.Shown(tick, placed, session.Frames).ToGodot();
            // The server ends its flight there, maybe before it has been drawn below the surface.
            if (!_wet.Contains(arrow) && Ripples.Pierce(view.Position - way * 0.03f, view.Position + way * 0.05f, FromGun(arrow.Look) ? 11f : 2f, FromGun(arrow.Look) ? 0.7f : 0.15f))
                _wet.Add(arrow);
            if (arrow.Look is ShotLook.Orb or ShotLook.Snow)
                // Rolls over forwards, the faster it flies
                view.Rotate((way with { Y = 0f }).LengthSquared() > 0.01f ? Vector3.Up.Cross(way with { Y = 0f }).Normalized() : Vector3.Right, Mathf.Min(way.Length() * 1.2f, 22f) * delta);
            else if (way.LengthSquared() > 0.01f)
                view.Basis = Basis.LookingAt(way, Mathf.Abs(way.Normalized().Y) > 0.99f ? Vector3.Right : Vector3.Up);
        }
        _gone.Clear();
        foreach (var arrow in _views.Keys)
            if (!Known(arrow))
                _gone.Add(arrow);
        foreach (var arrow in _gone)
        {
            _looks.Remove(arrow);
            _views.Remove(arrow, out var view);
            if (FromGun(arrow.Look))
                Finish(arrow, placed);
            _wet.Remove(arrow);
            view!.QueueFree();
        }
    }

    private Heavy Load(RemoteArrow arrow, double placed)
    {
        if (_heavy.TryGetValue(arrow, out var its))
            return its;
        _heavy[arrow] = its = new Heavy { From = session.Frames.FrameFor(arrow.Flight.From, 0, arrow.Flight.Birth) };
        its.Off = session.Frames.Carry(its.From, arrow.Flight.From, arrow.Flight.Birth, placed) - arrow.Flight.From;
        AddChild(its.Trail);
        return its;
    }

    /// <summary>Lets the barrel flash, unless the ball was on its way long before it came near.</summary>
    private void Leave(RemoteArrow arrow, Heavy its, double tick)
    {
        if (its.Fired)
            return;
        its.Fired = true;
        if (tick - arrow.Flight.Birth > 12)
            return;
        Vector3 mouth = (arrow.Flight.From + its.Off).ToGodot();
        if (arrow.Look == ShotLook.Cannonball)
            its.Trail.Add(mouth);
        var carried = session.Frames.Ship(its.From) is { } ship ? ship.PlacedAt(arrow.Flight.Birth, session.Frames).VelocityAt(arrow.Flight.From) : default;
        Fired?.Invoke(mouth, (arrow.Flight.Velocity - carried).ToGodot().Normalized(), arrow.Look);
    }

    /// <summary>Where to draw a cannonball: out of the barrel at first, as that is seen now, and on to where whatever it hits is seen.</summary>
    private Vector3 Roll(RemoteArrow arrow, Node3D view, double tick, double placed)
    {
        bool first = !_heavy.ContainsKey(arrow);
        var its = Load(arrow, placed);
        var way = arrow.Flight.At(tick);
        Leave(arrow, its, tick);
        if (!first)
            its.Off = System.Numerics.Vector3.Lerp(its.Off, arrow.Shown(tick, placed, session.Frames) - way, 1f - Mathf.Exp(-_passed * 5f));
        var at = (way + its.Off).ToGodot();
        view.Position = at;
        if (arrow.Look != ShotLook.Cannonball)
            return at;
        its.Trail.Add(at);
        CannonShots.Size(view, GetViewport().GetCamera3D()?.GlobalPosition ?? at);
        return at;
    }

    private void Finish(RemoteArrow arrow, double placed)
    {
        if (arrow.EndsAt is { } ends && IsInsideTree())
        {
            // From right in front of something it may never have been seen in the air.
            var its = Load(arrow, placed);
            Leave(arrow, its, ends);
            Vector3 at = arrow.Shown(ends, placed, session.Frames).ToGodot();
            if (arrow.Look == ShotLook.Cannonball)
                its.Trail.Add(at);
            if (arrow.End != ArrowEnd.Lost)
                Hit?.Invoke(at, arrow.Flight.VelocityAt(ends).ToGodot(), arrow.Look);
            else if (_wet.Contains(arrow))
                Splashed?.Invoke(at);
        }
        if (_heavy.Remove(arrow, out var old))
            old.Trail.Ended = true;
    }

    private bool Known(RemoteArrow arrow)
    {
        foreach (var other in session.Arrows)
            if (other == arrow)
                return true;
        return false;
    }
}
