using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A horse, or a mule with its load. It looks along -Z, and its legs move with the ground below it.</summary>
public partial class HorseModel : Node3D
{
    /// <summary>How high its back is.</summary>
    public const float Back = 1.42f;
    /// <summary>How high the hips of a rider are, who sits on the back and not in it.</summary>
    public const float Seat = Back + 0.21f;

    private readonly Puppet _body = null!;
    private readonly Gaits _gaits = null!;
    private readonly Hanging _tail = null!;
    private readonly int _back;
    private readonly Vector3 _stood;
    private float _flinches, _leans, _faced, _lands;
    private bool _jumps, _dead, _known;
    private Vector3? _last;

    public HorseModel() : this(0) { }

    /// <param name="coat">Which of all coats it has. See <see cref="HorseCoat"/> and <see cref="BeastCoat"/>.</param>
    /// <param name="tame">Whether it belongs to someone, who may have plaited or cut its hair.</param>
    public HorseModel(int coat, bool mule = false, bool tame = false)
    {
        AddChild(_body = mule ? new Puppet("mule", "mule-set") : new Puppet("horse", "horse-set"));
        _gaits = new Gaits(_body, mule ? "mule" : "horse", mule ? new(1.29f, 3.39f, 4.89f) : new(1.18f, 3.13f, 4.01f), [("eat", 4f), ("idle2", 1f), ("low", 1f)], 7f);
        _tail = new Hanging(_body, "Tail");
        _stood = _body.PoseOf(_back = _body.Bone("spine2")).Origin;
        if (mule)
            BeastCoat.Of(CreatureKind.Mule, (uint)coat).Put(_body);
        else
            HorseCoat.Of(coat).Put(_body, tame);
    }

    /// <summary>How far its back is from where it is while it stands, for whoever sits on it.</summary>
    public Vector3 Sways { get; private set; }

    private Node3D? _strapped;

    /// <summary>Ties a folded stand to its side, or takes it off.</summary>
    /// <param name="colors">Which two colors its cloth has. See <see cref="Find.PaintOf"/>.</param>
    /// <param name="whose">The number of the caravan.</param>
    public void Strap((int Main, int Second)? colors, uint whose)
    {
        if (colors != null == (_strapped != null))
            return;
        _strapped?.QueueFree();
        _strapped = null;
        if (colors is not var (main, second))
            return;
        _strapped = new CaseModel(whose, main, second) { Transform = new Transform3D(new Basis(Vector3.Back, -0.1f) * new Basis(Vector3.Forward, Vector3.Down, Vector3.Left), new Vector3(0.4f, Back - 0.64f, -0.1f)) };
        _body.Attach(_back).AddChild(_strapped);
    }

    public void Flash(float flash) => _body.Shade("flash", flash);

    /// <summary>It was hit, and rears up if it isn't running already.</summary>
    public void Flinch()
    {
        if (_dead || _gaits.Pace > 2f)
            return;
        bool rears = GD.Randf() < 0.4f;
        _gaits.Once(rears ? "rears" : GD.Randf() < 0.5f ? "hit-left" : "hit-right", 1.1f, blend: 0.1f, again: true);
        _flinches = rears ? 1.5f : 0.5f;
    }

    /// <param name="graze">Whether it may put its head down while it stands.</param>
    /// <param name="at">Where it is on whatever carries it. Without that, everything that moves it counts as its own steps.</param>
    /// <param name="air">Whether it is off the ground.</param>
    /// <param name="facing">Which way it looks there.</param>
    public void Step(float delta, bool graze, Vector3? at = null, bool air = false, float? facing = null, bool lies = false)
    {
        Vector3 now = at ?? GlobalPosition;
        float moved = _last is { } last ? new Vector2(now.X - last.X, now.Z - last.Z).Length() : 0f, faces = facing ?? GlobalRotation.Y;
        float spin = _known && delta > 0f ? Mathf.Clamp(Mathf.AngleDifference(_faced, faces) / delta, -4f, 4f) : 0f;
        (_last, _faced, _known) = (now, faces, true);
        if (moved > 3f || delta <= 0f)
            return;
        float speed = moved / delta;
        _flinches -= delta;
        // Horses don't jump. Only one that falls off something stretches out, and bumps in the ground are none of that.
        _lands = air ? _lands + delta : 0f;
        if (_dead || lies)
            _gaits.Once("dies");
        else if (air && _lands > 0.35f)
        {
            // It stays that way until there is ground again.
            _gaits.Once("leap", 1.25f, 0.4f, 0.92f, 0.12f, again: !_jumps);
            _jumps = true;
        }
        else if (_flinches <= 0f || speed > 1.5f)
        {
            _jumps = false;
            _gaits.Go(speed, spin, delta, graze);
        }
        _gaits.Step(delta);
        _leans = Mathf.Lerp(_leans, Mathf.Clamp(spin * _gaits.Pace * 0.012f, -0.15f, 0.15f), 1f - Mathf.Exp(-5f * delta));
        _body.Rotation = new Vector3(0, 0, _leans);
        _tail.Step(now, faces, delta, leaps: false);
        _body.Settle();
        Sways = _body.Basis * _body.PoseOf(_back).Origin - _stood;
    }

