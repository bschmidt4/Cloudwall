using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A horse, wild or with a saddle, or a mule with its load. It looks along -Z, and its legs move with the ground below it.</summary>
public partial class HorseModel : Node3D
{
    private static readonly Color[] Coats = [new(0.66f, 0.4f, 0.25f), new(1f, 0.8f, 0.52f), new(0.36f, 0.31f, 0.31f), new(1f, 0.99f, 0.96f)];

    /// <summary>How high its back is.</summary>
    public const float Back = 1.42f;

    private readonly Puppet _body = null!;
    private readonly int _neck, _head;
    private readonly bool _mule;
    private float _speed, _nod;
    private Vector3? _last;

    public HorseModel() : this(0, false) { }

    public HorseModel(int coat, bool saddle, bool mule = false)
    {
        _mule = mule;
        AddChild(_body = mule ? new Puppet("mule", "mule-rig") : new Puppet("horse", "horse-rig"));
        (_neck, _head) = (_body.Bone("neck1"), _body.Bone("head"));
        if (!mule)
            _body.Shade("tint", Coats[coat % Coats.Length]);
        if (saddle)
            _body.Attach(_body.Bone("hips")).AddChild(Arts.Model("saddle", new Vector3(0, Back - 0.7f, 0f), scale: 0.78f));
    }

    public void Flash(float flash) => _body.Shade("flash", flash);

    /// <param name="graze">Whether it may put its head down while it stands.</param>
    public void Step(float delta, bool graze)
    {
        Vector3 at = GlobalPosition;
        float moved = _last is { } last ? new Vector2(at.X - last.X, at.Z - last.Z).Length() : 0f;
        _last = at;
        if (moved > 3f || delta <= 0f)
            return;
        _speed = Mathf.Lerp(_speed, moved / delta, Mathf.Min(1f, delta * 8f));
        if (_speed < 0.2f)
            _body.Play("idle", 0.8f);
        else if (_speed < 4.5f)
            _body.Play("walk", Mathf.Clamp(_speed / 1.5f, 0.6f, 2.4f));
        else
            _body.Play("run", Mathf.Clamp(_speed / 8f, 0.7f, 1.8f));
        _body.Step(delta);
        double time = Time.GetTicksMsec() / 1000.0 + GetInstanceId() % 97;
        _nod = Mathf.Lerp(_nod, _speed < 0.2f && graze && Mathf.PosMod(time, 17.0) < 7.0 ? _mule ? -0.7f : -0.95f : 0f, Mathf.Min(1f, delta * 2.5f));
        _body.Turn(_neck, new Quaternion(Vector3.Right, _nod));
        _body.Turn(_head, new Quaternion(Vector3.Right, _nod * 0.35f));
        _body.Settle();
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
        AddChild(Arts.Model("boat"));
        // Its bottom lies below the surface of the water, which is drawn there too. Boards above that hide it.
        foreach (var (wide, reach) in new[] { (1.02f, 1.5f), (0.78f, 2.3f), (0.5f, 2.9f) })
            AddChild(new MeshInstance3D { Mesh = Handmade.Box(wide, 0.05f, reach), MaterialOverride = Arts.Stuff("planks", new Color(0.8f, 0.68f, 0.6f)), Position = new Vector3(0, Cloudwall.Shared.Sim.Locomotion.BoatDraft + 0.08f + wide * 0.01f, 0) });
        foreach (float side in new[] { -1f, 1f })
        {
            var oar = _oars[side < 0f ? 0 : 1] = new Node3D { Position = new Vector3(side * 0.62f, 0.62f, -0.3f) };
            AddChild(oar);
            // Its blade is out to the side.
            oar.AddChild(Arts.Model("oar", new Vector3(side * 0.75f, -0.2f, 0), new Vector3(0, side * -90f, side * -15f)));
        }
        AddChild(_cargo);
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
        for (int i = 0; i < Mathf.Min(count, 12); i++)
        {
            var thing = make(i);
            thing.Position = new Vector3(i % 2 == 0 ? -0.2f : 0.2f, 0.5f + i / 2 * 0.33f, -0.85f);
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
