using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks loose logs with two players. "feller" drops logs, one of them on their own head, then strikes
/// some, walks over them and digs under one. "watcher" strikes and walks at the same time. Both must end up
/// with every log in exactly the same place.
/// </summary>
public sealed class LogPilot(ClientSession session, string role) : IPilot
{
    private int _step, _late, _drawn, _sunk, _digs, _restless, _calmFrom, _calm;
    private float _yaw, _furthest, _slip;
    private readonly Dictionary<uint, NVector3> _first = [];
    private NVector3 _dug;
    private uint _dugLog;
    private bool _done;
    private readonly Dictionary<uint, (bool Resting, int Step)> _turned = [];
    private int _seen;

    private bool Feller => role == "feller";

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        var me = session.Predicted;
        var ground = session.Terrain!;
        foreach (var o in session.Objects.Values)
            if (!_turned.TryGetValue(o.Id, out var was) || was.Resting != o.Resting)
                _turned[o.Id] = (o.Resting, _step);
        if (session.Corrections != _seen)
        {
            _seen = session.Corrections;
            if (_step is >= 950 and < 1250 && session.VisualOffset.Length() > 0.25f)
                foreach (var near in session.Objects.Values.OrderBy(o => NVector3.Distance(o.Latest.Position, me.Position)).Take(3))
                    GD.Print($"[slip] {role} step {_step} jumped {session.VisualOffset} at {me.Position} flags {me.Flags}: log {near.Id} at {near.Latest.Position} resting={near.Resting}, turned {_step - _turned[near.Id].Step} steps ago");
        }
        if (ground.HeightAt(me.Position.X, me.Position.Z) - me.Position.Y > 0.5f)
            _sunk++;
        if (Feller && _step == 30 && session.Data.Items.FirstOrDefault(i => i.Tool == ToolKind.Shovel) is { } shovel)
            session.GiveItem(shovel.Index, 1);
        if (_step < 60)
            return default;
        if (_step < 515)
        {
            if (Feller && _step % 9 == 0)
            {
                // Every fifth lands right on top of us.
                float a = _step * 0.7f, r = _step % 45 == 0 ? 0f : 3f;
                float x = me.Position.X + MathF.Cos(a) * r, z = me.Position.Z + MathF.Sin(a) * r;
                float y = r == 0f ? me.Position.Y + 2.5f : ground.HeightAt(x, z);
                if (!float.IsNaN(y))
                    session.DropLog(new NVector3(x, y, z));
            }
            return Attacking(me);
        }
        if (_step < 800)
            return Attacking(me);
        // Let everything settle, then clamber over the logs without disturbing them. Wedged between several
        // logs, the engine frees a character in an order that differs between computers, so now and then one
        // slips off another side. That stays under half a meter. A missed jump is worse, and a fault.
        if (_step < 950)
            return default;
        if (_step < 1250)
        {
            if (_step == 950)
                _calmFrom = session.Corrections;
            _calm = session.Corrections - _calmFrom;
            _slip = MathF.Max(_slip, session.VisualOffset.Length());
            var (move, yaw, buttons) = Attacking(me);
            return (move, yaw, buttons & ~Buttons.Attack);
        }
        if (Feller && _step == 1250 && session.Objects.Values.Where(o => o.Resting).MinBy(o => NVector3.Distance(o.Latest.Position, me.Position)) is { } log)
        {
            _dugLog = log.Id;
            _dug = log.Latest.Position;
        }
        if (Feller && _dugLog != 0 && _step is >= 1250 and < 1340)
        {
            if (_step % 8 == 0)
            {
                _digs++;
                session.Dig(new NVector3(_dug.X, ground.HeightAt(_dug.X, _dug.Z), _dug.Z), raise: false);
            }
        }
        // Logs that fell into the pit may take a while to settle. One that never does is a fault.
        _restless = session.Objects.Values.Any(o => !o.Resting) ? _step : _restless;
        _done = _step > 1600 && _step > _restless + 60 || _step > 2100;
        return default;
    }

    /// <summary>Heads for the nearest log and hits it, jumping now and then, so we end up on top of some.</summary>
    private (Vector2, float, Buttons) Attacking(in MoveState me)
    {
        var at = me.Position;
        if (_step % 45 == 0 && session.Objects.Count > 0)
        {
            var target = session.Objects.Values.OrderBy(o => NVector3.Distance(o.Latest.Position, at)).ElementAt(_step / 45 % Math.Min(4, session.Objects.Count)).Latest.Position;
            _yaw = MathF.Atan2(at.X - target.X, at.Z - target.Z);
        }
        var buttons = Buttons.None;
        if (_step % 45 is 35 or 36) buttons |= Buttons.Attack;
        if (_step % 70 < 3) buttons |= Buttons.Jump;
        return (new Vector2(0, 1), _yaw, buttons);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        double view = tick - SimConfig.InterpolationTicks;
        foreach (var log in session.Objects.Values)
        {
            _furthest = MathF.Max(_furthest, NVector3.Distance(_first.TryGetValue(log.Id, out var from) ? from : _first[log.Id] = log.Latest.Position, log.Latest.Position));
            if (log.Resting || NVector3.Distance(log.Latest.Position, local) > 35f)
                continue;
            _drawn++;
            // Nothing newer has arrived to move toward, so on screen the log hangs still in mid-motion.
            if (view > log.LatestTick)
                _late++;
        }
        return _done;
    }

    public int Report()
    {
        ulong print = 14695981039346656037;
        foreach (var log in session.Objects.Values.OrderBy(o => o.Id))
            foreach (uint part in (uint[])[log.Id, BitConverter.SingleToUInt32Bits(log.Latest.Position.X), BitConverter.SingleToUInt32Bits(log.Latest.Position.Y),
                BitConverter.SingleToUInt32Bits(log.Latest.Position.Z), PackedRotation.Pack(log.Latest.Rotation)])
                print = (print ^ part) * 1099511628211;
        int moving = session.Objects.Values.Count(o => !o.Resting);
        int under = session.Objects.Values.Count(o => session.Terrain!.HeightAt(o.Latest.Position.X, o.Latest.Position.Z) > o.Latest.Position.Y - LogShape.Radius + 0.08f);
        float sank = _dugLog != 0 && session.Objects.TryGetValue(_dugLog, out var dug) ? _dug.Y - dug.Latest.Position.Y : 0f;
        double late = _drawn == 0 ? 100 : 100.0 * _late / _drawn;
        GD.Print($"[logs] RESULT role={role} ping={session.RoundTripMs}ms logs={session.Objects.Count} layout={print:x16} still-moving={moving} " +
                 $"sunk-in={under} rolled={_furthest:0.0}m frozen-frames={late:0.00}% of {_drawn} dug-log-sank={sank:0.00}m " +
                 $"buried-ticks={_sunk} calm-slip={_slip * 100:0.0}cm in {_calm} corrections, all={session.Corrections} largest={session.LargestCorrection:0.00}m");
        foreach (var log in session.Objects.Values.Where(o => !o.Resting))
        {
            var (then, now) = (log.Sample(log.LatestTick - 30.0), log.Latest);
            GD.Print($"[logs] {role}: log {log.Id} still moving at {now.Position}, {NVector3.Distance(then.Position, now.Position):0.00}m in the last second, {session.Terrain!.HeightAt(now.Position.X, now.Position.Z) - now.Position.Y:0.00}m below ground");
        }
        bool dugOk = !Feller || sank > 0.3f;
        return session.Objects.Count >= 45 && moving == 0 && under == 0 && late < 4 && dugOk && _sunk == 0 && session.LargestCorrection < 2f && _slip < 0.6f ? 0 : 1;
    }
}