    /// <summary>It falls over and lies there.</summary>
    public void Perish(float delta)
    {
        if (!_dead)
            _gaits.Once("dies", again: true, blend: 0.1f);
        _dead = true;
        Flash(0f);
        Step(delta, graze: false, at: Vector3.Zero, facing: 0f);
    }
}

/// <summary>A boat with whatever is in it. Its bow points along -Z.</summary>
public partial class BoatModel : Node3D
{
    /// <summary>How each kind looks.</summary>
    /// <param name="Seat">How far up someone sits, where 0 leaves their hips half a meter above the bottom. On a raft they stand this high.</param>
    /// <param name="Cargo">Where the first of the large things lies, and how many are side by side.</param>
    /// <param name="Waterline">Half of how wide and long it is there.</param>
    private sealed record Look(string Model, float Seat, Vector3 Cargo, int Abreast, Vector2 Waterline);
    private static readonly Look[] Looks =
    [
        new("longboat", 0.3f, new Vector3(0f, 0.42f, -1.95f), 2, new Vector2(0.72f, 2.55f)),
        new("canoe", -0.34f, new Vector3(0f, 0.24f, -1.25f), 1, new Vector2(0.34f, 1.8f)),
        new("raft", 0.44f, new Vector3(0f, 0.62f, -0.85f), 2, default),
    ];
    private static Look Of(BoatKind kind) => Looks[Mathf.Min((int)kind, Looks.Length - 1)];

    private readonly BoatKind _kind;
    public BoatKind Kind => _kind;
    private readonly Node3D _cargo = new();
    /// <summary>Two oars, or a single paddle or pole.</summary>
    private readonly Node3D[] _oars;
    private int _shown = -1;
    private float _stroke;
    private Vector3? _last;

    public BoatModel() : this(BoatKind.Longboat) { }

