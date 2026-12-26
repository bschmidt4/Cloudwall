using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Plays by itself on the moving island and measures what a player would see: how smoothly it and
/// others are drawn, how often the server corrects it, and whether attacks that look like hits are hits.
/// </summary>
public sealed class Autopilot : IPilot
{
    private const double WarmUpSeconds = 3;

    private readonly ClientSession _session;
    private readonly double _seconds;
    private readonly Random _random = new();
    private readonly List<double> _selfSpeed = [], _otherSpeed = [];
    private readonly Dictionary<uint, (ushort Frame, NVector3 Position)> _lastOther = [];
    private (ushort Frame, NVector3 Position) _lastSelf;
    private double _start = -1, _lastTick;
    private int _swings, _landed, _correctionsAtStart, _step;
    private float _yaw, _largestJoining;

    public Autopilot(ClientSession session, int seconds)
    {
        _session = session;
        _seconds = seconds;
        session.HitReceived += (attacker, _, _, _) => _landed += attacker == session.LocalId ? 1 : 0;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        var me = _session.Predicted;
        var buttons = Buttons.None;
        // Alternate between roaming near the middle and chasing the nearest player.
        bool chasing = _step / 150 % 2 == 1;
        if (chasing && Nearest(clock) is { } target)
        {
            NVector3 to = target - me.Position;
            _yaw = MathF.Atan2(-to.X, -to.Z);
            float distance = new Vector2(to.X, to.Z).Length();
            // Swing only when what's on screen looks like a clear hit. A tap needs a release in between.
            bool swing = distance < 1.6f && MathF.Abs(to.Y) < 1f && me.AttackCooldown <= 1 && (me.Flags & MoveFlags.AttackHeld) == 0;
            if (swing)
            {
                buttons |= Buttons.Attack;
                if (_start >= 0) _swings++;
            }
            return (distance > 1.0f ? new Vector2(0, 1) : Vector2.Zero, _yaw, buttons | Buttons.Sprint);
        }
        if (_step % 40 == 0)
            _yaw = me.Position.X * me.Position.X + me.Position.Z * me.Position.Z > 25 * 25
                ? MathF.Atan2(me.Position.X, me.Position.Z)
                : _random.NextSingle() * MathF.Tau;
        if (_step % 70 < 3) buttons |= Buttons.Jump;
        if (_step % 200 < 100) buttons |= Buttons.Sprint;
        return (new Vector2(0, 1), _yaw, buttons);
    }

    private NVector3? Nearest(double clock)
    {
        double view = _session.ViewTick(clock);
        return _session.Entities.Values.Select(e => e.Sample(view))
            .Where(p => p.Frame == _session.Predicted.Frame)
            .OrderBy(p => NVector3.DistanceSquared(p.Position, _session.Predicted.Position))
            .Select(p => (NVector3?)p.Position).FirstOrDefault();
    }

    /// <summary>Records one drawn frame. Returns true when finished.</summary>
    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        double now = tick * SimConfig.TickDelta, elapsed = (tick - _lastTick) * SimConfig.TickDelta;
        if (_start < 0)
        {
            _start = now + WarmUpSeconds;
            _correctionsAtStart = -1;
        }
        if (now >= _start && _correctionsAtStart < 0)
        {
            _correctionsAtStart = _session.Corrections;
            _largestJoining = _session.LargestCorrection;
            _swings = _landed = 0;
        }
        if (elapsed <= 0.001)
            return false;
        bool measure = now >= _start && elapsed < 0.1;
        if (measure && _lastSelf.Frame == frame)
            _selfSpeed.Add(Horizontal(local - _lastSelf.Position) / elapsed);
        double view = tick - SimConfig.InterpolationTicks;
        foreach (var (id, entity) in _session.Entities)
        {
            var pose = entity.Sample(view);
            if (measure && _lastOther.TryGetValue(id, out var last) && last.Frame == pose.Frame)
                _otherSpeed.Add(Horizontal(pose.Position - last.Position) / elapsed);
            _lastOther[id] = (pose.Frame, pose.Position);
        }
        _lastSelf = (frame, local);
        _lastTick = tick;
        return now > _start + _seconds;
    }

    private static double Horizontal(NVector3 v) => Math.Sqrt(v.X * v.X + v.Z * v.Z);

    public int Report()
    {
        // Nobody can move faster than a sprint, so anything drawn much faster is a visible jerk.
        const double jerk = Locomotion.SprintSpeed * 1.3;
        double selfJerks = Percent(_selfSpeed, jerk), otherJerks = Percent(_otherSpeed, jerk);
        int corrections = _session.Corrections - _correctionsAtStart;
        double hitRate = _swings == 0 ? 0 : 100.0 * _landed / _swings;
        GD.Print($"[autopilot] RESULT ping={_session.RoundTripMs}ms frame={_session.Predicted.Frame} frames={_selfSpeed.Count} " +
                 $"corrections={corrections} largest={(_session.LargestCorrection > _largestJoining ? $"{_session.LargestCorrection:0.000}m" : $"below {_largestJoining:0.000}m, which was while joining")} " +
                 $"self-jerks={selfJerks:0.00}% (max {_selfSpeed.DefaultIfEmpty().Max():0.0} m/s) " +
                 $"others-jerks={otherJerks:0.00}% (max {_otherSpeed.DefaultIfEmpty().Max():0.0} m/s) " +
                 $"swings={_swings} landed={_landed} ({hitRate:0}%)");
        return selfJerks < 0.5 && otherJerks < 0.5 && hitRate >= 90 ? 0 : 1;
    }

    private static double Percent(List<double> values, double limit) =>
        values.Count == 0 ? 100 : 100.0 * values.Count(v => v > limit) / values.Count;
}
