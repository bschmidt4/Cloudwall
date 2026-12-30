using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Looks for little birds: whether there are any, whether they come down by themselves, and whether they fly up when someone walks up to them.</summary>
public sealed class FlockPilot(ClientSession session, Func<BirdField?> around, int seconds, bool follow = false) : IPilot
{
    private readonly Dictionary<Flock, Vector3[]> _were = [];
    private double _start = -1, _clock, _last = -1;
    private int _most, _sat, _landed, _flushed, _deep;
    private float _quickest, _yaw;
    private Flock? _goal;
    private int _satBefore;
    private readonly List<double> _took = [];

    private Flock? _watched;
    private double _until;
    private Vector3 _from, _at;
    /// <summary>For films: beside one flock after the other.</summary>
    public (Vector3 From, Vector3 At)? Camera
    {
        get
        {
            if (!follow || around() is not { } birds || session.Terrain is not { } land)
                return null;
            bool cut = _watched == null || !birds.Flocks.Contains(_watched) || _clock > _until;
            if (cut)
            {
                _until = _clock + 9;
                _watched = birds.Flocks.Where(f => f != _watched && !f.Kind.Wedge).OrderByDescending(f => f.Sitting > 0).ThenBy(_ => GD.Randf()).FirstOrDefault();
            }
            if (_watched == null)
                return null;
            var middle = _watched.Middle;
            float near = _watched.Sitting > 0 ? 5.5f : 9f;
            if (cut)
                _from = middle + new Vector3(0.6f, 0f, 0.8f) * near;
            var off = (_from - middle) with { Y = 0f };
            var wants = middle + off.Normalized() * near;
            _from = cut ? wants : _from.Lerp(wants, 0.05f);
            _from.Y = Mathf.Lerp(cut ? middle.Y + 1.5f : _from.Y, MathF.Max(land.StandingHeightAt(_from.X, _from.Z) + 1.6f, middle.Y - 2f + (_watched.Sitting > 0 ? 3.8f : 0f)), cut ? 1f : 0.06f);
            _at = cut ? middle : _at.Lerp(middle, 0.15f);
            return (_from, _at);
        }
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _start = _start < 0 ? clock : _start;
        _clock = clock - _start;
        var here = session.Predicted.Position.ToGodot();
        if (session.Predicted.Frame != 0 || around() is not { } birds)
            return default;
        // Looks around first, then goes after whoever sits closest. Those in a tree need not mind.
        _goal = _goal is { Sitting: > 0 } same && birds.Flocks.Contains(same) ? same : birds.Flocks.Where(f => f.Sitting > f.Count / 2).MinBy(f => f.Middle.DistanceTo(here) + (f.Middle.Y - here.Y > 3f ? 60f : 0f));
        var look = _goal ?? birds.Flocks.Where(f => !f.Kind.Wedge).MinBy(f => f.Middle.DistanceTo(here));
        if (look == null)
            return default;
        var to = look.Middle - here;
        _yaw += Mathf.Clamp(Mathf.AngleDifference(_yaw, MathF.Atan2(-to.X, -to.Z)), -0.05f, 0.05f);
        return (_goal != null && !follow && _clock > 12 && _clock % 16 > 6 ? new Vector2(0f, 1f) : Vector2.Zero, _yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        if (around() is not { } birds)
            return false;
        // While the world is still loading, everything is slow.
        if (_clock > 3)
            _took.Add(birds.Took);
        float passed = (float)(_clock - _last);
        _most = Math.Max(_most, birds.Flocks.Count());
        _sat = Math.Max(_sat, birds.Flocks.Sum(f => f.Sitting));
        foreach (var flock in birds.Flocks)
        {
            var now = flock.Each.Select(b => b.At).ToArray();
            if (_were.TryGetValue(flock, out var were) && passed > 0.02f && passed < 0.09f)
                for (int i = 0; i < now.Length; i++)
                {
                    float quick = now[i].DistanceTo(were[i]) / passed / flock.Kind.Speed;
                    if (quick > 3.5f && quick > _quickest)
                        GD.Print($"[birder] {flock.Kind.Name} ({flock.Aims}, {flock.Age:0} s old) went {quick:0.0} times its speed from {were[i]} to {now[i]} after {_clock:0.0} s");
                    _quickest = MathF.Max(_quickest, quick);
                }
            if (passed > 0.02f || were == null)
            {
                if (were == null)
                    flock.Rose += (_, frightened) => _flushed += frightened ? 1 : 0;
                _were[flock] = now;
            }
            if (session.Terrain is { } land && session.Predicted.Frame == 0)
                foreach (var (at, still) in flock.Each)
                    if (land.Land.IsLand((int)at.X, (int)at.Z) && at.Y < land.StandingHeightAt(at.X, at.Z) - 0.5f && _deep++ % 60 == 0)
                        GD.Print($"[birder] {flock.Kind.Name} ({flock.Aims}, {flock.Age:0} s old, sits: {still}) is {land.StandingHeightAt(at.X, at.Z) - at.Y:0.0} m below the ground at {at} after {_clock:0.0} s");
        }
        int sits = birds.Flocks.Count(f => f.Sitting > 0);
        _landed += Math.Max(0, sits - _satBefore);
        _satBefore = sits;
        if (passed > 0.02f)
            _last = _clock;
        return _clock >= seconds;
    }

    public int Report()
    {
        List<string> problems = [];
        if (_most < 3)
            problems.Add($"never more than {_most} flocks");
        if (_sat < 5)
            problems.Add("hardly any came down");
        // Whoever films stands still.
        if (_flushed == 0 && !follow)
            problems.Add("none was afraid of anyone");
        if (_deep > 0)
            problems.Add($"{_deep} times one was below the ground");
        _took.Sort();
        double usual = _took.Count > 0 ? _took.Average() : 0, rare = _took.Count > 0 ? _took[_took.Count * 99 / 100] : 0;
        if (usual > 1.5)
            problems.Add($"they take {usual:0.00} ms of every frame");
        foreach (string problem in problems)
            GD.Print($"[birder] PROBLEM: {problem}");
        GD.Print($"[birder] RESULT problems={problems.Count} | up to {_most} flocks, {_sat} birds sat at once, came down {_landed} times, frightened {_flushed} times, the quickest went {_quickest:0.0} times its speed, {usual:0.00} ms a frame, {rare:0.00} at the 99th of 100, {(_took.Count > 0 ? _took[^1] : 0):0.0} at worst; kinds: {string.Join(" ", _were.Keys.Select(f => f.Kind.Name).Distinct())}");
        return problems.Count == 0 ? 0 : 1;
    }
}
