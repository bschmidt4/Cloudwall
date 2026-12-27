using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks the grapple. "grappler" throws it at something high up near the start and then on a drifting island, is pulled there, hangs, swings
/// and jumps off. "belayer" stands by and must see the rope come and go.
/// </summary>
public sealed class RopePilot : IPilot
{
    private enum Part { Coming, Looking, Throwing, Tied, Pulling, Hanging, Dropping, Done }

    private readonly ClientSession _session;
    private readonly GodotCollision _solid;
    private readonly Func<int> _shown;
    private readonly bool _throws;
    private readonly List<string> _problems = [];
    private readonly Random _random = new(3);
    private readonly HashSet<uint> _roped = [];
    private Part _part;
    private int _step, _since, _place, _tries, _seen, _corrections, _sawCome, _sawGo;
    private float _yaw, _pitch, _worst, _from, _nearest, _began;
    private NVector3 _hook;
    private string _picture = "";

    public RopePilot(ClientSession session, string role, GodotCollision solid, Func<int> shown)
    {
        (_session, _solid, _shown, _throws) = (session, solid, shown, role == "grappler");
        session.Died += (cause, _) =>
        {
            if (_throws)
                _problems.Add($"died of {cause} while {_part}");
        };
    }

    public float? Pitch => _pitch;
    public string? Picture { get { var p = _picture; _picture = ""; return p == "" ? null : p; } }

    private void Go(Part part)
    {
        GD.Print($"[rope] {part} at {_session.Predicted.Position} on {_session.Predicted.Frame}, {_session.Predicted.Rope:0.0} m of rope, breath {_session.Predicted.Stamina}");
        (_part, _since) = (part, 0);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        if (++_step < 60 || _session.Terrain == null || _part == Part.Done)
            return default;
        _since++;
        if (!_throws)
        {
            Watch();
            return default;
        }
        var me = _session.Predicted;
        double tick = _session.FrameTick(clock);
        if (_step == 60)
            _session.GiveItem(_session.Data.Find("grapple")!.Index, 1);
        // Being teleported is corrected, and so is landing afterwards.
        if (_part > Part.Looking && _session.Corrections > _seen)
        {
            _corrections++;
            _worst = MathF.Max(_worst, _session.VisualOffset.Length());
            var (thought, was) = _session.LastCorrection;
            GD.Print($"[rope]   corrected by {_session.VisualOffset.Length():0.00} m while {_part}: " + string.Join(", ", typeof(MoveState).GetFields()
                .Where(f => !Equals(f.GetValue(thought), f.GetValue(was))).Select(f => $"{f.Name} {f.GetValue(thought)}, really {f.GetValue(was)}")));
        }
        _seen = _session.Corrections;
        NVector3 at = _session.Frames.PositionAt(me.HookFrame, tick) + me.Hook, chest = _session.Here + new NVector3(0f, 1.1f, 0f);
        float far = NVector3.Distance(at, chest);
        switch (_part)
        {
            case Part.Coming:
                if (_since == 1)
                    Move(tick);
                if (_since > 30 && me.Grounded)
                    Go(Part.Looking);
                else if (_since > 200)
                    Go(Part.Coming);
                return default;
            case Part.Looking:
                if (_place > 0 && me.Frame == 0 || Find() is not { } way)
                {
                    if (++_tries > 40)
                    {
                        _problems.Add($"found nothing to throw it at in place {_place}");
                        Go(Part.Done);
                    }
                    else
                        Go(Part.Coming);
                    return default;
                }
                (_yaw, _pitch) = way;
                (_from, _nearest) = (_session.Here.Y, float.MaxValue);
                Go(Part.Throwing);
                return default;
            case Part.Throwing:
                // The camera takes a moment to turn, but the throw goes where the button was pressed.
                if (_since == 20)
                    _picture = $"rope-{_place}-before";
                if (_since > 22 && me.Rope > 0f)
                    Go(Part.Tied);
                else if (_since > 60)
                {
                    _problems.Add($"the hook didn't hold in place {_place}");
                    Next();
                }
                return (Vector2.Zero, _yaw, _since is > 20 and < 24 ? Buttons.Attack : Buttons.None);
            case Part.Tied:
                if (_since > 25)
                {
                    if (!me.Grounded || me.Rope == 0f)
                        _problems.Add($"didn't stay on the ground with the rope tied, {me.Flags}, {me.Rope:0.0} m");
                    _began = far;
                    Go(Part.Pulling);
                }
                return (Vector2.Zero, _yaw, Buttons.None);
            case Part.Pulling:
                _nearest = MathF.Min(_nearest, far);
                if (_since == 25)
                    _picture = $"rope-{_place}-pulled";
                if (me.Climbing || far < 2f || _since > 150)
                {
                    GD.Print($"[rope]   pulled from {_began:0.0} to {far:0.0} m in {_since / 30f:0.0} s, {_session.Here.Y - _from:0.0} m up{(me.Climbing ? ", and holds on to the wall" : "")}");
                    if (!me.Climbing && far > MathF.Max(4f, _began * 0.5f))
                        _problems.Add($"was only pulled from {_began:0.0} to {far:0.0} m in place {_place}");
                    Go(Part.Hanging);
                }
                return (Vector2.Zero, _yaw, Buttons.Attack);
            case Part.Hanging:
                if (me.Rope > 0f && !me.Grounded && far > me.Rope + 0.5f && _since > 10)
                    _problems.Add($"hangs {far:0.0} m away on {me.Rope:0.0} m of rope");
                if (_since == 30)
                    _picture = $"rope-{_place}-hangs";
                if (_since > 75)
                    Go(Part.Dropping);
                // To and fro, and further down
                return (new Vector2(0f, MathF.Sin(_since * 0.12f)), _yaw, _since is > 20 and < 40 && !me.Climbing ? Buttons.Drop : Buttons.None);
            case Part.Dropping:
                if (_since == 1 && me is { Rope: 0f, Climbing: false })
                    _problems.Add($"the hook let go by itself in place {_place}");
                if (_since == 6 && me.Rope > 0f)
                    _problems.Add("is still tied after a jump");
                if (_since > 45)
                    Next();
                return (Vector2.Zero, _yaw, _since is > 1 and < 4 ? Buttons.Jump : me.Climbing ? Buttons.Drop : Buttons.None);
        }
        return default;
    }

