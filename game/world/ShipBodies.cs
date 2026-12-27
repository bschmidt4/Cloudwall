using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.World;

/// <summary>
/// Makes the hull of a ship solid: one body for what nobody can see through, one for what stands on deck, and one for balloons. They jump to a new place in
/// every step, so nothing loose may touch them.
/// </summary>
public sealed class ShipBodies
{
    private readonly BuildingMap? _hull;
    private readonly Rid _space;
    private readonly PieceShapes _shapes;
    private readonly Rid _walls = PhysicsServer3D.BodyCreate(), _furniture = PhysicsServer3D.BodyCreate(), _airy = PhysicsServer3D.BodyCreate();
    /// <summary>Which piece each shape of the bodies belongs to.</summary>
    private readonly List<uint> _ofWalls = [], _ofFurniture = [], _ofAiry = [];
    private Transform3D? _placed;
    private bool _stale = true;

    public ShipBodies(ShipFrame ship, Rid space, PieceShapes shapes)
    {
        (_hull, _space, _shapes) = (ship.Hull, space, shapes);
        foreach (var (body, layer) in new[] { (_walls, GodotCollision.ShipLayer | GodotCollision.WallLayer), (_furniture, GodotCollision.ShipLayer), (_airy, GodotCollision.AiryLayer) })
        {
            PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Static);
            PhysicsServer3D.BodySetCollisionLayer(body, layer);
            PhysicsServer3D.BodySetCollisionMask(body, 0);
        }
        if (_hull == null)
            return;
        _hull.Added += Change;
        _hull.Removed += Change;
        _hull.Changed += Change;
    }

    public IEnumerable<Rid> All => [_walls, _furniture, _airy];

    /// <summary>The piece that a ray ran into, or 0.</summary>
    public uint PieceOf(Rid body, int shape) => (body == _walls ? _ofWalls : body == _airy ? _ofAiry : _ofFurniture).ElementAtOrDefault(shape);

    private void Change(Building building, Piece piece) => _stale = true;

    public void Place(in Placed at)
    {
        if (_stale)
            Build();
        var to = new Transform3D(new Basis(Vector3.Up, at.Yaw), at.Middle.ToGodot());
        // One that lies still costs nothing.
        if (to == _placed)
            return;
        PhysicsServer3D.BodySetState(_walls, PhysicsServer3D.BodyState.Transform, to);
        PhysicsServer3D.BodySetState(_furniture, PhysicsServer3D.BodyState.Transform, to);
        PhysicsServer3D.BodySetState(_airy, PhysicsServer3D.BodyState.Transform, to);
        _placed = to;
    }

    private void Build()
    {
        _stale = false;
        foreach (var (body, pieces) in new[] { (_walls, _ofWalls), (_furniture, _ofFurniture), (_airy, _ofAiry) })
        {
            // Outside of the world meanwhile, or the engine would work it out anew for each shape.
            PhysicsServer3D.BodySetSpace(body, default);
            PhysicsServer3D.BodyClearShapes(body);
            pieces.Clear();
        }
        foreach (var building in _hull?.Buildings.Values ?? [])
            foreach (var piece in building.Pieces)
            {
                var (body, pieces) = piece.Shape == PieceShape.Balloon ? (_airy, _ofAiry) : PieceForm.SeenPast(piece.Shape) ? (_furniture, _ofFurniture) : (_walls, _ofWalls);
                var pose = BuildingCollision.PoseOf(building, piece);
                foreach (var (shape, at) in _shapes.Of(piece))
                {
                    PhysicsServer3D.BodyAddShape(body, shape.GetRid(), pose * at);
                    pieces.Add(piece.Id);
                }
            }
        if (_ofWalls.Count > 0)
            PhysicsServer3D.BodySetSpace(_walls, _space);
        if (_ofFurniture.Count > 0)
            PhysicsServer3D.BodySetSpace(_furniture, _space);
        if (_ofAiry.Count > 0)
            PhysicsServer3D.BodySetSpace(_airy, _space);
    }

    public void Free()
    {
        if (_hull != null)
        {
            _hull.Added -= Change;
            _hull.Removed -= Change;
            _hull.Changed -= Change;
        }
        PhysicsServer3D.FreeRid(_walls);
        PhysicsServer3D.FreeRid(_furniture);
        PhysicsServer3D.FreeRid(_airy);
    }
}
