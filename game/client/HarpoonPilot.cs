using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks ballistas. "harpooner" shoots a bolt with a rope through a balloon, then one into the other ship, which is pulled beside theirs, and one
/// through whoever is on it. "harpooned" is that one: they look at the bolt from inside, cut the rope, hang beside the other ship in the end, and
/// pull the bolt out of themselves. "far-harpooner" and "far-harpooned" only do that last part, while both ships are still far apart.
/// </summary>
public sealed class HarpoonPilot : IPilot
{
    private const int Second = 30;
    private readonly ClientSession _session;
    private readonly bool _shoots, _far;
    private readonly Func<string> _prompt;
    private readonly GunField _guns;
    private readonly TetherField _tethers;
    private readonly Rocking _rocking;
    private readonly List<string> _problems = [];
    private readonly IEnumerator<int> _work;
    private int _wait, _step, _shown;
    private float _yaw, _rocked;
    private NVector3? _goal;
    private bool _done;
    private double _clock;

    public HarpoonPilot(ClientSession session, bool shoots, bool far, Func<string> prompt, GunField guns, TetherField tethers, Rocking rocking)
    {
        (_session, _shoots, _prompt, _guns, _tethers, _rocking) = (session, shoots, prompt, guns, tethers, rocking);
        _far = far;
        session.BuildRefused += why => _problems.Add($"was refused: {why}");
        _work = (shoots ? Shoot() : Endure()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.1f;
    private string Role => (_far ? "far-" : "") + (_shoots ? "harpooner" : "harpooned");

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (Picture, _clock) = (null, clock);
        _rocked = Mathf.Max(_rocked, _rocking.Most);
        // Everything while one flies or someone is dragged
        if (_step % 3 == 0 && _shown < 60 && _session.Ropes.Any(r => r.Arrow != 0 || r.Who != 0))
            Picture = $"harpoon-{Role}-{_shown++:00}";
        if (!_done && ++_step > 100 * Second)
        {
            _problems.Add("took too long");
            _done = true;
        }
        if (!_done && --_wait <= 0)
        {
            if (_work.MoveNext())
                _wait = _work.Current;
            else
                _done = true;
        }
        if (_goal is { } goal && _session.Frames.Ship(_session.Predicted.Frame) is { } ship)
        {
            var way = (goal - _session.Predicted.Position) with { Y = 0f };
            if (way.Length() > 0.25f)
                return (new Vector2(0f, 0.6f), Placed(ship).FacingOut(MathF.Atan2(-way.X, -way.Z)), Buttons.None);
        }
        return (default, _yaw, Buttons.None);
    }

    private Placed Placed(ShipFrame ship) => ship.PlacedAt(_session.FrameTick(_clock), _session.Frames);

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 15 * Second)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add($"waited in vain until {what}. The prompt was \"{_prompt()}\". They were at {_session.Predicted.Position} on {_session.Predicted.Frame}; {string.Join(", ", _session.Ropes)}");
    }

    private static IEnumerable<Piece> PiecesOf(ShipFrame ship) => ship.Hull!.Buildings.Values.SelectMany(b => b.Pieces);
    private static bool Armed(ShipFrame ship) => PiecesOf(ship).Any(p => p.Shape == PieceShape.Ballista);
    private bool At(NVector3 spot) => ((spot - _session.Predicted.Position) with { Y = 0f }).Length() < 0.35f;

    private IEnumerable<int> Board()
    {
        yield return 60;
        ShipFrame? ship = null;
        foreach (int w in Until(() => (ship = _session.Frames.Ships.FirstOrDefault(s => s.Hull != null && Armed(s) == _shoots)) != null, "there is a ship"))
            yield return w;
        for (int i = 0; i < 10 && ship != null && _session.Predicted.Frame != ship.Id; i++)
        {
            var beside = Placed(ship).ToWorld(new NVector3(0f, 0f, 3.4f));
            _session.Teleport(beside.X, beside.Z);
            yield return 40;
        }
        if (ship == null || _session.Predicted.Frame != ship.Id)
            _problems.Add("never got aboard");
    }

    private void LookAt(NVector3 target)
    {
        var to = target - _guns.GetViewport().GetCamera3D().GlobalPosition.ToShared();
        (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
    }

    private IEnumerable<int> Fire(Func<NVector3> target, string what)
    {
        foreach (int w in Until(() => _prompt().Contains("R: load the ballista (1 harpoon with rope)"), "the ballista can be loaded"))
            yield return w;
        _guns.Use();
        foreach (int w in Until(() => _guns.Fires, "it is loaded"))
            yield return w;
        for (int k = 0; k < 40; k++)
        {
            LookAt(target());
            yield return 1;
        }
        if (!_prompt().Contains("R: fire the ballista") || _prompt().Contains("can't"))
            _problems.Add($"it can't be fired at {what}: \"{_prompt()}\"");
        Picture = $"harpoon-aimed-{what}";
        yield return 3;
        _guns.Use();
        foreach (int w in Until(() => _session.Ropes.Any(r => r.Arrow != 0 || r.Holds || r.Who != 0), "a rope flies", 2 * Second))
            yield return w;
    }

    private IEnumerable<int> Shoot()
    {
        foreach (int w in Board())
            yield return w;
        _session.GiveItem(_session.Data.Find("harpoon")!.Index, 5);
        _goal = new NVector3(2.1f, 0f, 3.2f);
        foreach (int w in Until(() => At(_goal.Value), "it stands beside the ballista"))
            yield return w;
        _yaw = -Mathf.Pi / 2f;
        foreach (int w in Until(() => _session.Frames.Ships.Any(s => s.Id != _session.Predicted.Frame && s.Hull != null) && _session.Entities.Count > 0, "someone is on the other ship", 30 * Second))
            yield return w;
        yield return 4 * Second;
        var other = _session.Frames.Ships.First(s => s.Id != _session.Predicted.Frame);
        var home = other.Hull!.Buildings.Values.First();
        foreach (int w in _far ? [] : Ships(other, home))
            yield return w;
        foreach (int w in Person(other))
            yield return w;
    }

    private IEnumerable<int> Ships(ShipFrame other, Building home)
    {
        var balloon = home.Pieces.Where(p => p.Shape == PieceShape.Balloon).MaxBy(p => p.At.X)!;
        int before = home.Pieces.Count(p => p.Shape == PieceShape.Balloon);
        foreach (int w in Fire(() => Placed(other).ToWorld(home.MiddleOf(balloon)), "balloon"))
            yield return w;
        foreach (int w in Until(() => home.Pieces.Count(p => p.Shape == PieceShape.Balloon) < before, "a balloon bursts", 4 * Second))
            yield return w;
        Picture = "harpoon-burst";
        yield return 2 * Second;
        foreach (int w in Until(() => _session.Ropes.All(r => !r.Holds && r.Arrow == 0 && r.Ballista == 0), "that rope is gone", 5 * Second))
            yield return w;
        var wall = home.Pieces.First(p => p.Shape == PieceShape.Wall);
        foreach (int w in Fire(() => Placed(other).ToWorld(home.MiddleOf(wall)), "wall"))
            yield return w;
        foreach (int w in Until(() => _tethers.Shown.Tight == 1, "the rope holds", 3 * Second))
            yield return w;
        (_yaw, Pitch) = (_yaw - 0.35f, -0.12f);
        for (int i = 0; i < 4; i++)
        {
            yield return Second / 3;
            Picture = $"harpoon-tight-{i}";
        }
        // The other end is cut once both lie side by side.
        foreach (int w in Until(() => _tethers.Shown is { Tight: 0, Loose: 1 }, "the rope is cut", 40 * Second))
            yield return w;
        yield return 8;
        Picture = "harpoon-cut";
        yield return 2 * Second;
    }

    private IEnumerable<int> Person(ShipFrame other)
    {
        uint who = _session.Entities.Keys.First();
        NVector3 Chest()
        {
            if (!_session.Entities.TryGetValue(who, out var them))
                return Placed(other).Middle;
            var pose = them.Sample(_session.FrameTick(_clock));
            return _session.Frames.At(pose.Frame, _session.FrameTick(_clock)).ToWorld(pose.Position) + new NVector3(0f, 1.3f, 0f);
        }
        foreach (int w in Fire(Chest, "person"))
            yield return w;
        foreach (int w in Until(() => _session.Ropes.Any(r => r.Who == who), "someone hangs on it", 3 * Second))
            yield return w;
        yield return 3 * Second;
        if (!_prompt().Contains("let them fall"))
            _problems.Add($"they can't be dropped: \"{_prompt()}\"");
        for (int i = 0; i < 3 && _session.Entities.ContainsKey(who); i++)
        {
            LookAt(Chest());
            yield return 6;
            Picture = $"{(_far ? "far" : "harpoon")}-hanging-{i}";
            yield return 2;
        }
        foreach (int w in Until(() => _session.Ropes.All(r => r.Who == 0), "they are off the rope", 12 * Second))
            yield return w;
    }

    private IEnumerable<int> Endure()
    {
        foreach (int w in Board())
            yield return w;
        foreach (int w in _far ? [] : Tied())
            yield return w;
        foreach (int w in Hang())
            yield return w;
    }

    private IEnumerable<int> Tied()
    {
        _goal = new NVector3(-1.6f, 0f, 4.4f);
        ushort aboard = _session.Predicted.Frame;
        var ship = _session.Frames.Ship(aboard)!;
        foreach (int w in Until(() => _tethers.Shown.Bolts == 1, "a bolt comes through the wall", 45 * Second))
            yield return w;
        var rope = _session.Ropes.First();
        for (int i = 0; i < 3; i++)
        {
            for (int k = 0; k < 12; k++)
            {
                LookAt(Placed(ship).ToWorld(rope.At));
                yield return 1;
            }
            Picture = $"harpoon-inside-{i}";
            yield return 1;
        }
        float Gap() => _session.Frames.Ship(rope.From) is { } from ? NVector3.Distance(Placed(from).Middle, Placed(ship).Middle) : 1000f;
        float far = Gap();
        _goal = new NVector3(rope.At.X + 1.2f, 0f, rope.At.Z);
        foreach (int w in Until(() => Gap() < 14f, "both ships lie side by side", 30 * Second))
            yield return w;
        yield return 2 * Second;
        LookAt(Placed(_session.Frames.Ship(rope.From)!).Middle + new NVector3(0f, 2f, 0f));
        yield return 5;
        Picture = "harpoon-beside";
        yield return 3;
        LookAt(Placed(ship).ToWorld(rope.At));
        foreach (int w in Until(() => _prompt().Contains("R: cut the rope"), "the rope can be cut"))
            yield return w;
        _guns.Use();
        yield return Second;
        Picture = "harpoon-cutting";
        foreach (int w in Until(() => _tethers.Shown is { Tight: 0, Loose: 1, Bolts: 1 }, "the rope is cut and the bolt still there"))
            yield return w;
        yield return Second;
        LookAt(Placed(ship).ToWorld(rope.At));
        yield return 10;
        Picture = "harpoon-left";
        yield return 5;
        GD.Print(FormattableString.Invariant($"[harpoon] pulled from {far:0} m"));
    }

    private IEnumerable<int> Hang()
    {
        _goal = new NVector3(_far ? -3.6f : 0f, 0f, 3.6f);
        foreach (int w in Until(() => _session.Predicted.Speared > 0, "a bolt goes through them", 45 * Second))
            yield return w;
        _goal = null;
        yield return 5 * Second;
        if (_session.Predicted.Speared == 0)
            _problems.Add("they don't hang there");
        else if (!_prompt().Contains("X: pull the bolt out"))
            _problems.Add($"they can't pull it out: \"{_prompt()}\"");
        Picture = $"harpoon-{Role}-hung";
        yield return 5;
        int bolts = _session.Pack.CountOf(_session.Data.Find("harpoon")!.Index);
        _guns.PullOut();
        foreach (int w in Until(() => _session.Predicted.Speared == 0, "the bolt is out", 8 * Second))
            yield return w;
        yield return 8;
        Picture = $"harpoon-{Role}-falling";
        foreach (int w in Until(() => _session.Pack.CountOf(_session.Data.Find("harpoon")!.Index) == bolts + 1, "the bolt that they pulled out is in their pack", 3 * Second))
            yield return w;
        yield return 5;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        if (!_far && _rocked < 3f)
            _problems.Add($"the ships hardly rocked: {_rocked:0.0} degrees");
        foreach (string p in _problems)
            GD.Print($"[harpoon] {Role} PROBLEM: {p}");
        GD.Print(FormattableString.Invariant($"[harpoon] RESULT role={Role} rocked={_rocked:0.0} problems={_problems.Count} in {_step / Second} s"));
        return _problems.Count == 0 ? 0 : 1;
    }
}
