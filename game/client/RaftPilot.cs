using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Throws logs into a real river far from its mouth. They must keep drifting for as long as we watch.</summary>
public sealed class RaftPilot(ClientSession session) : IPilot
{
    private const int River = 1, Upstream = 150, LastStep = 1500;

    private int _step;
    private NVector3 _middle;
    private readonly Dictionary<uint, NVector3> _from = [];

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        var land = session.Terrain!.Land;
        if (_step == 30)
        {
            // Follow the current backward from where the river leaves the land.
            var at = new NVector3(land.Places[River].X, 0, land.Places[River].Z);
            for (int i = 0; i < Upstream; i++)
            {
                if (float.IsNaN(land.WaterAt(at.X, at.Z, out var flow)) || flow.Length() < 0.1f)
                    break;
                _middle = at;
                at -= NVector3.Normalize(flow);
            }
            session.Teleport(_middle.X, _middle.Z);
        }
        if (_step is 90 or 120 or 150 or 180)
            session.DropLog(new NVector3(_middle.X, land.WaterAt(_middle.X, _middle.Z, out _) + 0.5f, _middle.Z));
        // Come back for each drop, as it has to be within reach. Then watch from the bank, so as not to drown.
        if (_step is 100 or 130 or 160)
            session.Teleport(_middle.X, _middle.Z);
        if (_step == 200)
        {
            for (float r = 2f; r < 80f; r += 1f)
                for (float a = 0f; a < MathF.Tau; a += 0.3f)
                    if (_middle + new NVector3(MathF.Cos(a) * r, 0, MathF.Sin(a) * r) is var dry && float.IsNaN(land.WaterAt(dry.X, dry.Z, out _)))
                    {
                        session.Teleport(dry.X, dry.Z);
                        r = 80f;
                        break;
                    }
        }
        foreach (var log in session.Objects.Values)
            _from.TryAdd(log.Id, log.Latest.Position);
        return default;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _step > LastStep;

    public int Report()
    {
        int stuck = 0;
        var drifts = new List<float>();
        foreach (var log in session.Objects.Values)
        {
            var at = log.Latest.Position;
            float water = session.Terrain!.Land.WaterAt(at.X, at.Z, out var flow), depth = water - session.Terrain.HeightAt(at.X, at.Z);
            drifts.Add(NVector3.Distance(at, _from[log.Id]));
            bool still = log.Resting && depth > 2f * LogShape.Radius + 0.3f && flow.Length() > 0.2f;
            stuck += still ? 1 : 0;
            GD.Print($"[raft] log {log.Id}: drifted {drifts[^1]:0.0} m, resting={log.Resting}, depth {depth:0.0} m, current {flow.Length():0.00} m/s");
        }
        bool ok = drifts.Count == 4 && stuck == 0 && drifts.Min() > 10f;
        GD.Print($"[raft] RESULT ok={ok} logs={drifts.Count} stopped midstream={stuck} drifted {string.Join(", ", drifts.Select(d => $"{d:0.0}"))} m in about {(LastStep - 180) / 30} s");
        return ok ? 0 : 1;
    }
}
