using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws logs, felled trees and dropped things. Logs and trunks at rest are made solid, so that walking into them is predicted correctly.</summary>
public partial class ObjectField(ClientSession session, Cuts? cuts = null) : Node3D
{
    private static Node3D Log() => Inside(new MeshInstance3D { Mesh = Arts.Mesh("log"), Scale = new Vector3(LogShape.Radius * 2f, LogShape.Length, LogShape.Radius * 2f) });

    /// <summary>In a node of its own, as this one gets moved around.</summary>
    private static Node3D Inside(Node3D what)
    {
        var node = new Node3D();
        node.AddChild(what);
        return node;
    }

    /// <summary>Small things that lie around. They bob a little, so that one sees them in the grass.</summary>
    private readonly Dictionary<uint, Node3D> _bobbing = [];
    private readonly Dictionary<uint, FireModel> _fires = [];
    private readonly Dictionary<(float Radius, float Length), CapsuleShape3D> _capsules = [];
    private readonly Dictionary<uint, (Node3D View, Rid Body)> _logs = [];
    /// <summary>Logs that still need redrawing. Ones that have settled on screen drop out.</summary>
    private readonly HashSet<uint> _lively = [];
    private readonly List<uint> _settled = [];
    /// <summary>What lies on islands, and moves along with them.</summary>
    private readonly HashSet<uint> _aboard = [];
    private readonly BoxShape3D _bench = new() { Size = new Vector3(BenchShape.Width, BenchShape.Height, BenchShape.Depth) };
    private readonly BoxShape3D _cart = new() { Size = new Vector3(CartShape.Width, CartShape.Height, CartShape.Length) };
    private readonly BoxShape3D _fire = new() { Size = new Vector3(FireShape.Width, FireShape.Height, FireShape.Width) };
    private readonly Dictionary<Vector3, BoxShape3D> _boxes = [];
    private Rid _space;
    /// <summary>The cart the local player pulls. Never solid to them, and drawn where they are predicted to have it.</summary>
    private uint _pulled;
    /// <summary>One just let go. It glides from where it was drawn to where the server has it, which is a moment behind.</summary>
    private (uint Id, ObjectPose From, ulong Since) _letGo;
    private const float GlideMilliseconds = 400f;

    public ObjectField() : this(null!) { }

    public override void _Ready()
    {
        _space = GetWorld3D().Space;
        session.ObjectChanged += OnChanged;
        session.ObjectGone += OnGone;
        session.Scarred += OnScarred;
        session.PullChanged += OnPull;
        session.PotChanged += OnPot;
        foreach (var item in session.Objects.Values)
            OnChanged(item);
    }

    private void OnScarred(Shared.World.PropId? prop, uint id)
    {
        if (prop == null && _logs.TryGetValue(id, out var log) && session.Objects.GetValueOrDefault(id) is { Kind: ObjectKind.Trunk or ObjectKind.Log } item)
            Carve(log.View, item);
    }

    /// <summary>Where the hands of whoever is nearest to some place are, to know who threw something. Set by whoever draws people.</summary>
    public Func<Vector3, Vector3?>? HandNear { get; set; }

    private void OnPot(RemoteObject fire, PotView? before)
    {
        if (!_fires.TryGetValue(fire.Id, out var model))
            return;
        bool more = fire.Pot != null && fire.Pot.In.Count > (before?.In.Count ?? 0);
        model.Cook(fire.Pot, session.Data, more ? HandNear?.Invoke(fire.Latest.Position.ToGodot()) : null);
    }

    /// <summary>Shows a trunk or log with what was cut out of it.</summary>
    private void Carve(Node3D view, RemoteObject item)
    {
        var old = view.GetChild<MeshInstance3D>(0);
        var whole = WholeOf(item, RegionOf(item));
        if ((cuts?.Of(item.Id, whole, StoodOf(item).Basis.Scale) ?? whole) is var mesh && mesh == old.Mesh)
            return;
        view.RemoveChild(old);
        view.AddChild(new MeshInstance3D { Mesh = mesh, Transform = old.Transform });
        view.MoveChild(view.GetChild(-1), 0);
        old.QueueFree();
    }

