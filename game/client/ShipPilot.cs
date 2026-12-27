using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "deckhand": one of several who walk all over a ship that flies in curves, climbs and stops. They run, jump, take the stairs, climb the wall of the
/// cabin and go inside, all along the ship's own axes, and in the end they stand still and say where they see each other.
/// </summary>
public sealed class ShipPilot(ClientSession session, string name, int people, ShipField drawn) : IPilot
{
    /// <summary>When they stop walking about, and when they compare, by the clock of the server.</summary>
    private const uint StopsAt = 78 * SimConfig.TickRate, ComparesAt = 86 * SimConfig.TickRate;
    private enum How { Walk, Run, Jump, Climb }

    /// <summary>Along the axes of the ship.</summary>
    private static readonly (How How, NVector3 To)[] Round =
    [
        (How.Walk, new(-3f, 0f, -11f)), (How.Run, new(3f, 0f, -11f)), (How.Jump, new(3f, 0f, -4f)), (How.Walk, new(3f, 0f, 0f)), (How.Walk, new(3f, TestShip.Upper, 6f)),
        (How.Walk, new(-3f, TestShip.Upper, 12f)), (How.Run, new(3f, TestShip.Upper, 6.5f)), (How.Walk, new(3f, 0f, 0f)), (How.Walk, new(0f, 0f, 2f)), (How.Walk, new(0f, 0f, 9f)),
        (How.Walk, new(0f, 0f, 2f)), (How.Walk, new(-3f, 0f, 2f)), (How.Climb, new(-3f, TestShip.Upper, 6f)), (How.Walk, new(3f, TestShip.Upper, 6.5f)), (How.Walk, new(3f, 0f, 0f)),
        (How.Jump, new(0f, 0f, -8f)),
    ];

    private readonly List<string> _problems = [];
    private readonly HashSet<uint> _seen = [];
    /// <summary>Which part of the round each begins with. All of these can be reached from the deck.</summary>
    private int First => new[] { 0, 3, 8, 11 }[Number % 4];
    private int _step, _next, _since, _rounds, _corrections, _aboardFor;
    private float _largest;
    private bool _done;
    private int Number => name.Length > 0 && char.IsDigit(name[^1]) ? name[^1] - '0' : 0;

    /// <summary>Where each of them stands in the end.</summary>
    private NVector3 Mark => new(Number % 2 * 3f - 1.5f, 0f, -9f + Number / 2 * 3f);

    public string? Picture { get; private set; }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_step, Picture) = (_step + 1, null);
        if (_step < 30 || _done)
            return default;
        double tick = session.FrameTick(clock);
        if (session.Frames.Ships.FirstOrDefault() is not { } ship)
            return Fail("knows of no ship");
        var at = ship.PlacedAt(tick, session.Frames);
        ref readonly var me = ref session.Predicted;
        if (me.Frame != ship.Id)
        {
            if (_aboardFor > 0)
                return Fail($"fell off after {_aboardFor / SimConfig.TickRate} s, on the way to {Round[_next]}, now at {at.ToLocal(session.Here)} from it");
            if (_step % 30 == 0)
                session.Teleport(at.Middle.X, at.Middle.Z);
            return _step > 30 * 30 ? Fail("never got aboard") : default;
        }
        _aboardFor++;
        if (_aboardFor == 45)
            (_corrections, _next, _since, drawn.LargestJump) = (session.Corrections, First, _step, 0f);
        if (_aboardFor < 45)
            return default;
        if (session.Corrections > _corrections && session.VisualOffset.Length() is var off && off > _largest)
        {
            GD.Print($"[deck] {name} corrected by {off:0.000} m at {me.Position} going {Round[_next].How} to {Round[_next].To}: {session.LastCorrection.Item1.Position} -> {session.LastCorrection.Item2.Position}, flags {session.LastCorrection.Item1.Flags} -> {session.LastCorrection.Item2.Flags}");
            _largest = off;
        }
        if (tick >= StopsAt)
            return Compare(tick, at);
        var (how, to) = Round[_next];
        var way = to - me.Position;
        if (new NVector3(way.X, 0f, way.Z).Length() < 0.5f && MathF.Abs(way.Y) < 0.6f && !me.Climbing)
        {
            (_next, _since) = ((_next + 1) % Round.Length, _step);
            _rounds += _next == First ? 1 : 0;
            return Decide(clock);
        }
        if (_step - _since > 20 * SimConfig.TickRate)
            return Fail($"stuck at {me.Position} on the way to {Round[_next]}");
        if (_aboardFor % 300 == Number * 60)
            Picture = $"deck-{name}-{_aboardFor / 300}";
        var buttons = how switch
        {
            How.Run => Buttons.Sprint,
            How.Jump when _step % 20 < 2 => Buttons.Jump,
            How.Climb when !me.Climbing && way.Z < 3f && _step % 10 < 3 => Buttons.Jump,
            _ => Buttons.None,
        };
        return (new Vector2(0f, 1f), at.FacingOut(MathF.Atan2(-way.X, -way.Z)), buttons);
    }

    private (Vector2, float, Buttons) Compare(double tick, in Placed at)
    {
        ref readonly var me = ref session.Predicted;
        var way = Mark - me.Position;
        // Down from the upper deck and out of the cabin first
        if (me.Position.Y > 0.5f || me.Position.Z > 3f)
            way = (me.Position.Y > 0.5f ? me.Position is { X: > 2f, Z: < 7f } ? new NVector3(3f, 0f, -1f) : new NVector3(3f, 0f, 6.5f) : MathF.Abs(me.Position.X) < 0.4f ? new NVector3(0f, 0f, 1f) : new NVector3(0f, 0f, 8f)) - me.Position;
        way.Y = 0f;
        if (tick < ComparesAt)
            return way.Length() < 0.1f ? default : (new Vector2(0f, Mathf.Min(1f, way.Length())), at.FacingOut(MathF.Atan2(-way.X, -way.Z)), Buttons.None);
        GD.Print(FormattableString.Invariant($"[stands] {session.LocalId} {me.Position.X:0.000} {me.Position.Y:0.000} {me.Position.Z:0.000}"));
        foreach (var (id, other) in session.Entities)
            if (other.Sample(double.MaxValue) is var pose && pose.Frame == me.Frame && _seen.Add(id))
                GD.Print(FormattableString.Invariant($"[sees] {id} {pose.Position.X:0.000} {pose.Position.Y:0.000} {pose.Position.Z:0.000}"));
        if (_seen.Count != people - 1)
            _problems.Add($"sees {_seen.Count} others aboard, not {people - 1}");
        _done = true;
        return default;
    }

    private (Vector2, float, Buttons) Fail(string problem)
    {
        _problems.Add(problem);
        _done = true;
        return default;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[deck] {name} PROBLEM: {p}");
        GD.Print(FormattableString.Invariant($"[deck] RESULT {name} problems={_problems.Count} corrections={session.Corrections - _corrections} largest={_largest:0.000} late={session.LargestShipJump:0.000} drawn={drawn.LargestJump:0.000} rounds={_rounds} seconds={_aboardFor / SimConfig.TickRate}"));
        return _problems.Count == 0 ? 0 : 1;
    }
}
