using System.Collections.Generic;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// An animal that flies, and no two are alike. Its feet are at its origin, and it looks along -Z. It beats its wings harder the faster it
/// climbs, and folds them on the ground.
/// </summary>
public partial class FlyerModel : Node3D
{
    /// <summary>How high its back is above its feet, for one of usual size.</summary>
    public const float Back = 1.12f;
    /// <summary>How long a wing is, how broad, and where along it it bends.</summary>
    private const float Span = 3.1f, Broad = 1.57f, Bend = 0.46f;
    private static readonly Dictionary<(float, float), Mesh> Feathers = [];
    private static Material? _skin;

    private readonly Node3D _body = new(), _tail = new() { Position = new Vector3(0, 0.82f, 0.42f) };
    private readonly Node3D[] _wings = new Node3D[2], _tips = new Node3D[2];
    private readonly Node3D _crest = new();
    private readonly MeshInstance3D _whole = null!;
    private float _beat, _strength = 1f, _folded, _walked, _roll, _pitch, _facing;
    private Vector3? _last;
    private Vector3 _speed;

    /// <summary>Where its neck begins: how high, how far along, and over what length it bends.</summary>
    private static readonly Vector3 Neck = new(1f, -0.2f, 0.25f);

    public FlyerModel() : this(new FlyerKind(1), false) { }