    /// <summary>What a trunk or log looks like as long as nobody touched it.</summary>
    public static Mesh WholeOf(RemoteObject item, Shared.World.Biome region) => item.Kind == ObjectKind.Log ? Arts.Mesh("log") : Props.Detailed(item.Form.Tree, item.Form.Variant, region);

    /// <summary>How the model of a trunk or log sits in it.</summary>
    public static Transform3D StoodOf(RemoteObject item) => item.Kind == ObjectKind.Log ? new(Basis.FromScale(new Vector3(LogShape.Radius * 2f, LogShape.Length, LogShape.Radius * 2f)), Vector3.Zero)
        : new(Basis.FromScale(Vector3.One * item.Form.Scale), new Vector3(0, -item.Form.Reach, 0));

    private Shared.World.Biome RegionOf(RemoteObject item) => session.Terrain?.Land.BiomeAt((int)item.Placed.Position.X, (int)item.Placed.Position.Z) ?? Shared.World.Biome.Meadow;

    private void OnChanged(RemoteObject item)
    {
        if (!_logs.TryGetValue(item.Id, out var log))
        {
            Rid body = default;
            // Nothing that lies on an island is solid, and the chests there belong to the ruins.
            if (item.Kind != ObjectKind.Drop && !item.Form.Rideable && item.Frame == 0)
                body = NewBody(item.Form);
            _logs[item.Id] = log = (item.Kind == ObjectKind.Trunk ? Trunk(item.Form, RegionOf(item)) : item.Kind == ObjectKind.Cart ? new CartModel() : item.Kind == ObjectKind.Horse ? new HorseModel(item.Form.Variant, saddle: true) : item.Kind == ObjectKind.Boat ? new BoatModel(item.Form.Boat) : item.Kind == ObjectKind.Flyer ? new FlyerModel(item.Form.Flyer, saddle: true) : item.Kind == ObjectKind.Cannon ? new CannonModel() : item.Kind == ObjectKind.Bench ? new BenchModel()
                : item.Kind == ObjectKind.Campfire ? new FireModel() : item.Kind == ObjectKind.Cache ? new ChestModel(item.State) : item.Kind == ObjectKind.Camp ? new CampModel((CampThing)item.Form.Variant)
                : item.Kind == ObjectKind.Log ? Log() : Drop(item.Id, item.Items), body);
            if (item.Kind is ObjectKind.Trunk or ObjectKind.Log)
                Carve(log.View, item);
            AddChild(log.View);
            if (item.Form.Rideable)
                _mounts.Add(item.Id);
            if (log.View is FireModel fire)
            {
                _fires[item.Id] = fire;
                fire.Cook(item.Pot, session.Data, null);
            }
        }
        (log.View as CartModel)?.Show(item.Cargo, session.Data);
        (log.View as BoatModel)?.Show(item.Cargo, session.Data);
        if (log.Body.IsValid)
        {
            if (item.Resting)
                PhysicsServer3D.BodySetState(log.Body, PhysicsServer3D.BodyState.Transform, item.Latest.ToGodot());
            PhysicsServer3D.BodySetCollisionLayer(log.Body, !item.Resting || item.Id == _pulled ? 0 : (item.Form.Wheeled ? GodotCollision.CartLayer : GodotCollision.WorldLayer) | GodotCollision.LooseLayer);
        }
        (item.Frame == 0 ? _lively : _aboard).Add(item.Id);
    }

    /// <summary>Horses, boats and tame flyers without anyone on them.</summary>
    private readonly HashSet<uint> _mounts = [];
    private uint _aimed;

    /// <summary>Turns the barrel of the cannon that the local player would fire. Nobody else sees that.</summary>
    public void Aim((uint Id, System.Numerics.Vector3 Way)? cannon)
    {
        uint id = cannon?.Id ?? 0;
        if (_aimed != id && _logs.TryGetValue(_aimed, out var last))
            (last.View as CannonModel)?.Aim(null);
        _aimed = id;
        if (cannon is { } aimed && _logs.TryGetValue(id, out var log))
            (log.View as CannonModel)?.Aim(aimed.Way.ToGodot());
    }

    /// <summary>Kicks the cannon back that a ball just came out of.</summary>
    public void Fired(Vector3 mouth, Vector3 way)
    {
        foreach (var log in _logs.Values)
            if (log.View is CannonModel cannon && cannon.GlobalPosition.DistanceTo(mouth) < 3.5f)
                cannon.Fired(way);
    }

