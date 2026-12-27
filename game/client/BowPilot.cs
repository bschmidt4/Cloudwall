using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// One runs back and forth, and the other shoots at them from 25 m away: once right at them, which must miss, and then as far ahead
/// of them as the arrow needs, going by nothing but what is on the screen. Then the runner stops an arrow with a shield, and
/// the archer picks one up again.
/// </summary>
public sealed class BowPilot : IPilot
{
    private const int Led = 4, NeededHits = 3, HalfWay = 13;
    private const float Away = 25f;

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly bool _shoots;
    private readonly List<string> _problems = [], _notes = [];
    private readonly List<(double Tick, NVector3 At)> _seen = [];
    private int _step, _stage, _since, _shots, _hits, _blocked, _ended, _lost, _rest, _stuck;
    private bool _placed, _dressed, _done, _shot, _died, _right, _sawBow;
    private (float X, float Z) _range;
    private readonly HashSet<string> _taken = [];

    public BowPilot(ClientSession session, string role)
    {
        (_session, _role, _shoots) = (session, role, role == "archer");
        session.HitReceived += (_, _, _, result) =>
        {
            _hits += result == BlowResult.Hit ? 1 : 0;
            _blocked += result == BlowResult.Blocked ? 1 : 0;
        };
        session.ArrowEnded += arrow =>
        {
            _ended++;
            _stuck += arrow.End == ArrowEnd.Stuck ? 1 : 0;
        };
        session.Hurt += (_, amount, _) => _lost += amount;
        session.Died += (_, _) => _died = true;
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = 0f;

    private RemoteEntity? Other => _session.Entities.Values.FirstOrDefault();
    private int Arrows => _session.Pack.CountOf(_session.Data.Find("arrow")!.Index);

    /// <summary>A place to stand with an open, fairly level field in front, towards -Z.</summary>
    internal static (float X, float Z) Range(TerrainMap map)
    {
        for (int x = -900; x < 900; x += 9)
            for (int z = -900; z < 900; z += 9)
            {
                float y = map.HeightAt(x, z);
                if (float.IsNaN(y) || map.Land.Starts.Any(s => new Vector2(s.X - x, s.Z - z).Length() < 110f))
                    continue;
                bool open = true;
                for (int dz = 2; dz >= -(int)Away - 3 && open; dz--)
                    for (int dx = -HalfWay - 2; dx <= HalfWay + 2 && open; dx++)
                        // Only what lies between them, and the strip the other runs along
                        if (Math.Abs(dx) <= 3 + -dz * (HalfWay + 2) / (int)Away)
                            open = MathF.Abs(map.HeightAt(x + dx, z + dz) - y) < 1.1f && !map.Land.HasWater(x + dx, z + dz) && !map.Flora.Covers(x + dx, z + dz);
                if (open)
                    return (x, z);
            }
        return (0, 0);
    }

    private void Next(string note = "")
    {
        if (note != "")
            _notes.Add(note);
        (_stage, _since) = (_stage + 1, _step);
    }

    private void Shoot(string name)
    {
        if (_taken.Add(name))
            Picture = name;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (_step < 45 || _session.Terrain == null || _done)
            return default;
        if (!_placed)
        {
            _placed = true;
            _range = Range(_session.Terrain);
            foreach (var (item, count) in _shoots ? new[] { ("bow", 1), ("arrow", 20) } : [("wooden_shield", 1), ("hide_cap", 1), ("hide_vest", 1)])
                _session.GiveItem(_session.Data.Find(item)!.Index, count);
            _session.Teleport(_range.X - (_shoots ? 0 : HalfWay), _range.Z - (_shoots ? 0 : Away));
            _right = true;
            return default;
        }
        if (!_dressed && _step > 90)
        {
            _dressed = true;
            for (int i = 0; !_shoots && i < 3; i++)
                _session.Wear(i);
        }
        if (_step > 30 * 75)
        {
            _problems.Add($"stuck at stage {_stage} after {_shots} shots, for {_step - _since} ticks, {Arrows} arrows of {_least}, near: {string.Join(" ", _session.Objects.Values.Select(o => NVector3.Distance(o.Latest.Position, _session.Predicted.Position).ToString("0.0")))}");
            _done = true;
        }
        if (_step < 150)
            return default;
        // The runner leaves once their shield has stopped an arrow, and then the archer goes on alone.
        if (Other is not { } other)
            return _shoots && _blocked > 0 ? Collect() : default;
        return _shoots ? Archer(other, clock) : Runner(other, clock);
    }

    private (Vector2, float, Buttons) Runner(RemoteEntity archer, double clock)
    {
        _sawBow |= archer.Held != null;
        var me = _session.Predicted.Position;
        // An empty hand means that it is time for the shield.
        if (_stage == 0 && _sawBow && archer.Held == null)
            Next();
        if (_stage > 0)
        {
            var to = archer.Sample(_session.ViewTick(clock)).Position - me;
            if (_blocked > 0 && _step - _since > 90)
                _done = true;
            return (Vector2.Zero, MathF.Atan2(-to.X, -to.Z), Buttons.Guard);
        }
        if (_rest > 0)
        {
            _rest--;
            return (Vector2.Zero, 0f, Buttons.None);
        }
        float goal = _range.X + (_right ? HalfWay : -HalfWay);
        if (_right ? me.X >= goal : me.X <= goal)
            (_right, _rest) = (!_right, 45);
        return (new Vector2(_right ? 1f : -1f, 0f), 0f, Buttons.Sprint);
    }

    private (Vector2, float, Buttons) Archer(RemoteEntity runner, double clock)
    {
        int waited = _step - _since;
        double view = _session.ViewTick(clock);
        var at = runner.Sample(view).Position;
        _seen.Add((view, at));
        if (_seen.Count > 9)
            _seen.RemoveAt(0);
        var way = (at - _seen[0].At) / (float)Math.Max(0.01, (view - _seen[0].Tick) * SimConfig.TickDelta);
        var me = _session.Predicted;
        bool drawn = me.DrawTicks > 0 && me.Windup >= me.DrawTicks;
        if (_session.Arrows.Any(a => a.Owner == _session.LocalId && view - a.Flight.Birth > 5))
            Shoot("flying");
        switch (_stage)
        {
            case 0:
            {
                bool leads = _shots > 0;
                if (_shots > Led)
                {
                    if (waited > 60)
                        Next($"{_hits} of {Led} hit a runner");
                    break;
                }
                var (yaw, pitch, seconds) = Aim(at + new NVector3(0f, 1.1f, 0f), leads ? way : default);
                Pitch = pitch;
                // Not when they are about to turn around, which nobody could know.
                float then = at.X + way.X * (seconds + 0.25f) - _range.X;
                bool steady = MathF.Abs(way.X) > 7.2f && _seen.All(s => MathF.Abs(s.At.X - _range.X) < HalfWay - 0.5f) && MathF.Abs(then) < HalfWay - 0.5f;
                if (drawn)
                    Shoot("drawn");
                if (!drawn || !steady || waited < 45)
                    return (Vector2.Zero, yaw, Buttons.Attack);
                _shots++;
                _since = _step;
                if (_shots == 2)
                    _notes.Add($"aimed right at them: {_hits} hits");
                return (Vector2.Zero, yaw, Buttons.None);
            }
            case 1:
                if (waited == 1)
                    _session.Hold(3);
                if (waited == 60)
                    _session.Hold(0);
                if (waited > 90)
                    Next();
                break;
            case 2:
            {
                var (yaw, pitch, _) = Aim(at + new NVector3(0f, 1.1f, 0f), default);
                Pitch = pitch;
                if (_blocked > 0)
                {
                    Next("stopped by a shield");
                    break;
                }
                return (Vector2.Zero, yaw, drawn && waited > 45 ? Buttons.None : Buttons.Attack);
            }
            case 3:
                return Collect();
        }
        return (Vector2.Zero, 0f, Buttons.None);
    }

    /// <summary>Shoots at the ground close by until an arrow stays whole, and picks it up.</summary>
    private (Vector2, float, Buttons) Collect()
    {
        if (_stage == 2)
            Next("stopped by a shield");
        int waited = _step - _since;
        var me = _session.Predicted;
        bool drawn = me.DrawTicks > 0 && me.Windup >= me.DrawTicks;
        // Into the ground close by
        Pitch = -0.35f;
        if (waited > 30 && _stuck > 0 && _session.Objects.Values.Where(o => o.Kind == ObjectKind.Drop && NVector3.Distance(o.Latest.Position, me.Position) < 14f)
            .MinBy(o => NVector3.Distance(o.Latest.Position, me.Position)) is { } arrow)
        {
            var to = arrow.Latest.Position - me.Position;
            if (new Vector2(to.X, to.Z).Length() > 1.5f)
                return (new Vector2(0, 1), MathF.Atan2(-to.X, -to.Z), Buttons.None);
            if (waited % 10 == 0)
                _session.PickUp(arrow.Id);
            if (Arrows > _least)
            {
                Next($"picked up {Arrows - _least}");
                _done = true;
            }
            return (Vector2.Zero, 0f, Buttons.None);
        }
        if (Arrows > _least)
        {
            Next($"picked up {Arrows - _least}");
            _done = true;
            return (Vector2.Zero, 0f, Buttons.None);
        }
        _least = Math.Min(_least, Arrows);
        return (Vector2.Zero, 0f, drawn ? Buttons.None : waited > 60 ? Buttons.Attack : Buttons.None);
    }

    private int _least = int.MaxValue;

    /// <summary>Which way to shoot to hit something that moves on as it does now.</summary>
    private (float Yaw, float Pitch, float Seconds) Aim(NVector3 at, NVector3 way)
    {
        float speed = _session.Data.Find("bow")!.Bow!.Speed, seconds = 0f, yaw = 0f, pitch = 0f;
        for (int i = 0; i < 6; i++)
        {
            var to = at + way * seconds - ArrowFlight.Shoulder(_session.Predicted.Position, yaw);
            float far = new Vector2(to.X, to.Z).Length();
            (yaw, pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y + ArrowFlight.Gravity / 2f * seconds * seconds, far));
            seconds = far / (speed * MathF.Cos(pitch));
        }
        return (yaw, pitch, seconds);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        bool taken = _shot;
        _shot = Picture != null;
        if (taken)
            Picture = null;
        return _done && !_shot;
    }

