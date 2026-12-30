using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>What kind of wing a glider has.</summary>
public enum GliderForm { Kite, Canopy, Bat, Feathers, Streamers }

/// <summary>
/// A glider: a small wing of cloth over bent wood, and a bar below it that whoever flies holds on to with both hands. The middle of the bar is where this
/// is, and it flies towards -Z. Painted like clothes and weapons: few quiet colors, broad strokes, no patterns. The cloth is real cloth, see <see cref="ClothSheet"/>.
/// </summary>
public partial class GliderModel : Node3D
{
    /// <param name="Second">Of what is not the wing itself, such as streamers and short feathers.</param>
    /// <param name="Trim">Cords and wrapping.</param>
    private sealed record Style(GliderForm Form, Color Sail, Color Second, Color Wood, Color Trim);

    /// <summary>How far from the middle of the bar each hand is.</summary>
    public const float Apart = 0.23f;
    /// <summary>Half of how thick the bar is.</summary>
    public const float Bar = 0.016f;
    private const float Half = 0.34f, Opens = 0.45f, MovesWithin = 70f, SmoothWithin = 18f;

    private static readonly Dictionary<GliderForm, Style> Styles = new[]
    {
        new Style(GliderForm.Kite, new("a8906c"), new("8a7252"), new("6e523a"), new("6b4a35")),
        new Style(GliderForm.Canopy, new("93a1a6"), new("7c8a92"), new("77604a"), new("5c6670")),
        new Style(GliderForm.Bat, new("6f4f40"), new("5a4036"), new("9c8462"), new("4a362c")),
        new Style(GliderForm.Feathers, new("b9b0a0"), new("82766a"), new("66503e"), new("55483e")),
        new Style(GliderForm.Streamers, new("7e4a40"), new("c0ae92"), new("6a5140"), new("8c7650")),
    }.ToDictionary(s => s.Form);

    /// <summary>Which wing a kind of glider has.</summary>
    public static GliderForm Of(string? id) => id switch { "silk_glider" => GliderForm.Canopy, "wing_glider" => GliderForm.Bat, "feather_glider" => GliderForm.Feathers, "streamer_glider" => GliderForm.Streamers, _ => GliderForm.Kite };

    private static readonly Dictionary<GliderForm, (Mesh Frame, Mesh Bar)> Made = [];
    private static readonly Dictionary<GliderForm, Mesh> Packed = [];

    private readonly MeshInstance3D _frame;
    private readonly List<ClothSheet> _sheets = [];
    private float _open, _time = GD.Randf() * 10f, _turns, _faced;
    private Vector2 _leans, _leaning;
    private float _waits;
    private bool _folds, _begun, _skips;
    private Vector3 _was, _speed;
    private Basis _turned = Basis.Identity;

    public GliderForm Form { get; }

    public GliderModel() : this(GliderForm.Kite) { }

    public GliderModel(GliderForm form)
    {
        Form = form;
        var style = Styles[form];
        var j = new Joiner();
        Build(j, style, _sheets);
        if (!Made.TryGetValue(form, out var known))
            known = Made[form] = (j.Done(), BarOf(style));
        AddChild(_frame = new MeshInstance3D { Mesh = known.Frame });
        AddChild(new MeshInstance3D { Mesh = known.Bar });
        foreach (var sheet in _sheets)
            AddChild(new MeshInstance3D { Mesh = sheet.Mesh, ExtraCullMargin = 0.6f });
        _frame.Transform = Spread(0f);
    }

    /// <summary>The bar where one hand holds it, in the world. It points along -Z.</summary>
    /// <param name="side">1 for the right hand and -1 for the left one.</param>
    public Transform3D Grip(float side) => GlobalTransform * new Transform3D(new Basis(Vector3.Up, -side * Mathf.Pi / 2f), new Vector3(side * Apart, 0f, 0f));

    /// <summary>Folds up and is gone after that.</summary>
    public void Fold() => _folds = true;

    /// <summary>All of it at once, for pictures.</summary>
    public void OpenNow()
    {
        _frame.Transform = Spread(_open = 1f);
        for (int i = 0; i < 60; i++)
            foreach (var sheet in _sheets)
                sheet.Move(1f / 45f, Transform3D.Identity, Air, Basis.Identity);
    }

    /// <summary>How the air goes past while they glide, if nobody moves them.</summary>
    private static readonly Vector3 Air = new(0f, 2.6f, 8f);

