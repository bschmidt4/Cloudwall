using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A horse made of simple shapes, wild or with a saddle. It looks along -Z, and its legs move with the ground below it.</summary>
public partial class HorseModel : Node3D
{
    private static readonly (Color Coat, Color Mane)[] Coats =
        [(new(0.47f, 0.28f, 0.17f), new(0.13f, 0.09f, 0.08f)), (new(0.78f, 0.62f, 0.42f), new(0.94f, 0.88f, 0.75f)), (new(0.24f, 0.20f, 0.20f), new(0.10f, 0.09f, 0.10f)), (new(0.78f, 0.77f, 0.74f), new(0.42f, 0.42f, 0.44f))];
    private static readonly Dictionary<Color, Material> Known = [];

    private readonly Node3D _body = new(), _neck = new() { Position = new Vector3(0, 1.32f, -0.72f) }, _tail = new() { Position = new Vector3(0, 1.32f, 0.86f) };
    private readonly Node3D[] _legs = new Node3D[4];
    private float _walked, _speed, _nod;
    private Vector3? _last;

    public HorseModel() : this(0, false) { }

    public HorseModel(int coat, bool saddle)
    {
        static Material Of(Color color) => Known.TryGetValue(color, out var known) ? known : Known[color] = Look.Material("cloth", ("color", color));
        var (hide, mane) = Coats[coat % Coats.Length];
        Material fur = Of(hide), hair = Of(mane), dark = Of(new Color(0.12f, 0.1f, 0.1f)), leather = Of(new Color(0.45f, 0.2f, 0.12f)), cloth = Of(new Color(0.72f, 0.24f, 0.2f));
        static void Part(Node3D to, Mesh mesh, Material material, Vector3 at, Vector3 degrees = default) =>
            to.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees });
        AddChild(_body);
        Part(_body, new CapsuleMesh { Radius = 0.36f, Height = 1.75f }, fur, new Vector3(0, 1.17f, 0.05f), new Vector3(90, 0, 0));
        Part(_body, new SphereMesh { Radius = 0.4f, Height = 0.8f }, fur, new Vector3(0, 1.2f, 0.55f));
        Part(_body, new SphereMesh { Radius = 0.37f, Height = 0.78f }, fur, new Vector3(0, 1.18f, -0.5f));
        for (int i = 0; i < 4; i++)
        {
            var leg = _legs[i] = new Node3D { Position = new Vector3(i % 2 == 0 ? -0.2f : 0.2f, 0.98f, i < 2 ? -0.58f : 0.64f) };
            _body.AddChild(leg);
            Part(leg, new CylinderMesh { TopRadius = 0.13f, BottomRadius = 0.07f, Height = 0.55f, RadialSegments = 8 }, fur, new Vector3(0, -0.2f, 0));
            Part(leg, new CylinderMesh { TopRadius = 0.065f, BottomRadius = 0.055f, Height = 0.45f, RadialSegments = 8 }, fur, new Vector3(0, -0.66f, 0));
            Part(leg, new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.09f, Height = 0.12f, RadialSegments = 8 }, dark, new Vector3(0, -0.92f, 0));
        }
        _body.AddChild(_neck);
        Part(_neck, new CylinderMesh { TopRadius = 0.15f, BottomRadius = 0.27f, Height = 0.85f, RadialSegments = 10 }, fur, new Vector3(0, 0.28f, -0.2f), new Vector3(-34, 0, 0));
        Part(_neck, new BoxMesh { Size = new Vector3(0.07f, 0.85f, 0.16f) }, hair, new Vector3(0, 0.4f, -0.04f), new Vector3(-34, 0, 0));
        Part(_neck, new CapsuleMesh { Radius = 0.14f, Height = 0.66f }, fur, new Vector3(0, 0.6f, -0.62f), new Vector3(62, 0, 0));
        Part(_neck, new SphereMesh { Radius = 0.12f, Height = 0.24f }, Of(hide.Darkened(0.35f)), new Vector3(0, 0.48f, -0.84f));
        foreach (float side in new[] { -1f, 1f })
        {
            Part(_neck, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.05f, Height = 0.17f, RadialSegments = 6 }, fur, new Vector3(side * 0.08f, 0.83f, -0.42f), new Vector3(0, 0, side * -10));
            Part(_neck, new SphereMesh { Radius = 0.03f, Height = 0.06f }, dark, new Vector3(side * 0.13f, 0.66f, -0.6f));
        }
        _body.AddChild(_tail);
        Part(_tail, new CapsuleMesh { Radius = 0.08f, Height = 0.8f }, hair, new Vector3(0, -0.34f, 0.12f), new Vector3(-16, 0, 0));
        if (!saddle)
            return;
        Part(_body, new BoxMesh { Size = new Vector3(0.78f, 0.05f, 0.66f) }, cloth, new Vector3(0, 1.52f, 0));
        foreach (float side in new[] { -1f, 1f })
            Part(_body, new BoxMesh { Size = new Vector3(0.04f, 0.42f, 0.6f) }, cloth, new Vector3(side * 0.38f, 1.33f, 0));
        Part(_body, new CapsuleMesh { Radius = 0.15f, Height = 0.55f }, leather, new Vector3(0, 1.55f, 0), new Vector3(90, 0, 0));
        Part(_body, new BoxMesh { Size = new Vector3(0.36f, 0.2f, 0.07f) }, leather, new Vector3(0, 1.64f, 0.27f));
    }

    /// <summary>Ties bags and a rolled blanket onto its back.</summary>
    public void Load()
    {
        var cloth = Look.Material("cloth", ("color", new Color(0.62f, 0.52f, 0.36f)));
        var blanket = Look.Material("cloth", ("color", new Color(0.3f, 0.42f, 0.5f)));
        foreach (float side in new[] { -1f, 1f })
            foreach (float at in new[] { -0.2f, 0.32f })
                _body.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.2f, Height = 0.62f }, MaterialOverride = cloth, Position = new Vector3(side * 0.5f, 1.2f, at) });
        _body.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.16f, Height = 1.1f }, MaterialOverride = blanket, Position = new Vector3(0, 1.72f, 0.1f), RotationDegrees = new Vector3(0, 0, 90) });
    }

    /// <param name="graze">Whether it may put its head down while it stands.</param>
    public void Step(float delta, bool graze)
    {
        Vector3 at = GlobalPosition;
        float moved = _last is { } last ? new Vector2(at.X - last.X, at.Z - last.Z).Length() : 0f;
        _last = at;
        if (moved > 3f || delta <= 0f)
            return;
        _speed = Mathf.Lerp(_speed, moved / delta, Mathf.Min(1f, delta * 8f));
        bool fast = _speed > 8.5f;
        _walked += moved / (fast ? 4.2f : _speed > 3f ? 2.6f : 1.6f) * Mathf.Tau;
        float swing = Mathf.Min(1f, _speed / 3f) * (fast ? 0.75f : 0.5f);
        for (int i = 0; i < 4; i++)
        {
            // Opposite legs together, or at a gallop first the front ones and then those behind.
            float phase = fast ? (i < 2 ? i * 0.5f : Mathf.Pi + (i - 2) * 0.5f) : i is 0 or 3 ? 0f : Mathf.Pi;
            _legs[i].Rotation = new Vector3(Mathf.Sin(_walked + phase) * swing, 0, 0);
        }
        _body.Position = new Vector3(0, Mathf.Abs(Mathf.Sin(_walked)) * swing * 0.12f, 0);
        _body.Rotation = new Vector3(fast ? Mathf.Sin(_walked) * 0.06f : 0f, 0, 0);
        double time = Time.GetTicksMsec() / 1000.0 + GetInstanceId() % 97;
        _nod = Mathf.Lerp(_nod, _speed > 0.3f ? (fast ? -0.35f : -0.1f) : graze && Mathf.PosMod(time, 17.0) < 7.0 ? -1.35f : 0f, Mathf.Min(1f, delta * 2.5f));
        _neck.Rotation = new Vector3(_nod + Mathf.Sin(_walked) * swing * 0.12f, 0, 0);
        _tail.Rotation = new Vector3(Mathf.Min(0.9f, _speed * 0.07f), 0, (float)Mathf.Sin(time * 2.2) * 0.18f);
    }
}

