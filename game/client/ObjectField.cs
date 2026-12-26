using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws logs, felled trees and dropped things. Logs and trunks at rest are made solid, so that walking into them is predicted correctly.</summary>
public partial class ObjectField(ClientSession session) : Node3D
{
    private static readonly Mesh Log = new CylinderMesh
    {
        Height = LogShape.Length, TopRadius = LogShape.Radius, BottomRadius = LogShape.Radius, RadialSegments = 12, Rings = 1,
        Material = Look.Material("cloth", ("color", new Color(0.42f, 0.29f, 0.19f))),
    };

    private readonly Dictionary<uint, Mesh> _drops = [];
    private readonly Dictionary<(float Radius, float Length), CapsuleShape3D> _capsules = [];
    private readonly Dictionary<uint, (Node3D View, Rid Body)> _logs = [];
    /// <summary>Logs that still need redrawing. Ones that have settled on screen drop out.</summary>
    private readonly HashSet<uint> _lively = [];
    private readonly List<uint> _settled = [];
    private Rid _space;

    public ObjectField() : this(null!) { }

    public override void _Ready()
    {
        _space = GetWorld3D().Space;
        session.ObjectChanged += OnChanged;
        session.ObjectGone += OnGone;
        foreach (var item in session.Objects.Values)
            OnChanged(item);
    }

    private void OnChanged(RemoteObject item)
    {
        if (!_logs.TryGetValue(item.Id, out var log))
        {
            Rid body = default;
            if (item.Kind != ObjectKind.Drop)
                body = NewBody(item.Form);
            _logs[item.Id] = log = (item.Kind == ObjectKind.Trunk ? Trunk(item.Form)
                : new MeshInstance3D { Mesh = item.Kind == ObjectKind.Log ? Log : DropMesh(item.Items) }, body);
            AddChild(log.View);
        }
        if (log.Body.IsValid)
        {
            if (item.Resting)
                PhysicsServer3D.BodySetState(log.Body, PhysicsServer3D.BodyState.Transform, item.Latest.ToGodot());
            PhysicsServer3D.BodySetCollisionLayer(log.Body, item.Resting ? GodotCollision.WorldLayer : 0);
        }
        _lively.Add(item.Id);
    }

    /// <summary>The same tree as before it fell, hung from the middle of its trunk.</summary>
    private static Node3D Trunk(in ObjectForm form)
    {
        var view = new Node3D();
        view.AddChild(new MeshInstance3D
        {
            Mesh = Props.Detailed(form.Tree, form.Variant), Scale = Vector3.One * form.Scale, Position = new Vector3(0, -form.Reach, 0),
        });
        return view;
    }

    private Rid NewBody(in ObjectForm form)
    {
        var size = (form.Radius, form.Length);
        if (!_capsules.TryGetValue(size, out var shape))
            _capsules[size] = shape = new CapsuleShape3D { Radius = form.Radius, Height = form.Length };
        Rid body = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Static);
        PhysicsServer3D.BodyAddShape(body, shape.GetRid());
        PhysicsServer3D.BodySetCollisionLayer(body, 0);
        PhysicsServer3D.BodySetSpace(body, _space);
        return body;
    }

    /// <summary>A box in the color of the item. A bag of several things is brown.</summary>
    private Mesh DropMesh(ItemStack items)
    {
        uint color = items.Empty || items.Item >= session.Data.Items.Count ? 0x6b4a2fu : session.Data.Items[items.Item].Color;
        if (!_drops.TryGetValue(color, out var mesh))
            _drops[color] = mesh = new BoxMesh
            {
                Size = new Vector3(DropShape.Width, DropShape.Height, DropShape.Width),
                Material = Look.Material("cloth", ("color", new Color(color << 8 | 0xFF))),
            };
        return mesh;
    }

    private void OnGone(uint id)
    {
        if (!_logs.Remove(id, out var log))
            return;
        _lively.Remove(id);
        log.View.QueueFree();
        if (log.Body.IsValid)
            PhysicsServer3D.FreeRid(log.Body);
    }

    /// <param name="view">The moment being drawn, slightly in the past.</param>
    public void Draw(double view)
    {
        _settled.Clear();
        foreach (uint id in _lively)
        {
            var item = session.Objects[id];
            _logs[id].View.Transform = item.Sample(view).ToGodot();
            if (item.Resting && view >= item.LatestTick)
                _settled.Add(id);
        }
        _lively.ExceptWith(_settled);
    }

    public override void _ExitTree()
    {
        session.ObjectChanged -= OnChanged;
        session.ObjectGone -= OnGone;
        foreach (var (_, body) in _logs.Values)
            if (body.IsValid)
                PhysicsServer3D.FreeRid(body);
        _logs.Clear();
    }
}