    public override void _Process(double delta)
    {
        float step = (float)delta;
        _time += step;
        if (_folds && _open <= 0f)
        {
            QueueFree();
            return;
        }
        _open = Mathf.MoveToward(_open, _folds ? 0f : 1f, step / (_folds ? Opens * 0.6f : Opens));
        // It leans into turns, and the wind plays with it.
        float facing = GetParent() is Node3D who ? who.GlobalRotation.Y : 0f;
        var at = GlobalPosition;
        if (!_begun)
            (_faced, _was, _turned, _begun) = (facing, at, GlobalBasis.Orthonormalized(), true);
        float turns = step > 0f ? Mathf.Clamp(Mathf.AngleDifference(_faced, facing) / step, -2.5f, 2.5f) : 0f;
        _faced = facing;
        _turns = Mathf.Lerp(_turns, turns, 1f - Mathf.Exp(-6f * step));
        // The nose follows where they go, up or down. It swings into all of this and a little past it, and never hangs quite still.
        var wants = new Vector2(Mathf.Clamp(_speed.Y * 0.02f, -0.14f, 0.14f) + 0.03f * Mathf.Sin(_time * 1.5f) + 0.015f * Mathf.Sin(_time * 2.7f + 2f),
            Mathf.Clamp(_turns * 0.2f, -0.34f, 0.34f) + 0.05f * Mathf.Sin(_time * 1.1f) + 0.025f * Mathf.Sin(_time * 1.9f + 1f));
        Swings(ref _leans, ref _leaning, wants, 5f, 0.45f, step);
        Rotation = new Vector3(_leans.X, 0f, _leans.Y);
        var spread = Spread(_open);
        _frame.Transform = spread;

        // However they move, the air comes from ahead and from below, or the wing would fall in.
        var now = GlobalBasis.Orthonormalized();
        if (step > 0f && at.DistanceSquaredTo(_was) < 25f)
            _speed = _speed.Lerp(now.Inverse() * (at - _was) / step, 1f - Mathf.Exp(-6f * step));
        _was = at;
        var air = Air.Lerp(-_speed, 0.5f);
        air = new Vector3(Mathf.Clamp(air.X, -4f, 4f), Mathf.Clamp(air.Y, 1.8f, 7f), Mathf.Clamp(air.Z, 5f, 14f));
        // Further away the cloth moves only in every second picture, and in the end not at all.
        float far = GetViewport().GetCamera3D() is { } camera ? camera.GlobalPosition.DistanceSquaredTo(at) : 0f;
        _waits += step;
        _skips = !_skips && far > SmoothWithin * SmoothWithin;
        if (_open >= 1f && (_skips || far > MovesWithin * MovesWithin))
            return;
        var turned = now.Inverse() * _turned;
        _turned = now;
        foreach (var sheet in _sheets)
            sheet.Move(_waits, spread, air, turned);
        _waits = 0f;
    }

    /// <summary>How something that hangs swings towards where it wants to be, and past it.</summary>
    /// <param name="quick">How fast it swings by itself, in radians a second.</param>
    /// <param name="calms">How soon it stops. From 1 on it doesn't swing at all.</param>
    public static void Swings(ref Vector2 at, ref Vector2 moves, Vector2 wants, float quick, float calms, float seconds)
    {
        for (float left = Mathf.Min(seconds, 0.1f); left > 1e-5f; left -= 0.01f)
        {
            float step = Mathf.Min(left, 0.01f);
            moves += ((wants - at) * quick * quick - moves * 2f * calms * quick) * step;
            at += moves * step;
        }
    }

    /// <summary>The sticks swing out from beside the middle one, a little too far at first.</summary>
    private Transform3D Spread(float open)
    {
        float t = Mathf.SmoothStep(0f, 1f, open), over = 1f + 0.06f * Mathf.Sin(open * Mathf.Pi) * (_folds ? 0f : 1f);
        return new Transform3D(Basis.FromScale(new Vector3(Mathf.Lerp(0.12f, 1f, t) * over, Mathf.Lerp(0.75f, 1f, t), Mathf.Lerp(1.06f, 1f, t))), Vector3.Zero);
    }

    // --- What it is made of ----------------------------------------------------------------------

    private static Mesh BarOf(Style style)
    {
        Material wood = Painted.Wood(style.Wood), trim = Painted.Cloth(style.Trim);
        var bar = new Joiner();
        bar.Rod(wood, new(-Half, 0f, 0f), new(Half, 0f, 0f), Bar, sides: 8);
        foreach (float side in new[] { -1f, 1f })
        {
            // Wrapped where the hands are, and a knob at each end
            for (int i = -4; i <= 4; i++)
                bar.Rod(trim, new(side * Apart + i * 0.0145f - 0.0069f, 0f, 0f), new(side * Apart + i * 0.0145f + 0.0069f, 0f, 0f), Bar + 0.004f, sides: 8);
            bar.Ball(wood, new(side * Half, 0f, 0f), Vector3.One * 0.025f);
        }
        return bar.Done();
    }

