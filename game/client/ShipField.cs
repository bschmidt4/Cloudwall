using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws ships: what they are built of, wherever they are now.</summary>
public partial class ShipField(ClientSession session) : Node3D
{
    private readonly Dictionary<ushort, (ShipFrame Frame, Node3D Root)> _drawn = [];

    public ShipField() : this(null!) { }

    /// <summary>For checks: how far a ship ever was, in a drawn picture, from where it should have got to since the last one.</summary>
    public float LargestJump { get; set; }
    private readonly Dictionary<ushort, Placed> _last = [];
    private double _lastClock;

    /// <param name="tick">The moment that islands and ships are shown at.</param>
    /// <param name="clock">The time that really passes, in seconds.</param>
    public void Draw(double tick, double clock)
    {
        foreach (var ship in session.Frames.Ships)
        {
            var now = ship.PlacedAt(tick, session.Frames);
            if (_last.TryGetValue(ship.Id, out var was))
                LargestJump = Mathf.Max(LargestJump, System.Numerics.Vector3.Distance(now.Middle, was.Middle + (was.Speed + now.Speed) / 2f * (float)(clock - _lastClock)));
            _last[ship.Id] = now;
        }
        _lastClock = clock;
        foreach (ushort gone in _drawn.Where(d => session.Frames.Ship(d.Key) != d.Value.Frame).Select(d => d.Key).ToList())
        {
            _drawn.Remove(gone, out var old);
            old.Root.QueueFree();
        }
        foreach (var ship in session.Frames.Ships)
        {
            if (!_drawn.TryGetValue(ship.Id, out var its))
            {
                _drawn[ship.Id] = its = (ship, new Node3D());
                AddChild(its.Root);
                if (ship.Hull != null)
                    its.Root.AddChild(new BuildingField(ship.Hull));
            }
            var at = ship.PlacedAt(tick, session.Frames);
            its.Root.Transform = new Transform3D(new Basis(Vector3.Up, at.Yaw), at.Middle.ToGodot());
        }
    }
}
