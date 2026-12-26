using System;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks digging. Role "builder" places a cellar, walks down into it and back out, then digs.
/// "helper" digs the same spot at the same time. "check" only looks at the ground.
/// </summary>
public sealed class DigPilot(ClientSession session, string role) : IPilot
{
    /// <summary>The server must be started with "--start 0", so both players begin here.</summary>
    private int CellarX => (int)session.Terrain!.Land.Starts[0].X + 4;
    private int CellarZ => (int)session.Terrain!.Land.Starts[0].Z + 4;
    private NVector3 Pit => new(CellarX - 7, 0, CellarZ - 4);

    private int _step;
    private float _deepest, _surface, _afterClimb;
    private bool _done;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        var terrain = session.Terrain!;
        var me = session.Predicted;
        NVector3 Ground(float x, float z) => new(x, terrain.HeightAt(x, z), z);
        (Vector2, float, Buttons) GoTo(float x, float z)
        {
            float dx = x - me.Position.X, dz = z - me.Position.Z;
            return (dx * dx + dz * dz > 0.04f ? new Vector2(0, 0.8f) : Vector2.Zero, MathF.Atan2(-dx, -dz), Buttons.None);
        }

        if (role == "check")
        {
            _done = _step > 120;
            return default;
        }
        if (_step == 20 && session.Data.Items.FirstOrDefault(i => i.Tool == ToolKind.Shovel) is { } shovel)
            session.GiveItem(shovel.Index, 1);
        if (role == "builder")
        {
            float mid = CellarX + 1f;
            if (_step == 90)
                session.PlaceCellar(Ground(CellarX, CellarZ));
            if (_step < 90) return GoTo(CellarX - 1.5f, CellarZ - 1.5f);
            if (_step < 180) return GoTo(mid, CellarZ - 0.6f);
            if (_step == 180) _surface = me.Position.Y;
            if (_step < 360)
            {
                if (_step > 180) _deepest = MathF.Max(_deepest, _surface - me.Position.Y);
                return GoTo(mid, CellarZ + 9f);
            }
            if (_step < 540) return GoTo(mid, CellarZ - 1f);
            if (_step == 540) _afterClimb = _surface - me.Position.Y;
        }
        if (_step < 700) return GoTo(Pit.X + (role == "builder" ? 2.5f : -2.5f), Pit.Z);
        if (_step < 1000 && _step % 8 == 0)
            session.Dig(Ground(Pit.X + _step % 3 - 1, Pit.Z), raise: _step % 40 == 0);
        // Raise the ground right under our own feet, which must lift us rather than bury us.
        if (role == "helper" && _step is > 1000 and < 1080 && _step % 8 == 0)
            session.Dig(me.Position, raise: true);
        // Leave time for the last changes to arrive.
        _done = _step > 1140;
        return default;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        var terrain = session.Terrain!;
        float pit = terrain.Land.SurfaceAt(Pit.X, Pit.Z) - terrain.HeightAt((int)Pit.X, (int)Pit.Z);
        GD.Print($"[dig] RESULT role={role} ground={terrain.Fingerprint():x16} cellars={terrain.Cellars.Count(c => !c.Natural)} pit={pit:0.00}m " +
                 $"deepest={_deepest:0.00}m after-climb={_afterClimb:0.00}m corrections={session.Corrections} largest={session.LargestCorrection:0.00}m");
        bool fell = session.LargestCorrection > 3f;
        bool walked = role != "builder" || (_deepest > 3.2f && MathF.Abs(_afterClimb) < 0.6f);
        return walked && !fell && terrain.Cellars.Count(c => !c.Natural) == 1 && pit > 1f ? 0 : 1;
    }
}
