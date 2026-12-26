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
/// One strikes, first quickly and then heavily. The other holds a guard until it breaks, and then goes by nothing but what is on
/// the screen: once a weapon is raised, it first dodges and later parries. Both must agree on how every blow ended.
/// </summary>
public sealed class DuelPilot : IPilot
{
    private const int Blocks = 3, Dodges = 2, Parries = 2;
    /// <summary>A heavy strike is held this long, and answered this long after it was seen to begin.</summary>
    private const int HoldTicks = CombatRules.HeavyTicks + 2, AnswerTicks = 11;

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly bool _strikes;
    private readonly List<string> _problems = [];
    private readonly Dictionary<BlowResult, int> _blows = [];
    private readonly List<string> _order = [];
    /// <summary>For the defender: how many ticks after seeing the weapon go up, and after answering, each blow was heard of.</summary>
    private readonly List<string> _timing = [];
    private int _raisedAt, _answeredAt;
    private bool _ready;
    private int _step, _cycle, _sawRaised, _lost, _strikesBack, _doneAt;
    private bool _placed, _armed, _shot, _died;
    private readonly HashSet<string> _taken = [];

    public DuelPilot(ClientSession session, string role)
    {
        (_session, _role, _strikes) = (session, role, role == "duelist");
        session.HitReceived += (attacker, target, _, result) =>
        {
            // The defender strikes back after a parry.
            if ((attacker == session.LocalId) != _strikes)
            {
                _strikesBack++;
                return;
            }
            _blows[result] = Count(result) + 1;
            _order.Add($"{result}");
            _timing.Add($"{result}@{_step - _raisedAt}/{_step - _answeredAt}");
        };
        session.Hurt += (_, amount, _) => _lost += amount;
        session.Died += (_, _) => _died = true;
    }

    public string? Picture { get; private set; }

    private int Count(BlowResult result) => _blows.GetValueOrDefault(result);
    private RemoteEntity? Other => _session.Entities.Values.FirstOrDefault();
    private bool Finished => Count(BlowResult.Parried) >= Parries;

    private void Shoot(string name)
    {
        if (!_strikes && _taken.Add(name))
            Picture = name;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (_step < 45 || _session.Terrain == null)
            return default;
        if (!_placed)
        {
            _placed = true;
            foreach (string item in _strikes ? new[] { "club" } : ["stone_sword", "hide_cap", "hide_vest"])
                _session.GiveItem(_session.Data.Find(item)!.Index, 1);
            var (x, z) = FightPilot.Field(_session.Terrain);
            _session.Teleport(x + (_strikes ? 0.8f : -0.8f), z);
            return default;
        }
        if (!_armed && _step > 90)
        {
            _armed = true;
            foreach (string worn in new[] { "hide_cap", "hide_vest" })
                if (_session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == _session.Data.Find(worn)!.Index) is >= 0 and var slot)
                    _session.Wear(slot);
        }
        if (_step < 150 || Other is not { } other)
            return default;
        var seen = other.Sample(_session.ViewTick(clock));
        NVector3 to = seen.Position - _session.Predicted.Position;
        float yaw = MathF.Atan2(-to.X, -to.Z), distance = new Vector2(to.X, to.Z).Length();
        if (Finished || _died || _step > 30 * 60)
        {
            _doneAt = _doneAt == 0 ? _step : _doneAt;
            return (Vector2.Zero, yaw, Buttons.None);
        }
        var me = _session.Predicted;
        if (_strikes)
        {
            // Until the other is ready for it
            _ready |= (MoveState.FromSeen(seen.Flags) & MoveFlags.Guarding) != 0;
            if (!_ready)
                return (distance > 1.5f ? new Vector2(0, 1) : Vector2.Zero, yaw, Buttons.None);
            var closer = distance > 1.5f ? new Vector2(0, 1) : Vector2.Zero;
            // Someone who guards at a distance is not worth a blow.
            if (_cycle == 0 && (distance > 1.9f || me.AttackCooldown > 0 || me.Stagger > 0 || me.Stamina < 1500))
                return (closer, yaw, Buttons.None);
            bool heavy = Count(BlowResult.Blocked) >= Blocks;
            _cycle++;
            var press = _cycle <= (heavy ? HoldTicks : 1) ? Buttons.Attack : Buttons.None;
            if (_cycle >= (heavy ? 75 : 40))
                _cycle = 0;
            return (closer, yaw, press);
        }
        bool raised = (MoveState.FromSeen(seen.Flags) & MoveFlags.Winding) != 0;
        _sawRaised = raised ? _sawRaised + 1 : 0;
        _raisedAt = _sawRaised == 1 ? _step : _raisedAt;
        _answeredAt = _sawRaised == AnswerTicks ? _step : _answeredAt;
        if (Count(BlowResult.Broken) == 0)
        {
            if (me.Guarded > 20)
                Shoot("guard");
            return (Vector2.Zero, yaw, Buttons.Guard);
        }
        if (_sawRaised == AnswerTicks - 2)
            Shoot("raised");
        if (Count(BlowResult.Dodged) < Dodges)
            // Past them, or the blow would only miss for being too far away.
            return (new Vector2(0, 1) * (_sawRaised == AnswerTicks ? 1f : 0f), yaw, _sawRaised == AnswerTicks ? Buttons.Dodge : Buttons.None);
        if (Count(BlowResult.Parried) == 1)
            Shoot("parried");
        return (Vector2.Zero, yaw, _sawRaised >= AnswerTicks ? Buttons.Guard : Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        bool taken = _shot;
        _shot = Picture != null;
        if (taken)
            Picture = null;
        return _doneAt > 0 && _step > _doneAt + 30 && !_shot;
    }

    public int Report()
    {
        void Expect(bool ok, string problem)
        {
            if (!ok)
                _problems.Add(problem);
        }
        string all = string.Join(" ", _order);
        Expect(!_died, "died");
        Expect(Count(BlowResult.Blocked) >= Blocks && Count(BlowResult.Broken) >= 1 && Count(BlowResult.Dodged) >= Dodges && Count(BlowResult.Parried) >= Parries, $"not every way to end a blow came up: {all}");
        // One may slip through while the lag changes.
        Expect(Count(BlowResult.Hit) <= 2, $"{Count(BlowResult.Hit)} blows landed that should have been answered in time");
        foreach (string p in _problems)
            GD.Print($"[duel] {_role} PROBLEM: {p}");
        GD.Print($"[duel] RESULT role={_role} problems={_problems.Count} blows={all} | {string.Join(" ", _timing)} ping={_session.RoundTripMs} lost {_lost} health, corrections={_session.Corrections}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