    public BoatModel(BoatKind kind)
    {
        _kind = kind;
        AddChild(Arts.Model(Of(kind).Model));
        _oars = new Node3D[kind == BoatKind.Longboat ? 2 : 1];
        for (int i = 0; i < _oars.Length; i++)
        {
            AddChild(_oars[i] = new Node3D());
            float side = i == 0 ? 1f : -1f;
            // They turn around the middle of the grip, and the blade is at the far end.
            if (kind == BoatKind.Longboat)
                _oars[i].AddChild(Arts.Model("oar", new Vector3(side * 0.62f, 0f, 0f), new Vector3(0, side * -90f, 0f), 1.2f));
            else if (kind == BoatKind.Canoe)
                _oars[i].AddChild(Arts.Model("oar", new Vector3(0f, -0.42f, 0f), new Vector3(-90f, 0, 0), 0.75f));
            else
                _oars[i].AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.028f, BottomRadius = 0.035f, Height = 3.4f, RadialSegments = 6, Rings = 1 }, MaterialOverride = Arts.Stuff("planks", new Color(0.8f, 0.66f, 0.5f)), Position = new Vector3(0f, -0.55f, 0f) });
        }
        AddChild(_cargo);
        Rest();
    }

    /// <summary>How much higher someone is in it than on the ground.</summary>
    public static float SeatOf(BoatKind kind) => Of(kind).Seat;
    public static bool StandsIn(BoatKind kind) => kind == BoatKind.Raft;

    /// <summary>Stirs the water around it, and keeps that out of it.</summary>
    /// <param name="back">Which way its stern is.</param>
    public static void Stir(ulong who, BoatKind kind, Vector3 at, Vector3 back, float delta)
    {
        var hull = Hull.Of(kind);
        float wide = hull.Size.X * 0.42f, along = hull.Size.Z / 2f - wide;
        for (int i = -1; i <= 1; i++)
            Ripples.Touch(who * 3 + (3UL << 60) + (ulong)(i + 1), at + back * along * i, 0.8f, i == 0 ? wide : wide * 0.7f, delta, alive: i == 0, throws: false);
        if (Of(kind).Waterline is { X: > 0f } inside)
            Ripples.Keep(at, back, inside);
    }

    public void Show(ItemStack[] cargo, GameData data) => Fill(cargo.Sum(c => c.Count), i => CartModel.Large(data.Items[cargo.SelectMany(c => Enumerable.Repeat(c.Item, c.Count)).ElementAt(i)], data));

    /// <summary>While someone rows it, others only know how much there is.</summary>
    public void Show(int cargo) => Fill(cargo, _ => new MeshInstance3D
    {
        Mesh = new BoxMesh { Size = new Vector3(0.4f, 1.4f, 0.3f) }, MaterialOverride = Arts.Painted("planks"), RotationDegrees = new Vector3(90, 0, 0),
    });

    private void Fill(int count, System.Func<int, Node3D> make)
    {
        if (count == _shown)
            return;
        _shown = count;
        foreach (var child in _cargo.GetChildren())
            child.QueueFree();
        var (first, abreast) = (Of(_kind).Cargo, Of(_kind).Abreast);
        for (int i = 0; i < Mathf.Min(count, 12); i++)
        {
            var thing = make(i);
            thing.Position = first + new Vector3((i % abreast - (abreast - 1) / 2f) * 0.42f, i / abreast * 0.33f, 0f);
            thing.Scale = Vector3.One * 0.75f;
            _cargo.AddChild(thing);
        }
    }

    /// <summary>Lays the oars down inside.</summary>
    private void Rest()
    {
        for (int i = 0; i < _oars.Length; i++)
        {
            float side = i == 0 ? 1f : -1f;
            (_oars[i].Position, _oars[i].Rotation) = _kind switch
            {
                BoatKind.Longboat => (new Vector3(side * 0.62f, 0.78f, 0.9f), new Vector3(0f, side * 1.5f, 0f)),
                BoatKind.Canoe => (new Vector3(0.2f, 0.3f, 0.5f), new Vector3(1.5f, 0f, 0f)),
                _ => (new Vector3(-1f, 0.62f, -0.5f), new Vector3(1.57f, 0f, 0f)),
            };
        }
    }

    /// <param name="rowed">Whether someone sits at the oars.</param>
    public void Step(float delta, bool rowed)
    {
        Vector3 at = GlobalPosition;
        float speed = _last is { } last && delta > 0f && at.DistanceTo(last) < 3f ? at.DistanceTo(last) / delta : 0f;
        _last = at;
        double time = Time.GetTicksMsec() / 1000.0;
        Rotation = Rotation with { Z = (float)Mathf.Sin(time * 1.3) * (_kind == BoatKind.Raft ? 0.012f : 0.025f) };
        if (!rowed)
        {
            Rest();
            return;
        }
        // Whoever drifts holds them still.
        _stroke += delta * Mathf.Clamp(speed * 1.1f, 0f, 4.5f) * (_kind == BoatKind.Raft ? 0.6f : 1f);
        (float sin, float cos) = Mathf.SinCos(_stroke);
        switch (_kind)
        {
            case BoatKind.Longboat:
                for (int i = 0; i < 2; i++)
                {
                    float side = i == 0 ? 1f : -1f;
                    // The hands go forward while the blades swing back through the water.
                    _oars[i].Position = new Vector3(side * 0.3f, 1.14f - sin * 0.08f, -0.42f - cos * 0.16f);
                    _oars[i].Rotation = new Vector3(0f, side * cos * -0.32f, side * (-0.38f + 0.13f * sin));
                }
                break;
            case BoatKind.Canoe:
                // Three strokes on one side, then on the other
                float turn = _stroke / Mathf.Tau / 3f, other = Mathf.Clamp(Mathf.Sin(turn * Mathf.Pi) * 8f, -1f, 1f);
                _oars[0].Position = new Vector3(other * 0.3f, 0.52f + Mathf.Max(0f, -sin) * 0.12f, -0.36f - cos * 0.12f);
                _oars[0].Rotation = new Vector3(cos * -0.55f, 0f, other * 0.35f);
                break;
            default:
                _oars[0].Position = new Vector3(0.45f, 1.55f + sin * 0.25f, -0.3f - cos * 0.12f);
                _oars[0].Rotation = new Vector3(-0.22f - cos * 0.12f, 0f, 0.3f);
                break;
        }
    }

    /// <summary>Where the hands of whoever rows are, seen from the boat.</summary>
    public (Vector3 Left, Vector3 Right) Hands => _kind switch
    {
        BoatKind.Longboat => (_oars[1].Position, _oars[0].Position),
        // The upper hand is on the far side of the boat.
        BoatKind.Canoe => _oars[0].Position.X > 0f ? (On(0.22f), On(-0.16f)) : (On(-0.16f), On(0.22f)),
        _ => (On(0.05f), On(-0.35f)),
    };

    private Vector3 On(float up) => _oars[0].Transform * new Vector3(0f, up, 0f);
}