    /// <summary>Part of a wing, spread out to the right from where it begins, with its front edge ahead.</summary>
    private static Mesh Wing(float from, float to)
    {
        if (Feathers.TryGetValue((from, to), out var known))
            return known;
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (u, v) in new[] { (from, 0f), (to, 0f), (to, 1f), (from, 0f), (to, 1f), (from, 1f) })
        {
            tool.SetNormal(Vector3.Up);
            tool.SetUV(new Vector2(u, v));
            // Hollow below
            tool.AddVertex(new Vector3((u - from) * Span, -0.12f * v * v, (v - 0.3f) * Broad));
        }
        return Feathers[(from, to)] = tool.Commit();
    }

    /// <summary>A flat picture that lies on its back and reaches from its top edge to +Z.</summary>
    private static Mesh Flat(float wide, float length) => new PlaneMesh { Size = new Vector2(wide, length), CenterOffset = new Vector3(0, 0, length / 2f) };

    /// <param name="saddle">Whether it belongs to someone.</param>
    public FlyerModel(FlyerKind kind, bool saddle)
    {
        static MeshInstance3D Part(Node3D to, Mesh mesh, string picture, Color tint, Vector3 at = default, Vector3 degrees = default, Vector3? scale = null)
        {
            var part = new MeshInstance3D { Mesh = mesh, MaterialOverride = Arts.Painted(picture, picture is "wing" or "tail" ? "card" : "model"), Position = at, RotationDegrees = degrees, Scale = scale ?? Vector3.One };
            part.SetInstanceShaderParameter("tint", tint);
            to.AddChild(part);
            return part;
        }
        Color hide = Color.FromHsv(kind.Hue, 0.55f, 0.65f + 0.35f * kind.Bright).Lightened(0.1f), wing = Color.FromHsv(kind.WingHue, 0.6f, 1f - 0.3f * kind.Bright).Lightened(0.1f), marks = wing.Darkened(0.55f), horn = new(1f, 0.8f, 0.4f);
        // Not its own scale, which whoever places it would overwrite
        var sized = new Node3D { Scale = Vector3.One * kind.Size };
        AddChild(sized);
        sized.AddChild(_body);
        var mesh = Arts.Mesh("flyer");
        _skin ??= Look.Material("beast", ("picture", ((ShaderMaterial)mesh.SurfaceGetMaterial(0)).GetShaderParameter("picture")), ("neck", Neck), ("hip", 0.55f), ("apart", 0f), ("pairs", 9f), ("tail", 50f));
        _body.AddChild(_whole = new MeshInstance3D { Mesh = mesh, MaterialOverride = _skin, ExtraCullMargin = 0.5f });
        _whole.SetInstanceShaderParameter("tint", hide);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            // The left one is the right one seen in a mirror.
            var root = _wings[i] = new Node3D { Position = new Vector3(side * 0.14f, 1.02f, 0f) };
            _body.AddChild(root);
            Part(root, Wing(0f, Bend), "wing", kind.Pattern == 2 ? marks : wing, scale: new Vector3(side, 1f, 1f));
            var tip = _tips[i] = new Node3D { Position = new Vector3(side * Span * Bend, 0, 0) };
            root.AddChild(tip);
            Part(tip, Wing(Bend, 1f), "wing", kind.Pattern == 1 ? marks : wing, scale: new Vector3(side, 1f, 1f));
        }
        _body.AddChild(_crest);
        switch (kind.Crest)
        {
            case 0:
                foreach (float side in new[] { -1f, 1f })
                    Part(_crest, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.035f, Height = 0.32f, RadialSegments = 5, Rings = 1 }, "bark-palm", horn, new Vector3(side * 0.07f, 1.62f, -0.32f), new Vector3(38, 0, side * -16));
                break;
            case 1:
                Part(_crest, Flat(0.34f, 0.42f), "tail", wing, new Vector3(0, 1.5f, -0.4f), new Vector3(-55, 0, 90));
                break;
            default:
                foreach (float side in new[] { -1f, 1f })
                    Part(_crest, Flat(0.2f, 0.45f), "tail", wing, new Vector3(side * 0.08f, 1.5f, -0.35f), new Vector3(-30, side * 25, 0));
                break;
        }
        _body.AddChild(_tail);
        switch (kind.Tail)
        {
            case 0:
                Part(_tail, Flat(1.3f, 1.3f), "tail", wing);
                break;
            case 1:
                foreach (float side in new[] { -1f, 1f })
                    Part(_tail, Flat(0.42f, 1.9f), "tail", side < 0f ? wing : wing.Darkened(0.12f), new Vector3(side * 0.1f, side * 0.01f, 0), new Vector3(0, side * 10f, 0));
                break;
            default:
                Part(_tail, new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.11f, Height = 1.2f, RadialSegments = 6, Rings = 1 }, "wear-hide", hide, new Vector3(0, 0, 0.55f), new Vector3(90, 0, 0));
                Part(_tail, Flat(0.75f, 0.7f), "tail", wing, new Vector3(0, 0, 0.95f));
                break;
        }
        if (saddle)
            _body.AddChild(Arts.Model("saddle", new Vector3(0, Back - 0.62f, 0.12f), scale: 0.6f));
    }

    public void Flash(float flash) => _whole.SetInstanceShaderParameter("flash", flash);

    /// <param name="stands">Whether it is on the ground.</param>
    /// <param name="fights">Whether it tries to throw someone off.</param>
    public void Step(float delta, bool stands, bool fights = false)
    {
        Vector3 at = GlobalPosition;
        Vector3 moved = _last is { } last ? at - last : default;
        _last = at;
        if (delta <= 0f)
            return;
        // Someone who was sent elsewhere didn't fly there.
        if (moved.Length() < 4f)
            _speed = _speed.Lerp(moved / delta, Mathf.Min(1f, delta * 6f));
        float flat = new Vector2(_speed.X, _speed.Z).Length(), facing = GlobalRotation.Y, soft = Mathf.Min(1f, delta * 5f);
        float turning = Mathf.Wrap(facing - _facing, -Mathf.Pi, Mathf.Pi) / delta;
        _facing = facing;
        _folded = Mathf.MoveToward(_folded, stands ? 1f : 0f, delta * 3f);
        // It hangs in the air with strong beats, and sinks on still wings.
        float wish = fights ? 1.5f : _speed.Y < -1.5f ? 0.1f : Mathf.Clamp(0.45f + _speed.Y * 0.16f + (flat < 4f ? 0.35f : 0f), 0.25f, 1.2f);
        _strength = Mathf.Lerp(_strength, wish, Mathf.Min(1f, delta * 3f));
        _beat += delta * (4f + 7f * _strength);
        float up = Mathf.Sin(_beat) * 0.62f * _strength, late = Mathf.Sin(_beat - 0.9f) * 0.55f * _strength;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _wings[i].Rotation = new Vector3(0, side * -1.2f * _folded, side * Mathf.Lerp(up + 0.1f, -0.28f, _folded));
            _tips[i].Rotation = new Vector3(0, side * -0.25f * _folded, side * Mathf.Lerp(late, -0.1f, _folded));
        }
        _walked = (_walked + flat * delta * 3.2f) % Mathf.Tau;
        // Its legs are drawn up behind it in the air.
        _whole.SetInstanceShaderParameter("gait", new Vector3(_walked, Mathf.Min(0.6f, flat * 0.2f) * _folded, 1.2f * (1f - _folded)));
        _roll = Mathf.Lerp(_roll, stands ? 0f : fights ? Mathf.Sin(_beat * 0.7f) * 0.5f : Mathf.Clamp(turning * 0.45f, -0.6f, 0.6f), soft);
        _pitch = Mathf.Lerp(_pitch, stands ? 0f : Mathf.Clamp(_speed.Y * 0.05f, -0.45f, 0.4f) - Mathf.Min(0.12f, flat * 0.006f), soft);
        _body.Rotation = new Vector3(_pitch, 0, _roll);
        _body.Position = new Vector3(0, stands ? 0f : -up * 0.12f, 0);
        double time = Time.GetTicksMsec() / 1000.0 + GetInstanceId() % 97;
        float up01 = Mathf.Lerp(-0.45f, 0f, _folded) - _pitch * 0.6f, aside = _folded * (float)Mathf.Sin(time * 0.6) * 0.5f;
        _whole.SetInstanceShaderParameter("nod", new Vector2(up01, aside));
        var turned = new Basis(Vector3.Up, aside) * new Basis(Vector3.Right, up01);
        var from = new Vector3(0, Neck.X, Neck.Y);
        _crest.Transform = new Transform3D(turned, from - turned * from);
        _tail.Rotation = new Vector3(_pitch * -0.5f - 0.05f, (float)Mathf.Sin(time * 1.7) * 0.08f, 0);
    }
}