    private static Vector3[] Line(int parts, Func<float, Vector3> at) => [.. Enumerable.Range(0, parts + 1).Select(i => at(i / (float)parts))];

    private static void Build(Joiner j, Style style, List<ClothSheet> sheets)
    {
        Material wood = Painted.Wood(style.Wood), trim = Painted.Cloth(style.Trim), sail = Painted.Sail(Painted.Pigment(style.Sail)), second = Painted.Sail(Painted.Pigment(style.Second));
        var low = new Vector3(0f, -0.009f, 0f);
        // From the ends of the bar up to the stick in the middle, and a cord to each side
        void Holds(Vector3 top, Vector3 rope)
        {
            foreach (float side in new[] { -1f, 1f })
            {
                j.Rod(wood, new(side * Half * 0.94f, 0.008f, 0f), top + new Vector3(side * 0.02f, 0f, 0f), 0.012f, 0.010f, 7);
                j.Rod(trim, new(side * Half * 0.95f, 0.012f, 0f), rope with { X = side * rope.X }, 0.0035f, sides: 4);
            }
            for (int i = 0; i < 3; i++)
                j.Ball(trim, top + new Vector3(0f, -0.010f + i * 0.010f, 0f), new Vector3(0.032f, 0.010f, 0.024f));
        }
        // A long narrow piece that is only fastened at its front
        void Streamer(Vector3 from, float length, float wide, float falls) => sheets.Add(new ClothSheet(1, 16,
            (u, v) => from + new Vector3((u - 0.5f) * wide * (1f - 0.55f * v), -falls * v * v, length * v), (_, z) => z == 0, second, flaps: 0.55f, heavy: 2.2f, slack: 1f));

        switch (style.Form)
        {
            case GliderForm.Kite:
            {
                // Two bent sticks from the nose to the tips and one along the middle, with linen stretched over them
                const float span = 1.08f, high = 0.40f;
                Vector3 Front(float s) => new(s * span, high + 0.10f * s * s, -0.56f + 0.62f * s - 0.13f * Mathf.Sin(Mathf.Pi * s));
                Vector3 At(float u, float v)
                {
                    float x = u * 2f - 1f, s = Mathf.Abs(x);
                    var front = Front(s);
                    float back = Mathf.Lerp(0.42f, 0.30f, s) - 0.10f * Mathf.Sin(Mathf.Pi * s);
                    return new Vector3(x * span, front.Y + 0.05f * (1f - 0.7f * s) * Mathf.Sin(Mathf.Pi * Mathf.Pow(v, 0.7f)) - 0.03f * v * (1f - s), Mathf.Lerp(front.Z, back, v));
                }
                sheets.Add(new ClothSheet(20, 10, At, (x, z) => z == 0 || x == 10, sail, (_, v) => v > 0.85f ? 0.8f : 1f));
                foreach (float side in new[] { -1f, 1f })
                    j.Cord(wood, 0.013f, Line(8, t => Front(t) with { X = side * Front(t).X } + low));
                j.Cord(wood, 0.014f, Line(6, t => At(0.5f, t * 1.04f) + low * 1.4f));
                Holds(new(0f, high + 0.01f, -0.05f), Front(0.68f));
                break;
            }
            case GliderForm.Canopy or GliderForm.Streamers:
            {
                // A light cloth that the wind blows up into a low arch behind a bent stick
                bool grand = style.Form == GliderForm.Streamers;
                float around = grand ? 0.86f : 0.80f, large = grand ? 1.12f : 0.98f, under = grand ? -0.54f : -0.44f, deep = grand ? 0.46f : 0.40f;
                Vector3 At(float u, float v)
                {
                    float turn = (u * 2f - 1f) * around, s = Mathf.Abs(u * 2f - 1f), r = large + 0.03f * Mathf.Sin(Mathf.Pi * v) - 0.02f * v;
                    // The grand one ends in two long points.
                    float back = grand ? 0.26f * Mathf.Pow(s, 2.2f) * v - 0.10f * (1f - s) * v : 0f;
                    return new Vector3(Mathf.Sin(turn) * r * 1.22f, under + Mathf.Cos(turn) * r, Mathf.Lerp(-deep, deep, v) * (grand ? 1f : 1f - 0.45f * s * s) + 0.10f * turn * turn - 0.05f * Mathf.Cos(turn * 1.5f) * (v * 2f - 1f) + back);
                }
                sheets.Add(new ClothSheet(grand ? 24 : 20, grand ? 12 : 10, At, (x, z) => z == 0 || (x == 0 || x == (grand ? 24 : 20)) && z % 5 == 0, sail, (_, v) => v < 0.06f || v > 0.85f ? 0.8f : 1f, flaps: 1.15f));
                j.Cord(wood, 0.013f, Line(12, t => At(t, 0f) + low));
                foreach (float side in new[] { 0f, 1f })
                {
                    j.Cord(wood, 0.010f, Line(4, t => At(side, t) + low));
                    foreach (float v in new[] { 0f, 1f })
                        j.Rod(trim, new((side * 2f - 1f) * Half * 0.95f, 0.010f, 0f), At(side, v) + low, 0.005f, sides: 5);
                    j.Rod(trim, new((side * 2f - 1f) * Half * 0.95f, 0.010f, 0f), At(0.5f + (side - 0.5f) * 0.5f, 0f) + low, 0.004f, sides: 5);
                    if (grand)
                    {
                        Streamer(At(side, 1f), 1.25f, 0.085f, 0.22f);
                        Streamer(At(0.5f + (side - 0.5f) * 0.96f, 0.62f), 0.85f, 0.055f, 0.30f);
                    }
                }
                break;
            }
            case GliderForm.Bat:
            {
                // An arm, a wrist, and long fingers with thin leather between them
                Vector3 shoulder = new(0.03f, 0.40f, -0.34f), wrist = new(0.58f, 0.60f, -0.50f);
                Vector3[] tips = [new(1.27f, 0.46f, -0.04f), new(1.05f, 0.40f, 0.36f), new(0.68f, 0.38f, 0.54f), new(0.30f, 0.37f, 0.56f), new(0f, 0.35f, 0.62f)];
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 S(Vector3 at) => at with { X = at.X * side };
                    for (int i = 0; i + 1 < tips.Length; i++)
                    {
                        Vector3 one = tips[i], two = tips[i + 1];
                        bool last = i == tips.Length - 2;
                        // The skin nearest to the body begins at the arm instead of the wrist.
                        Vector3 At(float u, float v)
                        {
                            float t = side > 0f ? 1f - u : u, r = v * (1f - 0.17f * Mathf.Sin(Mathf.Pi * t));
                            var from = last ? wrist.Lerp(shoulder, t) : wrist;
                            // Never quite a point, or there would be no cloth to move
                            from += (one.Lerp(two, t) - from) * 0.03f;
                            return S(from.Lerp(one.Lerp(two, t), r) + new Vector3(0f, 0.03f * Mathf.Sin(Mathf.Pi * t) * Mathf.Sin(Mathf.Pi * r) + 0.06f * Mathf.Sin(Mathf.Pi * r), 0f));
                        }
                        sheets.Add(new ClothSheet(6, 9, At, (x, z) => x is 0 or 6 || z == 0, sail, (_, v) => v > 0.86f ? 0.78f : 1f, flaps: 0.9f, slack: 1.045f));
                    }
                    for (int i = 0; i < tips.Length - 1; i++)
                        j.Cord(wood, 0.0095f - i * 0.0008f, Line(6, t => S(wrist.Lerp(tips[i], t * 1.02f) + new Vector3(0f, 0.06f * Mathf.Sin(Mathf.Pi * Mathf.Min(1f, t)), 0f))));
                    j.Cord(wood, 0.015f, S(shoulder), S(shoulder.Lerp(wrist, 0.5f) + new Vector3(0f, 0.05f, -0.06f)), S(wrist));
                    j.Ball(wood, S(wrist), Vector3.One * 0.024f);
                    j.Cord(trim, 0.008f, S(wrist), S(wrist + new Vector3(0.02f, 0.03f, -0.06f)), S(wrist + new Vector3(0.01f, 0.02f, -0.12f)));
                }
                j.Cord(wood, 0.014f, new(0f, 0.39f, -0.42f), new(0f, 0.405f, -0.1f), new(0f, 0.40f, 0.3f), new(0f, 0.35f, 0.65f));
                Holds(new(0f, 0.40f, -0.05f), shoulder.Lerp(wrist, 0.92f));
                break;
            }
            default:
            {
                // Long feathers under short ones, all along a bent arm. They bend in the wind, each by itself.
                Vector3 Arm(float s) => new(0.04f + s * 0.92f, 0.41f + 0.17f * Mathf.Sin(Mathf.Pi * 0.62f * s) - 0.03f * s, -0.36f - 0.17f * Mathf.Sin(Mathf.Pi * Mathf.Min(1f, s * 1.15f)) + 0.16f * s * s);
                void Feather(Vector3 from, Vector3 to, float wide, Material of, float lift, float dark)
                {
                    var along = to - from;
                    var across = along.Cross(Vector3.Up).Normalized();
                    if (across.X < 0f)
                        across = -across;
                    sheets.Add(new ClothSheet(2, 5, (u, v) =>
                    {
                        float x = u * 2f - 1f, w = wide * Mathf.Sqrt(Mathf.Min(1f, v * 4f + 0.3f)) * Mathf.Sqrt(Mathf.Max(0.02f, 1f - Mathf.Pow(v, 5f)));
                        return from + along * v + across * (x * w) + new Vector3(0f, lift + 0.03f * Mathf.Sin(Mathf.Pi * v) - 0.012f * Mathf.Abs(x), 0f);
                    }, (_, z) => z < 2, of, (u, v) => dark * (u is > 0.4f and < 0.6f ? 0.86f : 1f) * (v > 0.9f ? 0.85f : 1f), stiff: 0.07f, flaps: 0.8f));
                }
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 S(Vector3 at) => at with { X = at.X * side };
                    for (int i = 0; i < 9; i++)
                    {
                        float s = i / 8f, turn = Mathf.Lerp(0.05f, 1.05f, s * s);
                        Feather(S(Arm(s)), S(Arm(s) + new Vector3(Mathf.Sin(turn), -0.08f - 0.05f * s, Mathf.Cos(turn)) * (0.76f - 0.07f * Mathf.Sin(Mathf.Pi * s))), 0.082f, sail, -0.008f + 0.004f * (i % 2), 1f - 0.06f * (i % 2));
                    }
                    for (int i = 0; i < 9; i++)
                    {
                        float s = (i + 0.3f) / 9f, turn = Mathf.Lerp(0.05f, 0.9f, s * s);
                        Feather(S(Arm(s)), S(Arm(s) + new Vector3(Mathf.Sin(turn), -0.05f, Mathf.Cos(turn)) * 0.36f), 0.072f, second, 0.018f + 0.004f * (i % 2), 1f - 0.07f * (i % 2));
                    }
                    j.Cord(wood, 0.015f, Line(8, t => S(Arm(t))));
                }
                // The tail
                for (int i = -1; i <= 1; i++)
                    Feather(new(i * 0.025f, 0.385f, 0.20f), new(i * 0.16f, 0.34f, 0.78f - 0.04f * Mathf.Abs(i)), 0.075f, sail, 0.004f * Mathf.Abs(i), 0.95f);
                j.Cord(wood, 0.014f, new(0f, 0.40f, -0.47f), new(0f, 0.41f, -0.2f), new(0f, 0.40f, 0.1f), new(0f, 0.38f, 0.36f));
                Holds(new(0f, 0.40f, -0.05f), Arm(0.62f));
                break;
            }
        }
    }

    /// <summary>Folded up and tied, as it lies on the ground: along Z, and with its middle in the middle.</summary>
    public static Mesh Bundle(GliderForm form)
    {
        if (Packed.TryGetValue(form, out var known))
            return known;
        var style = Styles[form];
        var j = new Joiner();
        Material wood = Painted.Wood(style.Wood), trim = Painted.Cloth(style.Trim), sail = Painted.Cloth(Painted.Pigment(style.Sail));
        j.At = new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), Vector3.Zero);
        // The rolled cloth, with the folds of it around the poles
        j.Turned(sail, [(0.05f, -0.46f), (0.085f, -0.42f), (0.092f, -0.2f), (0.096f, 0.05f), (0.088f, 0.3f), (0.066f, 0.44f), (0.045f, 0.47f)], 14, true, true, shape: (turn, _) => 1f + 0.07f * Mathf.Sin(turn * 5f));
        foreach (float at in new[] { -0.25f, 0.25f })
            j.Turned(trim, [(0.09f, at - 0.035f), (0.106f, at - 0.03f), (0.106f, at + 0.03f), (0.09f, at + 0.035f)], 14);
        for (int i = 0; i < 5; i++)
        {
            float turn = i * Mathf.Tau / 5f;
            j.Rod(wood, new(Mathf.Cos(turn) * 0.034f, -0.55f + 0.012f * i, Mathf.Sin(turn) * 0.034f), new(Mathf.Cos(turn) * 0.03f, 0.55f - 0.02f * i, Mathf.Sin(turn) * 0.03f), 0.014f);
        }
        return Packed[form] = j.Done();
    }
}