    private void OnPull(uint cart)
    {
        uint before = _pulled;
        _pulled = cart;
        if (before != 0 && _logs.TryGetValue(before, out var last))
            _letGo = (before, last.View.Transform.ToPose(), Time.GetTicksMsec());
        foreach (uint id in new[] { before, cart })
            if (id != 0 && session.Objects.TryGetValue(id, out var item))
                OnChanged(item);
    }

    /// <summary>The same tree as before it fell, hung from the middle of its trunk.</summary>
    /// <param name="region">Where it is.</param>
    private static Node3D Trunk(in ObjectForm form, Shared.World.Biome region)
    {
        var view = new Node3D();
        view.AddChild(new MeshInstance3D
        {
            Mesh = Props.Detailed(form.Tree, form.Variant, region), Scale = Vector3.One * form.Scale, Position = new Vector3(0, -form.Reach, 0),
        });
        return view;
    }

    private Rid NewBody(in ObjectForm form)
    {
        if (form.Wheeled)
            return NewBody(_cart, new Transform3D(Basis.Identity, new Vector3(0, CartShape.Bottom + CartShape.Height / 2f, 0)));
        if (form.Kind == ObjectKind.Bench)
            return NewBody(_bench, new Transform3D(Basis.Identity, new Vector3(0, BenchShape.Height / 2f, 0)));
        if (form.Kind == ObjectKind.Campfire)
            return NewBody(_fire, new Transform3D(Basis.Identity, new Vector3(0, FireShape.Height / 2f, 0)));
        if (form.Kind is ObjectKind.Camp or ObjectKind.Cache)
        {
            var box = form.Box.ToGodot();
            if (!_boxes.TryGetValue(box, out var solid))
                _boxes[box] = solid = new BoxShape3D { Size = box };
            return NewBody(solid, new Transform3D(Basis.Identity, new Vector3(0, box.Y / 2f, 0)));
        }
        var size = (form.Radius, form.Length);
        if (!_capsules.TryGetValue(size, out var shape))
            _capsules[size] = shape = new CapsuleShape3D { Radius = form.Radius, Height = form.Length };
        return NewBody(shape, Transform3D.Identity);
    }

