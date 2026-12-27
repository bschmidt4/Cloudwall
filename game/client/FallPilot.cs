using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks the end of an island that breaks loose, on a server with --falls-in. "sinker" walks about on it all the way down and must be lost
/// with it. "leaper" runs off its edge while it falls, and must get away with a glider.
/// </summary>
public sealed class FallPilot : IPilot
{
    /// <summary>How long after it broke loose the leaper runs, in seconds.</summary>
    private const float Runs = 5f;

    private readonly ClientSession _session;
    private readonly bool _leaps;
    private readonly List<string> _problems = [];
    private MovingFrame? _island;
    private IslandShape _shape = null!;
    private int _step, _corrections = -1, _before, _flew, _seen;
    private float _worst, _deepest, _least = float.MaxValue;
    private bool _done;

    public FallPilot(ClientSession session, string role)
    {
        (_session, _leaps) = (session, role == "leaper");
        session.Died += (cause, _) =>
        {
            if (_leaps || cause != DeathCause.Lost)
                _problems.Add($"died of {cause}");
            _done = true;
        };
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        double tick = _session.FrameTick(clock);
        if (++_step < 40 || _session.Terrain == null || _done)
            return default;
        if (_island == null)
        {
            _island = _session.Frames.All.Where(f => f.FallsAt != 0).MinBy(f => f.Id);
            if (_island == null)
            {
                _problems.Add("no island falls");
                _done = true;
                return default;
            }
            _shape = IslandShape.Of(_island.ShapeSeed, _island.Radius);
            if (_leaps)
                _session.GiveItem(_session.Data.Items.First(i => i.Glide > 0f).Index, 1);
            // Both start close to the edge, where nothing is in the way.
            float angle = Enumerable.Range(0, 48).Select(i => i * MathF.Tau / 48f).First(a => Enumerable.Range(0, 12).All(i =>
                Edge(a) - i is var far && _shape.GroundAt(MathF.Cos(a) * far, MathF.Sin(a) * far) is var y && !_shape.Covers(new NVector2(MathF.Cos(a), MathF.Sin(a)) * far, 0.7f)
                && MathF.Abs(y - _shape.GroundAt(MathF.Cos(a) * (far - 1f), MathF.Sin(a) * (far - 1f))) < 0.8f));
            _way = new NVector2(MathF.Cos(angle), MathF.Sin(angle));
            var at = _way * (Edge(angle) - 9f);
            var middle = _island.PositionAt(tick);
            _session.Teleport(middle.X + at.X, middle.Z + at.Y);
            _before = _step;
        }
        var me = _session.Predicted;
        double fell = (tick - _island.FallsAt) * SimConfig.TickDelta;
        if (_step == _before + 45)
        {
            _corrections = _session.Corrections;
            if (me.Frame != _island.Id)
                _problems.Add($"isn't aboard, but at {me.Position} on {me.Frame}");
        }
        if (_corrections >= 0 && _session.Corrections > _seen && _session.VisualOffset.Length() is var slip)
        {
            _worst = MathF.Max(_worst, slip);
            var (thought, was) = _session.LastCorrection;
            if (slip > 0.05f)
                GD.Print($"[fall]   corrected by {slip:0.00} m, {fell:0.0} s into the fall: {thought.Frame} {thought.Position} {thought.Velocity} {thought.Flags}, really {was.Frame} {was.Position} {was.Velocity} {was.Flags}");
        }
        _seen = _session.Corrections;
        if (me.Frame == _island.Id && fell > 0)
            (_deepest, _least) = (MathF.Max(_deepest, _island.Origin.Y - _island.PositionAt(tick).Y), MathF.Min(_least, _shape.GroundAt(me.Position.X, me.Position.Z) is var y && float.IsNaN(y) ? _least : me.Position.Y - y));
        if (fell > MovingFrame.FallTicks * SimConfig.TickDelta + 5)
        {
            _problems.Add("is still there");
            _done = true;
        }
        if (_corrections < 0)
            return default;
        if (!_leaps)
        {
            // Up and down that way, with a jump now and then
            return (new Vector2(0f, 1f), _step / 30 % 2 == 0 ? Outward + MathF.PI : Outward, _step % 90 < 3 ? Buttons.Jump : Buttons.None);
        }
        if (fell < Runs)
            return (Vector2.Zero, Outward, Buttons.None);
        if (me.Gliding && me.Frame == 0 && ++_flew > 150)
            _done = true;
        else if (fell > Runs + 25)
        {
            _problems.Add($"never got away, at {me.Position} on {me.Frame}, {me.Flags}");
            _done = true;
        }
        bool falling = !me.Grounded && !me.Gliding && me.AirTicks > 12;
        return (new Vector2(0f, 1f), Outward, falling && _step % 10 < 3 ? Buttons.Jump : Buttons.None);
    }

    private NVector2 _way;
    private float Outward => MathF.Atan2(-_way.X, -_way.Y);

    private float Edge(float angle)
    {
        float far = _shape.Radius;
        while (far > 0f && float.IsNaN(_shape.GroundAt(MathF.Cos(angle) * far, MathF.Sin(angle) * far)))
            far -= 0.5f;
        return far;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        int often = _session.Corrections - Math.Max(0, _corrections);
        // A late packet or two cost nobody more than a small slip.
        if (_worst > 0.4f || often > 6)
            _problems.Add($"was corrected {often} times by up to {_worst:0.00} m");
        if (_deepest < (_leaps ? 2f : 250f))
            _problems.Add($"only sank {_deepest:0} m");
        if (_least < -0.3f)
            _problems.Add($"was {-_least:0.0} m in the ground");
        foreach (string problem in _problems)
            GD.Print($"[fall] {(_leaps ? "leaper" : "sinker")} PROBLEM: {problem}");
        GD.Print(FormattableString.Invariant($"[fall] RESULT role={(_leaps ? "leaper" : "sinker")} problems={_problems.Count} corrections={often} largest={_worst:0.000} m, sank {_deepest:0} m aboard"));
        return Math.Min(_problems.Count, 100);
    }
}
