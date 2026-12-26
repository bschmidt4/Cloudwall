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
/// Checks animals that attack. "slayer" fights one kind after another with a spear, going by nothing but what is on the screen,
/// and eats herbs against poison. "bystander" stands some way off, must see every one of them fall and is left alone.
/// </summary>
public sealed class BeastPilot : IPilot
{
    private static readonly CreatureKind[] All = [CreatureKind.Boar, CreatureKind.Wolf, CreatureKind.Bear, CreatureKind.Scorpion, CreatureKind.Crawler];
    private static readonly string[] Outfit = ["stone_spear", "hide_cap", "hide_vest", "herb"];

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly bool _fights;
    private readonly BeastFighter _fighter;
    private readonly List<string> _problems = [], _deaths = [];
    private readonly Dictionary<uint, CreatureKind> _kinds = [];
    private readonly List<CreatureKind> _killed = [];
    private readonly HashSet<string> _taken = [];
    private readonly HashSet<Stance> _seen = [];
    private int _step, _turn, _since, _lost, _wounds, _poisoned, _cured, _doneAt;
    private bool _shot, _ready, _met;

    public BeastPilot(ClientSession session, string role)
    {
        (_session, _role, _fights, _fighter) = (session, role, role == "slayer", new BeastFighter(session));
        session.CreatureGone += (id, killed) =>
        {
            if (killed && _kinds.TryGetValue(id, out var kind))
                _killed.Add(kind);
        };
        session.CreatureHurt += (_, _) => _wounds++;
        session.Hurt += (_, amount, _) => _lost += amount;
        session.Died += (cause, _) =>
        {
            (_ready, _since) = (false, _step);
            _deaths.Add($"{cause}");
        };
    }

    public string? Picture { get; private set; }

    private int Slot(string id) => _session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == _session.Data.Find(id)!.Index);
    private bool Wears(string id) => _session.Pack.Worn.Any(s => !s.Empty && s.Item == _session.Data.Find(id)!.Index);

    private void Shoot(string name)
    {
        if (_taken.Add(name))
            Picture = name;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        foreach (var c in _session.Creatures.Values)
            _kinds[c.Id] = c.Kind;
        if (_step < 45 || _session.Terrain == null || _doneAt > 0)
            return default;
        double tick = _session.ViewTick(clock);
        foreach (var c in _session.Creatures.Values)
            _seen.Add(c.Trail.LegAt(tick).Stance);
        var (x, z) = FightPilot.Field(_session.Terrain);
        int waited = _step - _since;
        if (!_fights)
        {
            if (waited == 45)
                _session.Teleport(x, z + 26f);
            int awake = _session.Entities.Values.Count(e => e.Slumber == Slumber.Awake);
            _met |= awake > 0;
            // It leaves after the other one, having heard of everything.
            if (_met && awake == 0 && _killed.Count >= All.Length || _step > 30 * 130)
                _doneAt = _step;
            return default;
        }
        if (_turn == All.Length || _step > 30 * 125)
        {
            _doneAt = _step;
            return default;
        }
        if (!_ready)
        {
            // They lose everything when they die, and get it again.
            if (waited == 50)
                foreach (string item in Outfit)
                    if (Slot(item) < 0 && !Wears(item))
                        _session.GiveItem(_session.Data.Find(item)!.Index, item == "herb" ? 6 : 1);
            if (waited == 80)
                foreach (string item in Outfit)
                    if (item.StartsWith("hide") && Slot(item) is >= 0 and var worn)
                        _session.Wear(worn);
            if (waited == 90)
                _session.Teleport(x, z);
            if (waited == 110)
                _session.Hold(Math.Max(0, Slot("stone_spear")));
            if (waited == 130)
            {
                // The one that killed them may still be there.
                if (!_session.Creatures.Values.Any(c => c.Kind == All[_turn] && NVector3.Distance(c.PositionAt(tick, _session.Terrain), _session.Predicted.Position) < 40f))
                    _session.Summon(All[_turn]);
                _ready = true;
            }
            return default;
        }
        if (_killed.Contains(All[_turn]))
        {
            _turn++;
            (_ready, _since) = (false, _step - 85);
            return default;
        }
        if (_session.Vitals is { Poison: > 0f } && Slot("herb") is >= 0 and var herb && _step % 15 == 0)
        {
            _poisoned++;
            _session.Eat(herb);
        }
        else if (_poisoned > 0 && _session.Vitals is { Poison: 0f })
            _cured = 1;
        _fighter.Only = All[_turn];
        var play = _fighter.Decide(clock);
        if (_fighter.Foe is { } foe && foe.Kind == All[_turn] && foe.Trail.LegAt(tick) is var leg && tick - leg.Start > 5)
            Shoot($"{foe.Kind}-{leg.Stance}".ToLowerInvariant());
        return (new Vector2(play.X, play.Y), play.Yaw, play.Buttons);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        bool taken = _shot;
        _shot = Picture != null;
        if (taken)
            Picture = null;
        return _doneAt > 0 && _step > _doneAt + 45 && !_shot;
    }

    public int Report()
    {
        void Expect(bool ok, string problem)
        {
            if (!ok)
                _problems.Add(problem);
        }
        foreach (var kind in All)
            Expect(_killed.Contains(kind), $"no {kind} was killed");
        Expect(_seen.Contains(Stance.Readies) && _seen.Contains(Stance.Strikes) && _seen.Contains(Stance.Warns), $"saw only {string.Join(" ", _seen)}");
        // Even careful people make mistakes with a lag like that.
        Expect(_deaths.Count <= (_fights ? 2 : 0), $"died {_deaths.Count} times");
        Expect(_fights || _lost == 0, $"lost {_lost} health just by standing there");
        Expect(_poisoned == 0 || _cured == 1, "no herb helped against the poison");
        foreach (string p in _problems)
            GD.Print($"[beast] {_role} PROBLEM: {p}");
        GD.Print($"[beast] RESULT role={_role} problems={_problems.Count} killed={string.Join(" ", _killed)} | {_wounds} blows seen, lost {_lost} health, died {string.Join(" ", _deaths)}, cured={_cured} after {_step / 30} s ping={_session.RoundTripMs} corrections={_session.Corrections}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
