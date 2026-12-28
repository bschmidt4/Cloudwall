using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Godot;

namespace Cloudwall.Game.World;

/// <summary>The solid parts of built pieces. Shared by every piece of the same form, and kept so that the engine doesn't free them.</summary>
public sealed class PieceShapes
{
    private readonly Dictionary<(PieceShape, bool Open, bool Shallow), (BoxShape3D Shape, Transform3D At)[]> _shapes = [];

    public (BoxShape3D Shape, Transform3D At)[] Of(Piece piece)
    {
        var form = (piece.Shape, piece.Open, piece.Shallow);
        if (!_shapes.TryGetValue(form, out var shapes))
            _shapes[form] = shapes = [.. PieceForm.Boxes(piece.Shape, piece.Open, piece.Shallow).Select(b => (new BoxShape3D { Size = b.Size.ToGodot() },
                new Transform3D(new Basis(new Quaternion(b.Turn.X, b.Turn.Y, b.Turn.Z, b.Turn.W)), b.Center.ToGodot())))];
        return shapes;
    }
}

/// <summary>Makes built pieces solid. The client and the server both use this, so that they agree on every step.</summary>
public sealed class BuildingCollision
{
    private readonly BuildingMap _map;
    private readonly Rid _space;
    private readonly Dictionary<uint, Rid> _bodies = [];
    private readonly Dictionary<Rid, uint> _pieces = [];
    private readonly PieceShapes _shapes = new();

    public BuildingCollision(BuildingMap map, Rid space)
    {
        (_map, _space) = (map, space);
        foreach (var building in map.Buildings.Values)
            foreach (var piece in building.Pieces)
                Add(building, piece);
        map.Added += Add;
        map.Removed += Remove;
        map.Changed += Change;
        map.Lifted += Lift;
    }

    /// <summary>The piece that a ray or shape ran into, or 0.</summary>
    public uint PieceOf(Rid body) => _pieces.GetValueOrDefault(body);

    private void Add(Building building, Piece piece)
    {
        Rid body = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Static);
        foreach (var (shape, at) in _shapes.Of(piece))
            PhysicsServer3D.BodyAddShape(body, shape.GetRid(), at);
        uint layer = GodotCollision.WorldLayer;
        // Whoever looks into a chest must not be stopped by the chest.
        if (!PieceForm.SeenPast(piece.Shape))
            layer |= GodotCollision.WallLayer;
        if (piece.Kind.Material == PieceMaterial.Stone)
            layer |= GodotCollision.SmoothLayer;
        PhysicsServer3D.BodySetCollisionLayer(body, layer);
        PhysicsServer3D.BodySetCollisionMask(body, 0);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Transform, PoseOf(building, piece));
        PhysicsServer3D.BodySetSpace(body, _space);
        _bodies[piece.Id] = body;
        _pieces[body] = piece.Id;
    }

    public static Transform3D PoseOf(Building building, Piece piece)
    {
        var (at, turn) = building.PoseOf(piece);
        return new Transform3D(new Basis(new Quaternion(turn.X, turn.Y, turn.Z, turn.W)), at.ToGodot());
    }

    private void Lift(Building building)
    {
        foreach (var piece in building.Pieces)
            if (_bodies.TryGetValue(piece.Id, out var body))
                PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Transform, PoseOf(building, piece));
    }

    private void Remove(Building building, Piece piece)
    {
        if (!_bodies.Remove(piece.Id, out var body))
            return;
        _pieces.Remove(body);
        PhysicsServer3D.FreeRid(body);
    }

    private void Change(Building building, Piece piece)
    {
        Remove(building, piece);
        Add(building, piece);
    }

    public void Free()
    {
        _map.Added -= Add;
        _map.Removed -= Remove;
        _map.Changed -= Change;
        _map.Lifted -= Lift;
        foreach (var body in _bodies.Values)
            PhysicsServer3D.FreeRid(body);
        _bodies.Clear();
        _pieces.Clear();
    }
}
