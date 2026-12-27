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
/// Checks moving around the mainland. Role "roam" climbs a cliff, drifts and swims in a river, catches
/// the cliff edge while falling, then falls into the void. Role "return" logs in again afterward and
/// checks it is where "roam" left it. Needs a server started with --shortcuts.
/// </summary>
public sealed class WorldPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [];
    private readonly List<string> _notes = [];
    private IEnumerator<(Vector2, float, Buttons)>? _script;
    private DeathCause? _died;
    private bool _done;
    private int _quiet, _correctionsSeen, _corrections;

    public WorldPilot(ClientSession session, string role)
    {
        _session = session;
        _role = role;
        session.Died += (cause, _) =>
        {
            _died = cause;
            _quiet = SimConfig.TickRate;
        };
    }

    private MoveState Me => _session.Predicted;
    private LandMap Land => _session.Terrain!.Land;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        // Jumping across the world always counts as a correction, so ignore the moments after one.
        if (_quiet-- <= 0)
            _corrections += _session.Corrections - _correctionsSeen;
        _correctionsSeen = _session.Corrections;
        _script ??= (_role == "return" ? Return() : _role == "travel" ? Travel() : Roam()).GetEnumerator();
        if (!_done && _script.MoveNext())
            return _script.Current;
        _done = true;
        return default;
    }

    private void Check(bool ok, string problem)
    {
        if (!ok)
            _problems.Add($"{problem} (at {Me.Position.X:0.0},{Me.Position.Y:0.0},{Me.Position.Z:0.0} {Me.Flags} stamina {Me.Stamina})");
    }

    private static float Toward(NVector3 dir) => MathF.Atan2(-dir.X, -dir.Z);

    private IEnumerable<(Vector2, float, Buttons)> Wait(int ticks)
    {
        for (int i = 0; i < ticks; i++)
            yield return default;
    }

    private IEnumerable<(Vector2, float, Buttons)> Jump(float x, float z)
    {
        _quiet = 2 * SimConfig.TickRate;
        _session.Teleport(x, z);
        // The message may get lost and be sent again, so being on the ground isn't enough: it may still be the old place.
        bool There() => new Vector2(Me.Position.X - x, Me.Position.Z - z).Length() < 6f;
        for (int i = 0; i < 90 && (i < 20 || !There() || !(Me.Grounded || Me.Swimming)); i++)
            yield return default;
        Check(There(), "did not arrive");
    }

    /// <summary>The nearest dry and level ground without a tree.</summary>
    private (float X, float Z) LevelNear(Landmark place)
    {
        for (int i = 0; i < 4000; i++)
        {
            int x = (int)(place.X + MathF.Cos(i * 2.4f) * MathF.Sqrt(i) * 3f), z = (int)(place.Z + MathF.Sin(i * 2.4f) * MathF.Sqrt(i) * 3f);
            float y = Land.HeightAt(x, z);
            if (Enumerable.Range(0, 25).All(k => (x + (k % 5 - 2) * 2, z + (k / 5 - 2) * 2) is var (px, pz) && MathF.Abs(Land.HeightAt(px, pz) - y) < 1f && !Land.HasWater(px, pz) && !_session.Terrain!.Flora.Covers(px, pz)))
                return (x, z);
        }
        return (place.X, place.Z);
    }

    /// <summary>Visits every region of the full mainland, runs around in each, and follows a road from one start point to another.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Travel()
    {
        Check(Land.Radius > 3500f, "is not on the full mainland");
        var seen = new HashSet<Biome>();
        foreach (var place in Land.Starts.Concat(Land.Places.Where(p => p.Name.EndsWith(" 1"))))
        {
            var (x, z) = LevelNear(place);
            foreach (var s in Jump(x, z)) yield return s;
            seen.Add(Land.BiomeAt((int)x, (int)z));
            foreach (var s in Wait(20)) yield return s;
            float yaw = Toward(-Me.Position);
            for (int i = 0; i < 60; i++)
                yield return (new Vector2(0, 1), yaw + i / 60f, Buttons.Sprint | (i % 40 == 30 ? Buttons.Jump : Buttons.None));
            if (_session.Terrain!.HeightAt(Me.Position.X, Me.Position.Z) is var ground && _died == null)
                Check(Me.Position.Y > ground - 0.6f, $"is under the ground near {place.Name}");
        }
        Check(seen.Count == 8, $"saw {seen.Count} of 8 regions");

        // The way ahead is wherever the road goes on, without turning back.
        var start = Land.Starts[0];
        foreach (var s in Jump(start.X, start.Z)) yield return s;
        var toward = new NVector3(-1f, 0f, 0.1f);
        int onRoad = 0, ticks = 35 * SimConfig.TickRate;
        for (int i = 0; i < ticks; i++)
        {
            var me = Me.Position;
            NVector3? best = null;
            float most = float.MinValue;
            for (float a = -1.4f; a <= 1.4f; a += 0.1f)
            {
                (float sin, float cos) = MathF.SinCos(a);
                var dir = new NVector3(toward.X * cos - toward.Z * sin, 0f, toward.X * sin + toward.Z * cos);
                int ahead = Enumerable.Range(3, 7).Count(d => Land.IsRoad((int)MathF.Round(me.X + dir.X * d), (int)MathF.Round(me.Z + dir.Z * d)));
                if (ahead - MathF.Abs(a) * 0.5f is var worth && ahead > 0 && worth > most)
                    (best, most) = (dir, worth);
            }
            toward = best is { } to ? NVector3.Normalize(NVector3.Lerp(toward, to, 0.3f)) : toward;
            onRoad += Land.IsRoad((int)MathF.Round(me.X), (int)MathF.Round(me.Z)) ? 1 : 0;
            yield return (new Vector2(0, 1), Toward(toward), Buttons.Sprint);
        }
        float far = new Vector2(Me.Position.X - start.X, Me.Position.Z - start.Z).Length();
        Check(far > 120f && onRoad > ticks * 0.75f, $"followed the road for only {far:0} m, and was on it {onRoad * 100 / ticks}% of the time");
        _notes.Add($"followed a road for {far:0} m");
        foreach (var s in Wait(30)) yield return s;
        Check(_corrections <= 8, $"was corrected {_corrections} times");
    }

    private IEnumerable<(Vector2, float, Buttons)> Roam()
    {
        foreach (var step in Climb().Concat(Swim()).Concat(CatchTheEdge()).Concat(Fall()).Concat(Settle()))
            yield return step;
    }

    /// <summary>A terrace wall with clear, level ground below and above it.</summary>
    private (NVector3 Foot, NVector3 Dir) FindWall()
    {
        var random = new Random(3);
        for (int i = 0; i < 200_000; i++)
        {
            int x = random.Next(-900, 900), z = random.Next(-900, 900);
            if (Land.BiomeAt(x, z) != Biome.Highlands)
                continue;
            float a = random.NextSingle() * MathF.Tau;
            var dir = new NVector3(MathF.Cos(a), 0, MathF.Sin(a));
            float H(float d) => Land.SurfaceAt(x + dir.X * d, z + dir.Z * d);
            float rise = H(6) - H(0);
            bool clear = Enumerable.Range(-6, 20).All(d => !Land.HasWater((int)(x + dir.X * d), (int)(z + dir.Z * d))
                && !_session.Terrain!.Flora.Covers((int)(x + dir.X * d), (int)(z + dir.Z * d)));
            if (rise > 10f && H(12) - H(6) is > -0.5f and < 2f && MathF.Abs(H(0) - H(-5)) < 1.2f && clear)
                return (new NVector3(x, H(0), z), dir);
        }
        throw new InvalidOperationException("No cliff to climb was found.");
    }

    private IEnumerable<(Vector2, float, Buttons)> Climb()
    {
        var (foot, dir) = FindWall();
        foreach (var s in Jump(foot.X - dir.X * 4f, foot.Z - dir.Z * 4f)) yield return s;
        float yaw = Toward(dir), start = Me.Position.Y;
        int climbing = 0;
        for (int i = 0; i < 600; i++)
        {
            yield return (new Vector2(0, 1), yaw, i % 30 == 20 && !Me.Climbing ? Buttons.Jump : Buttons.None);
            climbing += Me.Climbing ? 1 : 0;
            if (Me.Grounded && Me.Position.Y > start + 9f)
                break;
        }
        Check(Me.Grounded && Me.Position.Y > start + 9f, "did not reach the top of the cliff");
        Check(climbing > 60, "barely climbed");
        _notes.Add($"climbed {Me.Position.Y - start:0.0}m in {climbing / 30f:0.0}s");
        // Stamina comes back while standing.
        int before = Me.Stamina;
        foreach (var s in Wait(60)) yield return s;
        Check(Me.Stamina > before || before == Locomotion.MaxStamina, "stamina did not recover");
    }

    private IEnumerable<(Vector2, float, Buttons)> Swim()
    {
        // Upstream of a river mouth, drift with the current, then swim to the bank and walk out.
        var mouth = Land.Places.First(p => p.Name == "River mouth 1");
        NVector3 at = default, flow = default;
        for (float back = 60f; back < 140f; back += 5f)
        {
            var inward = NVector3.Normalize(new NVector3(-mouth.X, 0, -mouth.Z));
            for (float side = -80f; side < 80f; side += 1f)
            {
                var p = new NVector3(mouth.X, 0, mouth.Z) + inward * back + new NVector3(-inward.Z, 0, inward.X) * side;
                if (Land.WaterAt(p.X, p.Z, out var f) - Land.SurfaceAt(p.X, p.Z) > 2.3f)
                    (at, flow) = (p, f);
            }
            if (at != default)
                break;
        }
        Check(at != default, "found no deep water");
        foreach (var s in Jump(at.X, at.Z)) yield return s;
        foreach (var s in Wait(60)) yield return s;
        Check(Me.Swimming, "is not floating");
        var from = Me.Position;
        foreach (var s in Wait(90)) yield return s;
        float drift = NVector3.Distance(from, Me.Position) / 3f;
        Check(drift is > 0.3f and < 2f, $"drifted at {drift:0.00} m/s");
        _notes.Add($"drifted {drift:0.0}m/s");
        float bank = Toward(new NVector3(-flow.Z, 0, flow.X));
        for (int i = 0; i < 450 && (Me.Swimming || Land.WaterAt(Me.Position.X, Me.Position.Z, out _) > Me.Position.Y); i++)
            yield return (new Vector2(0, 1), bank, Buttons.None);
        Check(!Me.Swimming && Me.Position.Y > Land.SurfaceAt(Me.Position.X, Me.Position.Z) - 0.5f, "did not get out of the river");
    }

    private (NVector3 At, NVector3 Out) EdgeSpot(float degrees, float inside)
    {
        for (; ; degrees += 3f)
        {
            float a = Mathf.DegToRad(degrees), c = MathF.Cos(a), s = MathF.Sin(a), r = Land.EdgeRadius(c, s) - inside;
            bool clear = Enumerable.Range(0, 20).All(d => !Land.HasWater((int)(c * (r - 5 + d)), (int)(s * (r - 5 + d)))
                && !_session.Terrain!.Flora.Covers((int)(c * (r - 5 + d)), (int)(s * (r - 5 + d))));
            if (clear)
                return (new NVector3(c * r, 0, s * r), new NVector3(c, 0, s));
        }
    }

    private IEnumerable<(Vector2, float, Buttons)> CatchTheEdge()
    {
        var (at, outward) = EdgeSpot(50f, 4f);
        foreach (var s in Jump(at.X, at.Z)) yield return s;
        foreach (var s in Wait(60)) yield return s;
        float rim = Me.Position.Y;
        for (int i = 0; i < 300 && Me.Position.Y > rim - 2.5f; i++)
            yield return (new Vector2(0, 0.6f), Toward(outward), Buttons.None);
        // Over the edge: turn back and grab on, then climb up.
        bool held = false;
        float lowest = rim;
        for (int i = 0; i < 420; i++)
        {
            yield return (new Vector2(0, 1), Toward(-outward), i % 30 == 29 && Me.Grounded ? Buttons.Jump : Buttons.None);
            held |= Me.Climbing;
            lowest = MathF.Min(lowest, Me.Position.Y);
            if (held && Me.Grounded && NVector3.Dot(Me.Position - at, outward) < 0f)
                break;
        }
        Check(held, "never caught hold of the cliff");
        Check(Me.Grounded && Me.Position.Y > rim - 1.5f, "did not climb back onto the land");
        _notes.Add($"caught the edge {rim - lowest:0.0}m down");
        foreach (var s in Wait(130)) yield return s;
    }

    private IEnumerable<(Vector2, float, Buttons)> Fall()
    {
        var (at, outward) = EdgeSpot(70f, 5f);
        foreach (var s in Jump(at.X, at.Z)) yield return s;
        _died = null;
        int falling = 0;
        for (int i = 0; i < 1500 && _died == null; i++)
        {
            falling += Me.Position.Y < -20f || falling > 0 ? 1 : 0;
            yield return (new Vector2(0, 1), Toward(outward), Buttons.Sprint | Buttons.Drop | (i % 20 == 0 ? Buttons.Jump : 0));
        }
        Check(_died == DeathCause.Void, "did not die in the void");
        foreach (var s in Wait(60)) yield return s;
        Check(Land.Starts.Any(p => new Vector2(p.X - Me.Position.X, p.Z - Me.Position.Z).Length() < 12f), "did not respawn at a start point");
        _notes.Add($"fell for {falling / 30f:0.0}s");
    }

    /// <summary>Ends somewhere that isn't a start point, standing still long enough to be saved.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Settle()
    {
        foreach (var s in Jump(Land.Starts[1].X + 40, Land.Starts[1].Z + 10)) yield return s;
        foreach (var s in Wait(120)) yield return s;
    }

    private IEnumerable<(Vector2, float, Buttons)> Return()
    {
        foreach (var s in Wait(45)) yield return s;
        float away = new Vector2(Me.Position.X - (Land.Starts[1].X + 40), Me.Position.Z - (Land.Starts[1].Z + 10)).Length();
        Check(away < 1f, $"came back {away:0.0} m from where it logged out");
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[world] PROBLEM {problem}");
        GD.Print($"[world] RESULT role={_role} problems={_problems.Count} corrections={_corrections} {string.Join(", ", _notes)}");
        return _problems.Count == 0 && _corrections <= (_role == "travel" ? 8 : 5) ? 0 : 1;
    }
}
