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
    /// <summary>How long a wing is, and how broad.</summary>
    private const float Span = 3.1f, Broad = 1.57f;
    private static Mesh? _feathers;
    private static Material? _skin, _plumage;

    private readonly Node3D _body = new(), _tail = new() { Position = new Vector3(0, 0.82f, 0.42f) };
    private readonly MeshInstance3D[] _wings = new MeshInstance3D[2];
    private readonly Node3D _crest = new();
    private readonly MeshInstance3D _whole = null!;
    private float _beat, _strength = 1f, _folded, _walked, _roll, _pitch, _facing;
    private Vector3? _last;
    /// <summary>Where its head is and where it goes: up, to the left, and tilted. And for how long it still holds that.</summary>
    private Vector3 _head, _looks;
    private float _holds = 1f;
    private readonly System.Random _whims = new();
    private Vector3 _speed;

    /// <summary>Where its neck begins: how high, how far along, and over what length it bends.</summary>
    private static readonly Vector3 Neck = new(1f, -0.2f, 0.25f);

    public FlyerModel() : this(new FlyerKind(1), false) { }

    /// <summary>A wing in one piece, which its shader bends and folds.</summary>
    private static Mesh Wing()
    {
        if (_feathers != null)
            return _feathers;
        const int along = 16, across = 5;
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < along; i++)
            for (int k = 0; k < across; k++)
                foreach (var (x, y) in new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) })
                {
                    float u = (i + x) / (float)along, v = (k + y) / (float)across;
                    tool.SetNormal(Vector3.Up);
                    tool.SetUV(new Vector2(u, v));
                    tool.AddVertex(new Vector3(u * Span, 1f, (v - 0.3f) * Broad));
                }
        return _feathers = tool.Commit();
    }

    /// <summary>A flat picture that lies on its back and reaches from its top edge to +Z.</summary>
    private static Mesh Flat(float wide, float length) => new PlaneMesh { Size = new Vector2(wide, length), CenterOffset = new Vector3(0, 0, length / 2f) };

    /// <param name="saddle">Whether it belongs to someone.</param>
    public FlyerModel(FlyerKind kind, bool saddle)
    {
        static MeshInstance3D Part(Node3D to, Mesh mesh, string picture, Color tint, Vector3 at = default, Vector3 degrees = default, Vector3? scale = null)
        {
            var part = new MeshInstance3D { Mesh = mesh, MaterialOverride = Arts.Painted(picture, picture == "tail" ? "card" : "model"), Position = at, RotationDegrees = degrees, Scale = scale ?? Vector3.One };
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
        _skin ??= Look.Material("beast", ("picture", ((ShaderMaterial)mesh.SurfaceGetMaterial(0)).GetShaderParameter("picture")), ("neck", Neck), ("hip", 0.55f), ("apart", 0f), ("pairs", 9f), ("tail", 50f), ("slim", 0.24f));
        _body.AddChild(_whole = new MeshInstance3D { Mesh = mesh, MaterialOverride = _skin, ExtraCullMargin = 0.5f });
        _whole.SetInstanceShaderParameter("tint", hide);
        for (int i = 0; i < 2; i++)
        {
            _wings[i] = new MeshInstance3D { Mesh = Wing(), MaterialOverride = _plumage ??= Look.Material("wing", ("picture", Arts.Picture("wing")), ("span", Span), ("broad", Broad)), ExtraCullMargin = Span * 2f };
            _wings[i].AddToGroup(RayScene.Bends);
            _wings[i].SetInstanceShaderParameter("tint", kind.Pattern == 2 ? marks : wing);
            _wings[i].SetInstanceShaderParameter("tip", kind.Pattern == 1 ? marks : wing);
            _body.AddChild(_wings[i]);
        }
        _body.AddChild(_crest);
        switch (kind.Crest)
        {
            case 0:
                foreach (float side in new[] { -1f, 1f })
                    Part(_crest, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.035f, Height = 0.32f, RadialSegments = 5, Rings = 1 }, "bark-palm", horn, new Vector3(side * 0.07f, 1.62f, -0.32f), new Vector3(38, 0, side * -16));
                break;
            case 1:
                Part(_crest, Flat(0.34f, 0.42f), "tail", wing, new Vector3(0, 1.45f, -0.38f), new Vector3(-55, 0, 90));
                break;
            default:
                foreach (float side in new[] { -1f, 1f })
                    Part(_crest, Flat(0.2f, 0.45f), "tail", wing, new Vector3(side * 0.035f, 1.45f, -0.38f), new Vector3(-30, side * 25, 0));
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

    /// <summary>It just sat somewhere, with its wings folded.</summary>
    public void Fold() => _folded = 1f;

    /// <summary>Moves its head like birds do: it holds still, snaps somewhere else within a moment, and holds still again.</summary>
    private void LookAround(float delta, bool rests)
    {
        float Some(float from, float to) => from + _whims.NextSingle() * (to - from);
        _holds -= delta;
        if (!rests)
            (_looks, _holds) = (Vector3.Zero, Some(0.3f, 1f));
        else if (_holds <= 0f)
        {
            float whim = _whims.NextSingle(), side = _whims.Next(2) * 2 - 1;
            _looks = whim switch
            {
                // Over its shoulder, a look with one eye, down at something, or just somewhere else
                < 0.2f => new Vector3(Some(-0.1f, 0.2f), side * Some(0.95f, 1.3f), 0f),
                < 0.42f => new Vector3(Some(-0.15f, 0.15f), _looks.Y * 0.5f + side * 0.15f, side * Some(0.3f, 0.6f)),
                < 0.55f => new Vector3(Some(-0.6f, -0.35f), side * Some(0f, 0.6f), side * Some(0f, 0.3f)),
                < 0.7f => Vector3.Zero,
                _ => new Vector3(Some(-0.2f, 0.25f), side * Some(0.25f, 0.9f), Some(-0.12f, 0.12f)),
            };
            // Often two or three in a row, and then nothing for a while
            _holds = _whims.NextSingle() switch { < 0.4f => Some(0.14f, 0.4f), < 0.8f => Some(0.7f, 2.2f), _ => Some(2.5f, 5f) };
        }
        _head = _head.MoveToward(_looks, delta * (rests ? 14f : 4f));
    }

    /// <param name="stands">Whether it is on the ground.</param>
    /// <param name="fights">Whether it tries to throw someone off.</param>
    /// <summary>Seconds until it is heard again.</summary>
    private float _call = -100f;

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
        float beats = _beat;
        _beat += delta * (4f + 7f * _strength);
        if (_folded < 0.4f && _strength > 0.2f && Mathf.FloorToInt(beats / Mathf.Tau) != Mathf.FloorToInt(_beat / Mathf.Tau))
            Sounds.At("wings", at, Mathf.Lerp(-10f, 0f, Mathf.Clamp(_strength, 0f, 1f)));
        if ((_call -= delta) < 0f)
        {
            if (_call > -50f)
                Sounds.At("flyer-calls", at + Vector3.Up);
            _call = 20f + 50f * GD.Randf();
        }
        float up = Mathf.Sin(_beat) * 0.62f * _strength, late = Mathf.Sin(_beat - 0.9f) * 0.55f * _strength;
        for (int i = 0; i < 2; i++)
            _wings[i].SetInstanceShaderParameter("pose", new Vector4(up + 0.1f, late * 1.2f, _folded, i == 0 ? -1f : 1f));
        _walked = (_walked + flat * delta * 3.2f) % Mathf.Tau;
        // Its legs are drawn up behind it in the air.
        _whole.SetInstanceShaderParameter("gait", new Vector3(_walked, Mathf.Min(0.6f, flat * 0.2f) * _folded, 1.2f * (1f - _folded)));
        _roll = Mathf.Lerp(_roll, stands ? 0f : fights ? Mathf.Sin(_beat * 0.7f) * 0.5f : Mathf.Clamp(turning * 0.45f, -0.6f, 0.6f), soft);
        _pitch = Mathf.Lerp(_pitch, stands ? 0f : Mathf.Clamp(_speed.Y * 0.05f, -0.45f, 0.4f) - Mathf.Min(0.12f, flat * 0.006f), soft);
        _body.Rotation = new Vector3(_pitch, 0, _roll);
        _body.Position = new Vector3(0, stands ? 0f : -up * 0.12f, 0);
        double time = Time.GetTicksMsec() / 1000.0 + GetInstanceId() % 97;
        LookAround(delta, rests: _folded > 0.9f && flat < 1f);
        float up01 = Mathf.Lerp(-0.45f, 0f, _folded) - _pitch * 0.6f + _head.X, aside = _head.Y;
        _whole.SetInstanceShaderParameter("nod", new Vector2(up01, aside));
        _whole.SetInstanceShaderParameter("tilt", _head.Z);
        var turned = new Basis(Vector3.Up, aside) * new Basis(Vector3.Right, up01) * new Basis(Vector3.Back, _head.Z);
        var from = new Vector3(0, Neck.X, Neck.Y);
        _crest.Transform = new Transform3D(turned, from - turned * from);
        _tail.Rotation = new Vector3(_pitch * -0.5f - 0.05f, (float)Mathf.Sin(time * 1.7) * 0.08f, 0);
    }
}
