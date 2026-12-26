using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws loose logs, and makes the ones at rest solid so that walking into them is predicted correctly.</summary>
public partial class LogField(ClientSession session) : Node3D
{
    private static readonly Mesh Drawing = new CylinderMesh
    {
        Height = LogShape.Length, TopRadius = LogShape.Radius, BottomRadius = LogShape.Radius, RadialSegments = 12, Rings = 1,
        Material = Look.Material("cloth", ("color", new Color(0.42f, 0.29f, 0.19f))),
    };

    private readonly CapsuleShape3D _shape = new() { Radius = LogShape.Radius, Height = LogShape.Length };
    private readonly Dictionary<uint, (MeshInstance3D View, Rid Body)> _logs = [];
    /// <summary>Logs that still need redrawing. Ones that have settled on screen drop out.</summary>
    private readonly HashSet<uint> _lively = [];
    private readonly List<uint> _settled = [];
    private Rid _space;

    public LogField() : this(null!) { }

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
            Rid body = PhysicsServer3D.BodyCreate();
            PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Static);
            PhysicsServer3D.BodyAddShape(body, _shape.GetRid());
            PhysicsServer3D.BodySetCollisionLayer(body, 0);
            PhysicsServer3D.BodySetSpace(body, _space);
            _logs[item.Id] = log = (new MeshInstance3D { Mesh = Drawing }, body);
            AddChild(log.View);
        }
        if (item.Resting)
            PhysicsServer3D.BodySetState(log.Body, PhysicsServer3D.BodyState.Transform, item.Latest.ToGodot());
        PhysicsServer3D.BodySetCollisionLayer(log.Body, item.Resting ? GodotCollision.WorldLayer : 0);
        _lively.Add(item.Id);
    }

    private void OnGone(uint id)
    {
        if (!_logs.Remove(id, out var log))
            return;
        _lively.Remove(id);
        log.View.QueueFree();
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
            PhysicsServer3D.FreeRid(body);
        _logs.Clear();
    }
}
