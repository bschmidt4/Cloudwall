using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks a natural cave. The "explorer" walks through every part of it and comes back out, and the "prospector" takes stone from
/// a vein and may not dig a cellar beside the mouth. After the server was killed, the "successor" finds the same cave with that stone gone.
/// </summary>
public sealed class CavePilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly NVector2 _mouth;
    private readonly List<string> _problems = [], _notes = [];
    private readonly List<BuildProblem> _refused = [];
    private readonly IEnumerator<int> _script;
    private int _wait = 60, _step, _since, _before;
    private float _yaw;
    private Vector2 _move;
    private bool _swing, _done;

    /// <param name="mouth">Where the cave is, as "x,z".</param>
    public CavePilot(ClientSession session, string role, string mouth)
    {
        (_session, _role) = (session, role);
        string[] at = mouth.Split(',');
        _mouth = new NVector2(int.Parse(at[0]), int.Parse(at[1]));
        session.BuildRefused += _refused.Add;
        _script = Go().GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; }

    private NVector3 Me => _session.Predicted.Position;
    private Cellar Cave => _session.Terrain!.Cellars.FirstOrDefault(c => c.Natural && c.X == (int)_mouth.X && c.Z == (int)_mouth.Y);
    private bool IsOpen(RockCell c) => c.InRoom || _session.Terrain!.DugFrom(Cave.Id).Contains(c);
    private int Stones() => _session.Pack.CountOf(_session.Data.Find("stone")!.Index);

    private void Next(string done)
    {
        _notes.Add($"{done} {(_step - _since) / 30f:0.0}s");
        _since = _step;
    }

    private IEnumerable<int> Until(Func<bool> done, string what, float seconds)
    {
        int left = (int)(seconds * 30);
        while (!done() && left-- > 0)
            yield return 1;
        if (left <= 0)
            _problems.Add($"waited in vain until {what}. Refused for {string.Join(", ", _refused.Distinct())}");
    }

    private IEnumerable<int> WalkTo(float x, float z, float near = 0.6f)
    {
        for (int left = 200; left > 0; left--)
        {
            var way = new NVector2(x - Me.X, z - Me.Z);
            if (way.Length() < near)
                yield break;
            _yaw = MathF.Atan2(-way.X, -way.Y);
            _move = new Vector2(0, 1f);
            yield return 1;
        }
        _move = Vector2.Zero;
        _problems.Add($"could not walk to {x - Cave.X}, {z - Cave.Z}: stopped at {Me.X - Cave.X:0.0}, {Me.Y - Cave.Height:0.0}, {Me.Z - Cave.Z:0.0}");
    }

    private IEnumerable<int> WalkTo(RockCell cell)
    {
        var to = Tunnels.MiddleOf(Cave, cell);
        foreach (int w in WalkTo(to.X, to.Z))
            yield return w;
        float deep = Cave.Height - Me.Y, floor = cell.InRoom ? Cellar.FloorDepth : cell.IsStairs ? (Cellar.FloorDepth + Tunnels.FloorDepth) / 2f : Tunnels.FloorDepth;
        if (MathF.Abs(deep - floor) > (cell.IsStairs ? 0.7f : 0.3f))
            _problems.Add($"in {cell} it is {deep:0.00} m deep, not {floor:0.00}");
        if (_session.Terrain!.Inside(Me) == null)
            _problems.Add($"{cell} does not count as underground");
    }

    private IEnumerable<int> Along(IEnumerable<RockCell> way) => way.SelectMany(WalkTo);

    /// <summary>The shortest way from one block to another, without the first.</summary>
    private List<RockCell> Way(RockCell from, Func<RockCell, bool> to)
    {
        var before = new Dictionary<RockCell, RockCell> { [from] = from };
        var next = new Queue<RockCell>([from]);
        while (next.TryDequeue(out var at))
        {
            if (to(at))
            {
                var way = new List<RockCell>();
                for (; at != from; at = before[at])
                    way.Add(at);
                way.Reverse();
                return way;
            }
            for (int side = 0; side < 4; side++)
                if (Tunnels.Joined(at, side, IsOpen) && before.TryAdd(at.Next(side), at))
                    next.Enqueue(at.Next(side));
        }
        return [];
    }

    private IEnumerable<int> Take(string name, float yaw, float pitch)
    {
        if (DisplayServer.GetName() == "headless")
            yield break;
        _move = Vector2.Zero;
        (_yaw, Pitch) = (yaw, pitch);
        yield return 40;
        Picture = name;
        yield return 1;
        Picture = null;
        yield return 1;
    }

    /// <summary>A cart that goes in must come out again.</summary>
    private IEnumerable<int> Cart()
    {
        RemoteObject? Mine() => _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Cart);
        _yaw = MathF.PI;
        _session.MakeCart();
        foreach (int w in Until(() => Mine() is { Resting: true }, "it has a cart", 15))
            yield return w;
        if (Mine() is not { } cart)
            yield break;
        var end = CartShape.ShaftsEnd(cart.Latest);
        _session.Teleport(end.X, end.Z);
        yield return 30;
        _session.Pull(cart.Id);
        foreach (int w in Until(() => _session.Predicted.Burden == Burden.Cart, "it holds the cart", 5))
            yield return w;
        foreach (int w in WalkTo(Cave.X + 2f, Cave.Z - 0.5f).Concat(WalkTo(Cave.X + 2f, Cave.Z + 9.5f)))
            yield return w;
        var axle = _session.Predicted.Axle;
        if (_session.Predicted.Burden != Burden.Cart || axle.Y > Cave.Height - 2f)
            _problems.Add($"the cart did not come along: {axle.Y - Cave.Height:0.0} m high, {_session.Predicted.Burden}");
        // Back up, pushing it ahead until it is out of the way
        (_yaw, _move) = (0f, new Vector2(0, 1f));
        foreach (int w in Until(() => _session.Predicted.Axle.Z < Cave.Z - 2f, "the cart is pushed back out", 20))
            yield return w;
        axle = _session.Predicted.Axle;
        _notes.Add($"cart left at {axle.X - Cave.X:0.0}, {axle.Y - Cave.Height:0.0}, {axle.Z - Cave.Z:0.0}");
        Next("took a cart in and out");
        _move = Vector2.Zero;
        _session.PutDown();
        foreach (int w in Until(() => _session.Predicted.Burden == Burden.None, "it let go", 5))
            yield return w;
    }

    private IEnumerable<int> Go()
    {
        _session.Teleport(_mouth.X + (_role == "explorer" ? 1f : 3f), _mouth.Y - 9f);
        if (_role == "prospector")
        {
            _session.GiveItem(_session.Data.Find("stone_pick")!.Index, 1);
            _session.GiveItem(_session.Data.Find("hatch")!.Index, 1);
        }
        foreach (int w in Until(() => Cave.Id != 0 && _session.Terrain!.RockOf(Cave.Id).Count > 20, "the cave is known", 15))
            yield return w;
        if (_problems.Count > 0)
            yield break;
        yield return 30;
        var open = _session.Terrain!.DugFrom(Cave.Id);
        var veins = _session.Terrain.RockOf(Cave.Id).Where(r => !r.Value.Open).Select(r => r.Key).ToList();
        _notes.Add($"{open.Count} blocks, {veins.Count} veins");
        _before = _session.Corrections;
        foreach (int w in Take("mouth", MathF.PI, -0.15f))
            yield return w;
        if (_role == "prospector")
        {
            foreach (int w in Until(() => _session.Brought >= 0, "it has a hatch", 10))
                yield return w;
            int pick = _session.Hand;
            _session.Hold(Math.Max(0, _session.Brought));
            _session.PlaceHatch(Me + new NVector3(2f, 0f, -4f));
            _session.Hold(pick);
            foreach (int w in Until(() => _refused.Contains(BuildProblem.NearCave), "it may not dig here", 5))
                yield return w;
            _session.DropItem(Math.Max(0, _session.Brought), 1);
            yield return 20;
        }
        if (_role == "successor")
            foreach (int w in Cart())
                yield return w;
        var start = new RockCell(0, 0);
        foreach (int w in WalkTo(Cave.X + 2f, Cave.Z - 1f).Concat(WalkTo(Cave.X + 2f, Cave.Z + 5.5f)).Concat(WalkTo(start)))
            yield return w;
        Next("went in");
        var at = start;
        if (_role == "explorer")
        {
            var left = open.ToHashSet();
            while (left.Count > 0 && _problems.Count < 5)
            {
                var way = Way(at, left.Contains);
                if (way.Count == 0)
                {
                    _problems.Add($"no way to {left.Count} blocks such as {left.First()}");
                    break;
                }
                foreach (int w in Along(way))
                    yield return w;
                at = way[^1];
                left.ExceptWith(way);
                if (left.Count == open.Count / 2)
                    foreach (int w in Take("passage", _yaw, -0.05f))
                        yield return w;
            }
            Next("saw all of it");
        }
        else
        {
            // One that can be faced from the middle of the block before it
            bool Beside(RockCell c) => !c.InRoom && !c.IsStairs && Enumerable.Range(0, 4).Any(s => veins.Contains(c.Next(s)));
            var way = Way(at, Beside);
            foreach (int w in Along(way))
                yield return w;
            at = way.Count > 0 ? way[^1] : at;
            _move = Vector2.Zero;
            int side = Enumerable.Range(0, 4).First(s => veins.Contains(at.Next(s)));
            var vein = at.Next(side);
            _yaw = side switch { 0 => MathF.PI / 2f, 1 => -MathF.PI / 2f, 2 => 0f, _ => MathF.PI };
            yield return 10;
            foreach (int w in Take("vein", _yaw, -0.05f))
                yield return w;
            byte? holds = _session.Terrain.RockAt(Cave.Id, vein)?.Left;
            if (_role == "successor")
            {
                if (holds != RockState.Full - 1)
                    _problems.Add($"after the restart, the vein is {holds}");
            }
            else
            {
                int had = Stones();
                _swing = true;
                foreach (int w in Until(() => _session.Terrain.RockAt(Cave.Id, vein)?.Left == RockState.Full - 1, "the vein is less full", 60))
                    yield return w;
                _swing = false;
                yield return 20;
                if (Stones() < had + 3)
                    _problems.Add($"only got {Stones() - had} stones");
            }
            Next("was at a vein");
        }
        foreach (int w in Along(Way(at, c => c == start)).Concat(WalkTo(Cave.X + 2f, Cave.Z + 5.5f)).Concat(WalkTo(Cave.X + 2f, Cave.Z - 2f)))
            yield return w;
        _move = Vector2.Zero;
        if (Me.Y < Cave.Height - 0.5f)
            _problems.Add($"still {Cave.Height - Me.Y:0.0} m down after coming back out");
        Next("came back out");
        // Until the next save
        yield return 90;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (!_done && --_wait <= 0)
        {
            _done = !_script.MoveNext();
            _wait = _done ? 0 : _script.Current;
        }
        return (_move, _yaw, _swing ? Buttons.Attack : Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[cave] {_role} PROBLEM: {p}");
        GD.Print($"[cave] RESULT role={_role} problems={_problems.Count} ground={_session.Terrain!.Fingerprint():x16} corrections={_session.Corrections - _before} largest={_session.LargestCorrection:0.00}m {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