/// <summary>A narrow boat of planks, with whatever is in it. Its bow points along -Z.</summary>
public partial class BoatModel : Node3D
{
    private readonly Node3D _cargo = new();
    private readonly Node3D[] _oars = new Node3D[2];
    private int _shown = -1;
    private float _stroke;
    private Vector3? _last;

    public BoatModel()
    {
        var wood = Look.Material("cloth", ("color", new Color(0.58f, 0.4f, 0.24f)));
        var dark = Look.Material("cloth", ("color", new Color(0.36f, 0.24f, 0.16f)));
        void Part(Mesh mesh, Material material, Vector3 at, Vector3 degrees = default) => AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees });
        Part(new BoxMesh { Size = new Vector3(0.8f, 0.07f, 2.5f) }, wood, new Vector3(0, 0.05f, 0));
        foreach (float side in new[] { -1f, 1f })
        {
            Part(new BoxMesh { Size = new Vector3(0.07f, 0.5f, 2.5f) }, wood, new Vector3(side * 0.5f, 0.28f, 0), new Vector3(0, 0, side * -18));
            Part(new BoxMesh { Size = new Vector3(0.1f, 0.06f, 2.55f) }, dark, new Vector3(side * 0.58f, 0.53f, 0));
            foreach (float end in new[] { -1f, 1f })
            {
                Part(new BoxMesh { Size = new Vector3(0.07f, 0.5f, 0.86f) }, wood, new Vector3(side * 0.27f, 0.32f, end * 1.56f), new Vector3(0, side * end * -37, 0));
                Part(new BoxMesh { Size = new Vector3(0.09f, 0.06f, 0.92f) }, dark, new Vector3(side * 0.3f, 0.57f, end * 1.56f), new Vector3(0, side * end * -38, 0));
            }
            var oar = _oars[side < 0f ? 0 : 1] = new Node3D { Position = new Vector3(side * 0.58f, 0.58f, -0.3f) };
            AddChild(oar);
            oar.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 1.9f, RadialSegments = 6 }, MaterialOverride = dark, Position = new Vector3(side * 0.55f, -0.12f, 0), RotationDegrees = new Vector3(0, 0, side * 76) });
            oar.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.5f, 0.04f, 0.17f) }, MaterialOverride = wood, Position = new Vector3(side * 1.5f, -0.35f, 0), RotationDegrees = new Vector3(0, 0, side * -14) });
        }
        foreach (float at in new[] { 0.15f, 1.15f })
            Part(new BoxMesh { Size = new Vector3(1f, 0.06f, 0.26f) }, dark, new Vector3(0, 0.36f, at));
        AddChild(_cargo);
    }

    public void Show(ItemStack[] cargo, GameData data) => Fill(cargo.Sum(c => c.Count), i => CartModel.Large(data.Items[cargo.SelectMany(c => Enumerable.Repeat(c.Item, c.Count)).ElementAt(i)], data));

    /// <summary>While someone rows it, others only know how much there is.</summary>
    public void Show(int cargo) => Fill(cargo, _ => new MeshInstance3D
    {
        Mesh = new BoxMesh { Size = new Vector3(0.4f, 1.4f, 0.3f) }, MaterialOverride = Look.Material("cloth", ("color", new Color(0.55f, 0.4f, 0.26f))), RotationDegrees = new Vector3(90, 0, 0),
    });

    private void Fill(int count, System.Func<int, Node3D> make)
    {
        if (count == _shown)
            return;
        _shown = count;
        foreach (var child in _cargo.GetChildren())
            child.QueueFree();
        for (int i = 0; i < Mathf.Min(count, 12); i++)
        {
            var thing = make(i);
            thing.Position = new Vector3(i % 2 == 0 ? -0.2f : 0.2f, 0.27f + i / 2 * 0.33f, -0.85f);
            thing.Scale = Vector3.One * 0.75f;
            _cargo.AddChild(thing);
        }
    }

    /// <param name="rowed">Whether someone sits at the oars.</param>
    public void Step(float delta, bool rowed)
    {
        Vector3 at = GlobalPosition;
        float speed = _last is { } last && delta > 0f && at.DistanceTo(last) < 3f ? at.DistanceTo(last) / delta : 0f;
        _last = at;
        _stroke += rowed ? delta * Mathf.Clamp(speed, 0f, 4f) * 1.1f : 0f;
        double time = Time.GetTicksMsec() / 1000.0;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _oars[i].Rotation = rowed ? new Vector3(0, side * Mathf.Cos(_stroke) * 0.55f, side * (0.12f + 0.22f * Mathf.Sin(_stroke))) : new Vector3(0, side * 1.25f, side * 0.35f);
        }
        Rotation = Rotation with { Z = (float)Mathf.Sin(time * 1.3) * 0.025f };
    }
}