    private Rid NewBody(Shape3D shape, Transform3D at)
    {
        Rid body = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Static);
        PhysicsServer3D.BodyAddShape(body, shape.GetRid(), at);
        PhysicsServer3D.BodySetCollisionLayer(body, 0);
        PhysicsServer3D.BodySetSpace(body, _space);
        return body;
    }

    /// <summary>A picture of the item, or a sack for a bag of several things. What is too large to carry along lies there itself.</summary>
    private Node3D Drop(uint id, ItemStack items)
    {
        if (items.Empty || items.Item >= session.Data.Items.Count)
            return Inside(Arts.Model("sack", new Vector3(0, -DropShape.Height / 2f, 0)));
        var kind = session.Data.KindOf(items);
        if (kind.Large)
        {
            var large = CartModel.Large(kind, session.Data);
            large.RotationDegrees += new Vector3(0, 90, 0);
            return Inside(large);
        }
        if (kind.Find.Made && CharacterView.InHand(kind) is { } blade)
        {
            // It sticks in the ground, where everyone can see what it is.
            blade.RotationDegrees = new Vector3(-83, 25, 0);
            blade.Position = new Vector3(0, 0.42f, 0);
            if (kind.Fruit)
                // This lies on top of the grass, larger than it is.
                (blade.RotationDegrees, blade.Position, blade.Scale) = (new Vector3(0, 25, 20), new Vector3(0, 0.1f, 0), Vector3.One * 2f);
            if (Glows.Of(kind) is { } shine)
                blade.AddChild(shine);
            return Inside(blade);
        }
        var picture = CharacterView.Trinket(kind, 0.42f);
        _bobbing[id] = picture;
        if (Glows.Of(kind) is { } light)
            picture.AddChild(light);
        return Inside(picture);
    }

    private void OnGone(uint id)
    {
        if (!_logs.Remove(id, out var log))
            return;
        _lively.Remove(id);
        _aboard.Remove(id);
        _fires.Remove(id);
        _mounts.Remove(id);
        _bobbing.Remove(id);
        log.View.QueueFree();
        if (log.Body.IsValid)
            PhysicsServer3D.FreeRid(log.Body);
    }

    public void Rock(Rocking rocking)
    {
        foreach (uint id in _aboard)
            rocking.Tilt(_logs[id].View, session.Objects[id].Frame);
    }

    /// <param name="view">The moment being drawn, slightly in the past.</param>
    /// <param name="now">The moment that islands are drawn at.</param>
    /// <param name="pulled">Where the local player has their cart.</param>
    public void Draw(double view, double now, in ObjectPose? pulled, float delta)
    {
        foreach (uint id in _mounts)
            if (_logs[id].View is HorseModel horse)
                horse.Step(delta, graze: true);
            else if (_logs[id].View is FlyerModel flyer)
                flyer.Step(delta, stands: true);
            else if (_logs[id].View is BoatModel boat)
            {
                boat.Step(delta, rowed: false);
                BoatModel.Stir(boat.GetInstanceId(), boat.Kind, boat.Position, boat.Basis.Z, delta);
            }
        float time = Time.GetTicksMsec() / 1000f;
        foreach (var (id, picture) in _bobbing)
            picture.Position = new Vector3(0, 0.14f + 0.05f * Mathf.Sin(time * 2.4f + id), 0);
        foreach (uint id in _aboard)
        {
            var item = session.Objects[id];
            _logs[id].View.Visible = session.Frames.Has(item.Frame);
            _logs[id].View.Transform = session.Frames.At(item.Frame, now).ToWorld(item.Placed).ToGodot();
        }
        foreach (var (id, fire) in _fires)
            fire.Burn(session.Objects[id].SecondsLeft(view));
        _settled.Clear();
        foreach (uint id in _lively)
        {
            var item = session.Objects[id];
            _logs[id].View.Transform = item.Sample(view).ToGodot();
            Stir(item.Form, _logs[id].View, delta);
            if (item.Resting && view >= item.LatestTick)
                _settled.Add(id);
        }
        _lively.ExceptWith(_settled);
        if (_letGo.Id != 0)
        {
            float k = (Time.GetTicksMsec() - _letGo.Since) / GlideMilliseconds;
            if (k < 1f && _letGo.Id != _pulled && session.Objects.TryGetValue(_letGo.Id, out var left))
                _logs[_letGo.Id].View.Transform = ObjectPose.Blend(_letGo.From, left.Sample(view), Mathf.SmoothStep(0f, 1f, k)).ToGodot();
            else
            {
                // One last time where it belongs
                if (_logs.ContainsKey(_letGo.Id))
                    _lively.Add(_letGo.Id);
                _letGo = default;
            }
        }
        if (_pulled == 0 || !_logs.TryGetValue(_pulled, out var cart))
            return;
        if (pulled is { } pose)
            cart.View.Transform = pose.ToGodot();
        _lively.Add(_pulled);
    }

    /// <summary>Makes waves where it moves in water. Something long does so at both ends too.</summary>
    private static void Stir(in ObjectForm form, Node3D what, float delta)
    {
        bool round = form.Kind is ObjectKind.Log or ObjectKind.Trunk;
        float thick = round ? form.Radius : form.Kind == ObjectKind.Drop ? 0.15f : 0.5f, along = round ? form.Length / 2f - form.Radius : 0f;
        ulong who = what.GetInstanceId() * 3 + (1UL << 62);
        for (int i = along > 0.6f ? -1 : 0; i <= (along > 0.6f ? 1 : 0); i++)
            Ripples.Touch(who + (ulong)(i + 1), what.Position + what.Basis.Y * along * i + Vector3.Down * (round ? thick : 0f), thick * 2f, MathF.Max(thick, 0.15f), delta);
    }

    public override void _ExitTree()
    {
        session.ObjectChanged -= OnChanged;
        session.ObjectGone -= OnGone;
        session.Scarred -= OnScarred;
        session.PullChanged -= OnPull;
        session.PotChanged -= OnPot;
        foreach (var (_, body) in _logs.Values)
            if (body.IsValid)
                PhysicsServer3D.FreeRid(body);
        _logs.Clear();
    }
}
