using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared;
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

    /// <summary>Things that lie around. The grass bends away from them, so that one sees them.</summary>
    private readonly HashSet<uint> _drops = [];
    private readonly List<(float Far, uint Id)> _nearest = [];
    /// <summary>For how many of them the grass bends, and how far away.</summary>
    private const int MostBent = 8;
    private const float BentWithin = 14f;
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
                : item.Kind == ObjectKind.Campfire ? new FireModel() : item.Kind == ObjectKind.Cache ? Chest(item) : item.Kind == ObjectKind.Camp ? new CampModel(item.Form)
                : item.Kind == ObjectKind.Log ? Log() : Drop(item.Id, item.Items), body);
            if (item.Kind is ObjectKind.Trunk or ObjectKind.Log)
                Carve(log.View, item);
            AddChild(log.View);
            // What traders put up is only seen unfolding by those who are there.
            if (log.View is CampModel { Unfolds: true } camp && Near(item))
                camp.Unfold();
            if (item.Form.Rideable)
                _mounts.Add(item.Id);
            if (log.View is FireModel fire)
            {
                _fires[item.Id] = fire;
                fire.Cook(item.Pot, session.Data, null);
            }
            if (log.View is ChestModel && item.State is CacheState.Opening or CacheState.Offers)
                Open(item);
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

    /// <summary>The things themselves, or a sack for a bag of several kinds.</summary>
    private Node3D Drop(uint id, ItemStack items)
    {
        _drops.Add(id);
        return Pile(id, items);
    }

    private Node3D Pile(uint id, ItemStack items)
    {
        var pile = Things.Pile(items, session.Data, id);
        if (!items.Empty && items.Item < session.Data.Items.Count && Glows.Of(session.Data.KindOf(items)) is { } light)
        {
            light.Position = new Vector3(0, 0.25f, 0);
            pile.AddChild(light);
        }
        return pile;
    }

    // --- Chests --------------------------------------------------------------------------------

    /// <summary>Those that open, or have a strange fruit above them.</summary>
    private readonly HashSet<uint> _chests = [];
    private double _view;

    private double AgeOf(RemoteObject chest, double view) => chest.Opening is { } opening ? (view - opening.Tick) * SimConfig.TickDelta : 0.0;

    private ChestModel Chest(RemoteObject item)
    {
        var fruit = item.Items.Empty ? null : Things.Of(session.Data.KindOf(item.Items), session.Data);
        var chest = new ChestModel(item.State, item.Opening?.Light ?? ChestLight.Plain, fruit, item.Items.Empty ? null : Blades.ColorOf(session.Data.KindOf(item.Items).Color), item.Form.Look);
        if (item.Opening is { } opening)
            chest.Fill([.. opening.Flies.Select((s, i) => (new ItemPlate(session.Data.KindOf(s), session.Data.ColorOf(s)), Pile(item.Id + (uint)i, s), ColorOf(s)))], opening.Wide, opening.Turn);
        return chest;
    }

    private void Open(RemoteObject item)
    {
        _chests.Add(item.Id);
        // Whoever comes by later hears nothing of it.
        if (item.Opening is not { } opening || item.LatestTick - opening.Tick > 9)
            return;
        var at = item.Latest.Position.ToGodot() + Vector3.Up * 0.6f;
        Sounds.At("chest-opens", at, 2f);
        Sounds.At(opening.Light switch { ChestLight.Wonder => "chest-tune-wonder", ChestLight.Relic => "chest-tune-relic", _ => "chest-tune" }, at);
    }

    private Color ColorOf(ItemStack items) => items.Empty ? Colors.White : ChestShow.LightOf(items, session.Data) switch
    {
        ChestLight.Wonder => new Color(1f, 0.5f, 0.92f), ChestLight.Relic => new Color(1f, 0.76f, 0.22f), ChestLight.Good => new Color(0.5f, 0.88f, 1f), _ => new Color(1f, 0.93f, 0.75f),
    };

    /// <summary>Plays the sound of whatever flew out of a chest between two moments.</summary>
    private void Hear(RemoteObject chest, double before, double view)
    {
        if (chest.Opening is not { } opening)
            return;
        for (int i = 0; i < opening.Flies.Length; i++)
        {
            double flies = opening.Tick + ChestShow.FliesAt(i, opening.Flies.Length);
            if (flies <= before || flies > view)
                continue;
            bool coins = opening.Flies[i] is { Empty: false } stack && session.Data.KindOf(stack).Id == "coin";
            Sounds.At(coins ? "coins" : "swing", chest.Placed.Position.ToGodot() + Vector3.Up, coins ? 0f : -3f, coins ? 1f : 1.35f);
        }
    }

    /// <summary>Where someone has their hands who is opening a chest right now, or null.</summary>
    public (Vector3 Left, Vector3 Right)? HandsOf(uint who) => OpensNow(who) is ({ } chest, >= 0 and < 0.75) ? chest.Grips : null;

    /// <summary>Which way someone at a place is seen to look. Whoever opens a chest turns to it for a moment, wherever they looked before.</summary>
    public float FacingOf(uint who, Vector3 at, float faces)
    {
        if (OpensNow(who) is not ({ } chest, var age) || chest.GlobalPosition - at is var way && way with { Y = 0f } is { } flat && flat.Length() < 0.2f)
            return faces;
        float share = Mathf.SmoothStep(0f, 0.2f, (float)age) * (1f - Mathf.SmoothStep(0.75f, 1.15f, (float)age));
        return Mathf.LerpAngle(faces, Mathf.Atan2(-way.X, -way.Z), share);
    }

    private (ChestModel? Chest, double Age) OpensNow(uint who)
    {
        foreach (uint id in _chests)
            if (session.Objects[id] is { Opening: { } opening } chest && opening.By == who && AgeOf(chest, _view) is >= 0 and < 1.2 and var age)
                return ((ChestModel)_logs[id].View, age);
        return default;
    }

    private const float SeenUnfolding = 45f;
    private bool Near(RemoteObject item) => item.Latest.Position.ToGodot().DistanceTo(session.Here.ToGodot()) < SeenUnfolding;

    private void OnGone(uint id)
    {
        if (!_logs.Remove(id, out var log))
            return;
        _lively.Remove(id);
        _aboard.Remove(id);
        _fires.Remove(id);
        _mounts.Remove(id);
        _drops.Remove(id);
        _chests.Remove(id);
        if (log.View is CampModel { Unfolds: true } camp && camp.GlobalPosition.DistanceTo(session.Here.ToGodot()) < SeenUnfolding)
            camp.Fold();
        else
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
        foreach (uint id in _chests)
            Hear(session.Objects[id], _view, view);
        _view = view;
        foreach (uint id in _mounts)
            if (_logs[id].View is HorseModel horse)
                horse.Step(delta, graze: true, at: session.Objects[id].Lay(view).Position.ToGodot(), facing: 0f);
            else if (_logs[id].View is FlyerModel flyer)
                flyer.Step(delta, stands: true);
            else if (_logs[id].View is BoatModel boat)
            {
                boat.Step(delta, rowed: false);
                BoatModel.Stir(boat.GetInstanceId(), boat.Kind, boat.Position, boat.Basis.Z, delta);
            }
        foreach (uint id in _aboard)
        {
            var item = session.Objects[id];
            _logs[id].View.Visible = session.Frames.Has(item.Frame);
            _logs[id].View.Transform = session.Frames.At(item.Frame, now).ToWorld(item.Lay(view)).ToGodot();
        }
        foreach (uint id in _chests)
            ((ChestModel)_logs[id].View).Show(AgeOf(session.Objects[id], view), view * SimConfig.TickDelta);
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

    /// <summary>Presses the grass flat under what lies nearest to the camera.</summary>
    public void Bend(Vector3 eye)
    {
        if (!Wake.On)
            return;
        _nearest.Clear();
        foreach (uint id in _drops)
            if (_logs[id].View.Position.DistanceTo(eye) is var far && far < BentWithin)
                _nearest.Add((far, id));
        _nearest.Sort();
        for (int i = 0; i < Math.Min(_nearest.Count, MostBent); i++)
        {
            uint id = _nearest[i].Id;
            var lump = Lying.Of(session.Objects[id].Items is { Empty: false } items ? [items] : [], session.Data);
            var pose = _logs[id].View.Transform;
            Vector3 along = pose.Basis * lump.Half(System.Numerics.Quaternion.Identity).ToGodot();
            float wide = lump.Round ? lump.Size.X : Mathf.Min(lump.Size.X, lump.Size.Z);
            Wake.Press(Dropped + id, pose.Origin - along, pose.Origin + along, 0.95f + 1.5f * wide);
        }
    }

    /// <summary>Added to their numbers in <see cref="Wake"/>, which knows people and animals by others.</summary>
    private const ulong Dropped = 1UL << 61;

    /// <summary>Makes waves where it moves in water. Something long does so at both ends too.</summary>
    private static void Stir(in ObjectForm form, Node3D what, float delta)
    {
        bool round = form.Kind is ObjectKind.Log or ObjectKind.Trunk;
        float thick = round ? form.Radius : form.Kind == ObjectKind.Drop ? 0.12f : 0.5f, along = round ? form.Length / 2f - form.Radius : 0f;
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