    private void Next()
    {
        (_place, _tries) = (_place + 1, 0);
        Go(_place > 1 ? Part.Done : Part.Coming);
    }

    /// <summary>Somewhere else: first near the start, and then on the nearest island.</summary>
    private void Move(double tick)
    {
        float a = _random.NextSingle() * MathF.Tau, r = MathF.Sqrt(_random.NextSingle());
        if (_place == 0)
        {
            // Beside a tree
            var start = _session.Terrain!.Land.Starts[0];
            for (int i = 0; i < 400; i++)
            {
                (a, r) = (_random.NextSingle() * MathF.Tau, MathF.Sqrt(_random.NextSingle()));
                float x = start.X + MathF.Cos(a) * 90f * r, z = start.Z + MathF.Sin(a) * 90f * r;
                if (_session.Terrain.Flora.Covers((int)x + 7, (int)z) && !_session.Terrain.Flora.Covers((int)x, (int)z))
                {
                    _session.Teleport(x, z);
                    break;
                }
            }
            return;
        }
        var island = _session.Frames.All.Where(f => f.Radius <= IslandShape.FarFrom && (f.LeavesAt == 0 || f.LeavesAt > tick + 1800)).MinBy(f => (f.PositionAt(tick) - _session.Here).Length())!;
        var middle = island.PositionAt(tick);
        _session.Teleport(middle.X + MathF.Cos(a) * island.Radius * 0.7f * r, middle.Z + MathF.Sin(a) * island.Radius * 0.7f * r);
    }

    /// <summary>Looks around for something high enough.</summary>
    private (float, float)? Find()
    {
        var feet = _session.Here;
        for (float pitch = 0.75f; pitch > 0.15f; pitch -= 0.1f)
            for (float yaw = 0f; yaw < MathF.Tau; yaw += 0.03f)
                if (Locomotion.HookFrom(feet, yaw, pitch, _session.Predicted.Grapple, _solid) is var (at, _) && at.Y > feet.Y + 4f && NVector3.Distance(at, feet) > 8f
                    // Not something thin, which the smallest difference would miss.
                    && Locomotion.HookFrom(feet, yaw + 0.02f, pitch, _session.Predicted.Grapple, _solid) != null && Locomotion.HookFrom(feet, yaw - 0.02f, pitch, _session.Predicted.Grapple, _solid) != null)
                {
                    _hook = at;
                    GD.Print($"[rope]   sees something at {at}, {NVector3.Distance(at, feet):0.0} m away and {at.Y - feet.Y:0.0} m up");
                    return (yaw, pitch);
                }
        return null;
    }

    private void Watch()
    {
        foreach (var (id, other) in _session.Entities)
            if (other.Rope != null && _roped.Add(id))
            {
                _sawCome++;
                if (_shown() == 0 && _since > 0)
                    GD.Print("[rope]   the rope isn't drawn yet");
            }
            else if (other.Rope == null && _roped.Remove(id))
                _sawGo++;
        if (_sawGo > 0 && _sawCome > 0 || _since > 30 * 80)
            Go(Part.Done);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _part == Part.Done;

    public int Report()
    {
        if (_throws && (_worst > 0.4f || _corrections > 6))
            _problems.Add($"was corrected {_corrections} times by up to {_worst:0.00} m");
        if (!_throws && (_sawCome == 0 || _sawGo == 0))
            _problems.Add($"saw {_sawCome} ropes come and {_sawGo} go");
        foreach (string problem in _problems)
            GD.Print($"[rope] PROBLEM: {problem}");
        GD.Print(FormattableString.Invariant($"[rope] RESULT role={(_throws ? "grappler" : "belayer")} problems={_problems.Count} corrections={_corrections} largest={_worst:0.000} m, places={_place} seen={_sawCome}/{_sawGo}"));
        return Math.Min(_problems.Count, 100);
    }
}
