using System.Collections.Generic;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// An animal that flies, made of simple shapes, and no two are alike. Its feet are at its origin, and it looks along -Z. It beats its wings
/// harder the faster it climbs, and folds them on the ground.
/// </summary>
public partial class FlyerModel : Node3D
{
    private static readonly Dictionary<Color, Material> Known = [];
    /// <summary>How high its back is above its feet, for one of usual size.</summary>
    public const float Back = 1.12f;
    private const float Inner = 1.45f;

    private readonly Node3D _body = new(), _neck = new() { Position = new Vector3(0, 0.98f, -0.62f) }, _tail = new() { Position = new Vector3(0, 0.92f, 0.7f) };
    private readonly Node3D[] _wings = new Node3D[2], _tips = new Node3D[2], _legs = new Node3D[2];
    private float _beat, _strength = 1f, _folded, _walked, _roll, _pitch, _facing;
    private Vector3? _last;
    private Vector3 _speed;

    public FlyerModel() : this(new FlyerKind(1), false) { }

    /// <param name="saddle">Whether it belongs to someone.</param>
    public FlyerModel(FlyerKind kind, bool saddle)
    {
        static Material Of(Color color) => Known.TryGetValue(color, out var known) ? known : Known[color] = Look.Material("cloth", ("color", color));
        static void Part(Node3D to, Mesh mesh, Material material, Vector3 at, Vector3 degrees = default, Vector3? scale = null) =>
            to.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees, Scale = scale ?? Vector3.One });
        // A few steps of each are enough, or every one of them would need materials of its own.
        static float Step(float value, int steps) => Mathf.Round(value * steps) / steps;
        Color hide = Color.FromHsv(Step(kind.Hue, 24) % 1f, 0.5f, 0.45f + 0.45f * Step(kind.Bright, 4)), wing = Color.FromHsv(Step(kind.WingHue, 24) % 1f, 0.58f, 0.9f - 0.35f * Step(kind.Bright, 4));
        Material fur = Of(hide), belly = Of(hide.Lightened(0.45f)), feathers = Of(wing), marks = Of(wing.Darkened(0.45f)), horn = Of(new Color(0.9f, 0.72f, 0.36f)), dark = Of(new Color(0.1f, 0.09f, 0.1f));
        // Not its own scale, which whoever places it would overwrite
        var sized = new Node3D { Scale = Vector3.One * kind.Size };
        AddChild(sized);
        sized.AddChild(_body);
        Part(_body, new CapsuleMesh { Radius = 0.34f, Height = 1.7f }, fur, new Vector3(0, 0.84f, 0), new Vector3(90, 0, 0));
        Part(_body, new SphereMesh { Radius = 0.32f, Height = 0.64f }, belly, new Vector3(0, 0.75f, -0.35f), default, new Vector3(1f, 0.95f, 1.5f));
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            var root = _wings[i] = new Node3D { Position = new Vector3(side * 0.26f, 1f, -0.2f) };
            _body.AddChild(root);
            Part(root, new BoxMesh { Size = new Vector3(Inner, 0.07f, 0.2f) }, fur, new Vector3(side * Inner / 2f, 0, -0.32f));
            Part(root, new BoxMesh { Size = new Vector3(Inner, 0.035f, 0.95f) }, feathers, new Vector3(side * Inner / 2f, 0, 0.2f));
            var tip = _tips[i] = new Node3D { Position = new Vector3(side * Inner, 0, -0.1f) };
            root.AddChild(tip);
            for (int k = 0; k < 5; k++)
                // Long feathers spread like fingers
                Part(tip, new BoxMesh { Size = new Vector3(1.75f - k * 0.22f, 0.03f, 0.27f) }, k % 2 == 1 && kind.Pattern > 0 ? marks : feathers,
                    new Vector3(side * (0.8f - k * 0.1f), -0.01f * k, -0.22f + k * 0.24f), new Vector3(0, side * (4f - 15f * k), 0));
            if (kind.Pattern == 1)
                for (int k = 0; k < 3; k++)
                    Part(root, new BoxMesh { Size = new Vector3(0.14f, 0.045f, 0.96f) }, marks, new Vector3(side * (0.35f + k * 0.42f), 0, 0.2f));
            else if (kind.Pattern == 2)
                Part(root, new CylinderMesh { TopRadius = 0.24f, BottomRadius = 0.24f, Height = 0.05f, RadialSegments = 12 }, marks, new Vector3(side * 0.85f, 0, 0.2f));
            var leg = _legs[i] = new Node3D { Position = new Vector3(side * 0.18f, 0.6f, 0.12f) };
            _body.AddChild(leg);
            Part(leg, new CylinderMesh { TopRadius = 0.09f, BottomRadius = 0.04f, Height = 0.55f, RadialSegments = 7 }, fur, new Vector3(0, -0.28f, 0));
            foreach (float toe in new[] { -28f, 0f, 28f })
                Part(leg, new BoxMesh { Size = new Vector3(0.045f, 0.04f, 0.26f) }, horn, new Vector3(Mathf.Sin(Mathf.DegToRad(toe)) * -0.11f, -0.57f, -0.1f), new Vector3(0, toe, 0));
        }
        _body.AddChild(_neck);
        Part(_neck, new CylinderMesh { TopRadius = 0.13f, BottomRadius = 0.25f, Height = 0.66f, RadialSegments = 10 }, fur, new Vector3(0, 0.2f, -0.2f), new Vector3(-45, 0, 0));
        Part(_neck, new SphereMesh { Radius = 0.2f, Height = 0.38f }, fur, new Vector3(0, 0.45f, -0.48f));
        Part(_neck, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.1f, Height = 0.42f, RadialSegments = 6 }, horn, new Vector3(0, 0.39f, -0.8f), new Vector3(-97, 0, 0));
        foreach (float side in new[] { -1f, 1f })
            Part(_neck, new SphereMesh { Radius = 0.04f, Height = 0.08f }, dark, new Vector3(side * 0.155f, 0.5f, -0.57f));
        switch (kind.Crest)
        {
            case 0:
                foreach (float side in new[] { -1f, 1f })
                    Part(_neck, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.05f, Height = 0.42f, RadialSegments = 6 }, horn, new Vector3(side * 0.12f, 0.69f, -0.36f), new Vector3(38, 0, side * -16));
                break;
            case 1:
                for (int k = 0; k < 4; k++)
                    Part(_neck, new BoxMesh { Size = new Vector3(0.03f, 0.36f - k * 0.04f, 0.09f) }, feathers, new Vector3(0, 0.68f - k * 0.11f, -0.42f + k * 0.13f), new Vector3(18 + k * 14, 0, 0));
                break;
            default:
                foreach (float side in new[] { -1f, 1f })
                    Part(_neck, new BoxMesh { Size = new Vector3(0.03f, 0.13f, 0.55f) }, feathers, new Vector3(side * 0.19f, 0.6f, -0.24f), new Vector3(24, side * 22, 0));
                break;
        }
        _body.AddChild(_tail);
        switch (kind.Tail)
        {
            case 0:
                for (int k = -2; k <= 2; k++)
                    Part(_tail, new BoxMesh { Size = new Vector3(0.2f, 0.03f, 0.95f) }, k % 2 == 0 ? feathers : marks, new Vector3(k * 0.17f, -0.01f * Mathf.Abs(k), 0.42f), new Vector3(0, k * 14f, 0));
                break;
            case 1:
                foreach (float side in new[] { -1f, 1f })
                    Part(_tail, new BoxMesh { Size = new Vector3(0.13f, 0.03f, 1.7f) }, feathers, new Vector3(side * 0.2f, 0, 0.8f), new Vector3(0, side * 9f, 0));
                break;
            default:
                Part(_tail, new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.17f, Height = 1.3f, RadialSegments = 8 }, fur, new Vector3(0, 0, 0.6f), new Vector3(90, 0, 0));
                Part(_tail, new BoxMesh { Size = new Vector3(0.62f, 0.03f, 0.42f) }, feathers, new Vector3(0, 0, 1.3f), new Vector3(0, 45, 0));
                break;
        }
        if (!saddle)
            return;
        Material cloth = Of(new Color(0.72f, 0.24f, 0.2f)), leather = Of(new Color(0.45f, 0.2f, 0.12f));
        Part(_body, new BoxMesh { Size = new Vector3(0.66f, 0.05f, 0.6f) }, cloth, new Vector3(0, 1.16f, 0.08f));
        Part(_body, new BoxMesh { Size = new Vector3(0.36f, 0.16f, 0.07f) }, leather, new Vector3(0, 1.24f, 0.36f));
        Part(_body, new TorusMesh { InnerRadius = 0.33f, OuterRadius = 0.38f, Rings = 16, RingSegments = 6 }, leather, new Vector3(0, 0.84f, 0.2f), new Vector3(90, 0, 0));
    }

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
        _walked += flat * delta * 3.2f;
        for (int i = 0; i < 2; i++)
            // Drawn up behind it in the air
            _legs[i].Rotation = new Vector3(Mathf.Lerp(1.15f, Mathf.Sin(_walked + i * Mathf.Pi) * Mathf.Min(0.6f, flat * 0.2f), _folded), 0, 0);
        _roll = Mathf.Lerp(_roll, stands ? 0f : fights ? Mathf.Sin(_beat * 0.7f) * 0.5f : Mathf.Clamp(turning * 0.45f, -0.6f, 0.6f), soft);
        _pitch = Mathf.Lerp(_pitch, stands ? 0f : Mathf.Clamp(_speed.Y * 0.05f, -0.45f, 0.4f) - Mathf.Min(0.12f, flat * 0.006f), soft);
        _body.Rotation = new Vector3(_pitch, 0, _roll);
        _body.Position = new Vector3(0, stands ? 0f : -up * 0.12f, 0);
        double time = Time.GetTicksMsec() / 1000.0 + GetInstanceId() % 97;
        _neck.Rotation = new Vector3(Mathf.Lerp(-0.35f, 0.12f, _folded) - _pitch * 0.6f, _folded * (float)Mathf.Sin(time * 0.6) * 0.5f, 0);
        _tail.Rotation = new Vector3(_pitch * -0.5f - 0.05f, (float)Mathf.Sin(time * 1.7) * 0.08f, 0);
    }
}