    public int Report()
    {
        void Expect(bool ok, string problem)
        {
            if (!ok)
                _problems.Add(problem);
        }
        Expect(!_died, "died");
        Expect(_hits is >= NeededHits and <= Led, $"{_hits} of {Led} arrows hit the runner");
        Expect(_blocked >= 1, "the shield stopped nothing");
        if (_shoots)
            Expect(_notes.Contains("aimed right at them: 0 hits"), "an arrow aimed right at the runner should have come too late");
        else
        {
            var data = _session.Data;
            float each = (data.Find("bow")!.Bow!.Damage + data.Find("arrow")!.Arrow!.Damage) * (1f - data.Find("hide_cap")!.Armor - data.Find("hide_vest")!.Armor);
            Expect(MathF.Abs(_lost - _hits * each) <= _hits + 0.1f, $"{_hits} arrows took {_lost} health");
            Expect(_ended >= Led + 2, $"saw only {_ended} arrows");
        }
        foreach (string p in _problems)
            GD.Print($"[bow] {_role} PROBLEM: {p}");
        GD.Print($"[bow] RESULT role={_role} problems={_problems.Count} hits={_hits} blocked={_blocked} arrows={_ended} lost={_lost} {string.Join(", ", _notes)} ping={_session.RoundTripMs} corrections={_session.Corrections} largest={_session.LargestCorrection:0.00}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
