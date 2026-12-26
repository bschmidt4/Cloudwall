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
/// Two people try to hurt each other where new players arrive, which does nothing, and then further away, where the one with
/// an axe wins against bare fists. The loser's things are left behind. Afterwards the winner drops a log on the other, and
/// jumps off a cliff.
/// </summary>
public sealed class FightPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly bool _winner;
    private readonly List<string> _problems = [], _notes = [];
    private int _step, _stage, _since, _hits, _hitsTaken, _kills, _lost, _downSeen;
    private readonly List<(DeathCause Cause, int Amount)> _wounds = [];
    private DeathCause? _died;
    private float _healthBefore;
    private bool _done, _shot;

    public FightPilot(ClientSession session, string role)
    {
        (_session, _role, _winner) = (session, role, role == "fighter");
        session.HitReceived += (attacker, _, killed, _) =>
        {
            _hits += attacker == session.LocalId ? 1 : 0;
            _hitsTaken += attacker == session.LocalId ? 0 : 1;
            _kills += killed && attacker == session.LocalId ? 1 : 0;
        };
        session.Hurt += (cause, amount, _) =>
        {
            _wounds.Add((cause, amount));
            _lost += amount;
        };
        session.Died += (cause, _) => _died = cause;
    }

    public string? Picture { get; private set; }

    private NVector3 Me => _session.Predicted.Position;
    private float Health => _session.Vitals?.Health ?? 0f;
    private RemoteEntity? Other => _session.Entities.Values.FirstOrDefault();

    private void Next(string note = "")
    {
        if (note != "")
            _notes.Add(note);
        (_stage, _since) = (_stage + 1, _step);
    }

    private void Expect(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    /// <summary>Level ground out of reach of the peace around the starts.</summary>
    internal static (float X, float Z) Field(Cloudwall.Shared.World.TerrainMap map)
    {
        var start = map.Land.Starts[0];
        for (int ring = 75; ring < 400; ring += 5)
            for (int i = 0; i < 48; i++)
            {
                float x = start.X + ring * MathF.Cos(i * MathF.Tau / 48f), z = start.Z + ring * MathF.Sin(i * MathF.Tau / 48f), y = map.HeightAt(x, z);
                bool level = !map.Land.Starts.Any(s => new Vector2(s.X - x, s.Z - z).Length() < 70f);
                for (int dx = -6; dx <= 6 && level; dx += 2)
                    for (int dz = -6; dz <= 6 && level; dz += 2)
                        level = MathF.Abs(map.HeightAt(x + dx, z + dz) - y) < 0.8f && !map.Land.HasWater((int)x + dx, (int)z + dz) && !map.Flora.Covers((int)x + dx, (int)z + dz);
                if (level)
                    return (x, z);
            }
        return (start.X, start.Z);
    }

    /// <summary>A place to stand with a drop of 7 to 11 m right in front, and the yaw towards it.</summary>
    private (float X, float Z, float Yaw)? Cliff()
    {
        var map = _session.Terrain!;
        for (int x = -900; x < 900; x += 3)
            for (int z = -900; z < 900; z += 3)
            {
                float y = map.HeightAt(x, z);
                if (float.IsNaN(y) || map.Land.HasWater(x, z) || map.Flora.Covers(x, z) || map.Land.Starts.Any(s => new Vector2(s.X - x, s.Z - z).Length() < 70f))
                    continue;
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    // Level before it and after it, and steep between.
                    float At(float far) => map.HeightAt(x + dx * far, z + dz * far);
                    if (MathF.Abs(At(-2f) - y) < 0.7f && y - At(5f) is > 7f and < 11f && MathF.Abs(At(5f) - At(8f)) < 1.5f && !map.Land.HasWater(x + dx * 5, z + dz * 5)
                        && !map.Land.HasWater(x + dx * 8, z + dz * 8))
                        return (x, z, MathF.Atan2(-dx, -dz));
                }
            }
        return null;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (_step < 45 || _done || _session.Terrain == null)
            return default;
        int waited = _step - _since;
        if (waited > 30 * 45)
        {
            _problems.Add($"stuck at stage {_stage} with {Health:0} health, {_hits} hits, {_hitsTaken} taken");
            _done = true;
            return default;
        }
        var other = Other;
        var there = other?.Sample(_session.ViewTick(clock)).Position ?? Me;
        var to = there - Me;
        float yaw = MathF.Atan2(-to.X, -to.Z), distance = new Vector2(to.X, to.Z).Length();
        // Runs up to the other and swings for as long as the button is down.
        (Vector2, float, Buttons) Fight() => other == null ? default : (distance > 1.2f ? new Vector2(0, 1) : Vector2.Zero, yaw, distance < 1.9f ? Buttons.Attack : Buttons.None);
        switch (_stage)
        {
            case 0:
                if (_winner)
                    _session.GiveItem(_session.Data.Find("stone_axe")!.Index, 1);
                else
                    _session.GiveItem(_session.Data.Find("stone")!.Index, 7);
                Next();
                break;
            case 1 when other != null:
                // Where newcomers arrive, blows land but do nothing.
                if (_hits >= 3 && _hitsTaken >= 3)
                {
                    Expect(_wounds.Count == 0, $"was hurt where new players arrive: {string.Join(", ", _wounds)}");
                    Next("peace");
                    var (x, z) = Field(_session.Terrain!);
                    _session.Teleport(x + (_winner ? 1.5f : -1.5f), z);
                    break;
                }
                return Fight();
            case 2 when waited == 60:
                (_hits, _hitsTaken, _lost, _healthBefore) = (0, 0, 0, Health);
                break;
            case 2 when waited > 60:
                if (_hitsTaken == 4 && !_shot && !_winner)
                    Picture = "hurt";
                if (_winner ? _kills > 0 : _died != null)
                {
                    int blows = _winner ? _hits : _hitsTaken, taken = _winner ? _hitsTaken : _hits;
                    var rules = _session.Data.Combat!;
                    Expect(blows == (int)Vitals.Full / rules.ToolDamage, $"it took {blows} blows");
                    if (_winner)
                        Expect(_lost == _hitsTaken * rules.FistDamage && Health <= Vitals.Full - _lost + 1f, $"{_hitsTaken} blows took {_lost}, and {Health:0} health is left");
                    else
                        Expect(_died == DeathCause.Slain, $"died of {_died}");
                    Next($"{(_winner ? "won" : "lost")} after {blows} blows against {taken}, health {Health:0}");
                    break;
                }
                return Fight();
            case 3 when waited > 60:
                if (_winner)
                {
                    // Everything the other carried lies here.
                    if (_session.Pack.CountOf(_session.Data.Find("stone")!.Index) == 7)
                        Next("took their things");
                    else if (waited % 15 == 0 && _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Drop) is { } bag)
                        _session.PickUp(bag.Id);
                    break;
                }
                Expect(_session.Pack.Empty, "still has something after dying");
                Expect(Health >= 99f, $"woke up with {Health:0} health");
                var (fx, fz) = Field(_session.Terrain!);
                _session.Teleport(fx, fz);
                _wounds.Clear();
                Next();
                break;
            case 4:
                if (_winner)
                {
                    _downSeen += other != null && (MoveState.FromSeen(other.Sample(_session.ViewTick(clock)).Flags) & MoveFlags.Down) != 0 ? 1 : 0;
                    // Out of the way of the log, but close enough to throw it. The other stands still by now.
                    if (other != null && waited == 30)
                        _session.Teleport(there.X + 8f, there.Z);
                    if (other != null && waited % 90 == 80 && _downSeen == 0)
                        _session.DropLog(there + new NVector3(0f, 5f, 0f));
                    if (_downSeen > 10)
                        Next("saw them go down");
                    break;
                }
                if (_wounds.Count > 0)
                {
                    if (_session.Predicted.Down > 0)
                        _downSeen++;
                    if (_downSeen == 12)
                        Picture = "down";
                    if (_session.Predicted.Down == 0 && waited > 60 && _downSeen > 0)
                    {
                        Expect(_wounds.All(w => w.Cause == DeathCause.Crushed), $"the log did {string.Join(", ", _wounds)}");
                        Next($"knocked down by a log for {_wounds[0].Amount}, {_downSeen} ticks");
                        _done = true;
                    }
                }
                break;
            case 5:
                if (Cliff() is not var (cx, cz, _))
                {
                    _problems.Add("there is no cliff");
                    _done = true;
                    break;
                }
                _session.Teleport(cx, cz);
                Next();
                break;
            case 6 when waited > 45:
                if (waited == 46)
                    _wounds.Clear();
                if (_wounds.Count > 0)
                {
                    Expect(_wounds is [(DeathCause.Fell, _)], $"the fall did {string.Join(", ", _wounds)}");
                    Next($"fell for {_wounds[0].Amount}");
                    _done = true;
                    break;
                }
                return (new Vector2(0, 1), Cliff()!.Value.Yaw, Buttons.Drop | (waited < 60 ? Buttons.None : Buttons.Sprint));
        }
        return default;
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
        foreach (string p in _problems)
            GD.Print($"[fight] {_role} PROBLEM: {p}");
        GD.Print($"[fight] RESULT role={_role} problems={_problems.Count} corrections={_session.Corrections} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
