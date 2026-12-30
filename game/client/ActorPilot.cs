using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Does what a file says, for films. Each line has the second and what to do then: "give item count", "wear item", "hold item", "go x z", "face degrees",
/// "walk ahead aside" (until the next one), "turn degrees-a-second", "press Sprint,Jump seconds", "key E", "isle radius" (onto the nearest island that is as large as that) and "end".
/// </summary>
public sealed class ActorPilot(ClientSession session, string file, Action<Key> press) : IPilot
{
    private readonly List<(double At, string[] Does)> _todo = [.. File.ReadLines(file).Select(l => l.Split('#')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(w => w.Length > 1).Select(w => (double.Parse(w[0], CultureInfo.InvariantCulture), w[1..]))];
    private readonly List<(Buttons What, double Until)> _held = [];
    private int _next;
    private double _begun = -1;
    private float _yaw, _turn;
    private Vector2 _move;
    private bool _done;

    private static float N(string word) => float.Parse(word, CultureInfo.InvariantCulture);
    private int Slot(string id) => session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == session.Data.Find(id)!.Index);

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        if (session.Terrain == null)
            return default;
        _begun = _begun < 0 ? clock : _begun;
        double at = clock - _begun;
        while (_next < _todo.Count && _todo[_next].At <= at)
            Do(_todo[_next++].Does, at, clock);
        _held.RemoveAll(h => h.Until <= at);
        _yaw += _turn * SimConfig.TickDelta;
        return (_move, _yaw, _held.Aggregate(Buttons.None, (all, h) => all | h.What));
    }

    private void Do(string[] w, double at, double clock)
    {
        switch (w[0])
        {
            case "give": session.GiveItem(session.Data.Find(w[1])!.Index, w.Length > 2 ? int.Parse(w[2]) : 1); break;
            case "wear": if (Slot(w[1]) is >= 0 and var worn) session.Wear(worn); break;
            case "hold": session.Hold(Math.Max(0, Slot(w[1]))); break;
            case "go": session.Teleport(N(w[1]), N(w[2])); break;
            case "face": _yaw = Mathf.DegToRad(N(w[1])); break;
            case "turn": _turn = Mathf.DegToRad(N(w[1])); break;
            case "walk": _move = new(N(w[2]), N(w[1])); break;
            case "press": _held.Add((w[1].Split(',').Select(b => Enum.Parse<Buttons>(b)).Aggregate((a, b) => a | b), at + N(w[2]))); break;
            case "key": press(Enum.Parse<Key>(w[1])); break;
            case "isle":
                double tick = session.FrameTick(clock);
                if (session.Frames.All.Where(f => (f.LeavesAt - session.ServerTick(clock)) * SimConfig.TickDelta > 100 && f.Radius >= N(w[1])).MinBy(f => NVector3.Distance(f.PositionAt(tick), session.Here)) is { } isle)
                {
                    session.Teleport(isle.PositionAt(tick).X, isle.PositionAt(tick).Z);
                    GD.Print($"[actor] onto {isle.Id}, {isle.Radius:0} m wide, at {isle.PositionAt(tick)}");
                }
                break;
            case "end": _done = true; break;
        }
    }

    public float? Pitch => -0.1f;
    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        GD.Print($"[actor] RESULT problems=0, ended at {session.Here}");
        return 0;
    }
}
