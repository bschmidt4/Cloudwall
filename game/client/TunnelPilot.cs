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
/// Checks tunnels. "miner" and "mate" get to know each other, and the miner builds a cellar and lets the mate dig there. The miner
/// digs stairs and a block, both dig one more at the same time, and the miner takes stone from a vein. The server is then killed.
/// The "heir", whom nobody knows, walks down to the end of the tunnels and is not allowed to dig.
/// </summary>
public sealed class TunnelPilot : IPilot
{
    private static readonly RockCell Stairs = new(-1, 0), First = new(-2, 0), Mine = new(-2, -1), Theirs = new(-2, 1), Vein = new(-3, 0);

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [];
    private readonly List<BuildProblem> _refused = [];
    private readonly IEnumerator<int> _script;
    private int _wait, _step, _since, _before;
    private float _yaw;
    private Vector2 _move;
    private bool _swing, _done;
    private NVector3 _spot;

    public TunnelPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.BuildRefused += _refused.Add;
        _script = (role == "heir" ? Visit() : Work()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; }

    private NVector3 Me => _session.Predicted.Position;
    private Cellar Room => _session.Terrain!.Cellars.Where(c => !c.Natural).First();
    private bool Dug(RockCell cell) => _session.Terrain!.RockAt(Room.Id, cell) is { Open: true };

    /// <summary>The nearest place where the vein is where it should be, and the ground allows the rest.</summary>
    private NVector3 FindSpot()
    {
        var land = _session.Terrain!.Land;
        var start = land.Starts[0];
        int clear = _session.Data.Building.StartClear + 20;
        for (int ring = clear; ring < 700; ring += 4)
            for (int i = 0; i < 48; i++)
            {
                int x = (int)(start.X + ring * MathF.Cos(i * MathF.Tau / 48f)), z = (int)(start.Z + ring * MathF.Sin(i * MathF.Tau / 48f));
                var rules = _session.Data.Tunnels!;
                var sketch = new Cellar(1, x, z, 0f);
                if (land.Starts.Any(s => new NVector2(s.X - x, s.Z - z).Length() < clear) || !rules.IsVein(sketch, Vein) || rules.IsVein(sketch, Mine) || rules.IsVein(sketch, Theirs))
                    continue;
                var ground = new TerrainMap(land);
                if (ground.TryPlaceCellar(1, new NVector3(x, 0, z), out var cellar, out _)
                    && new[] { Stairs, First, Mine, Theirs }.All(cell => ground.CanDig(cellar, cell) == RockProblem.None))
                    return new NVector3(x, cellar.Height, z);
            }
        throw new InvalidOperationException("There is no room for a tunnel.");
    }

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

    private IEnumerable<int> WalkTo(float x, float z)
    {
        for (int left = 300; left > 0; left--)
        {
            var way = new NVector2(x - Me.X, z - Me.Z);
            if (way.Length() < 0.3f)
            {
                _move = Vector2.Zero;
                yield return 3;
                yield break;
            }
            _yaw = MathF.Atan2(-way.X, -way.Y);
            _move = new Vector2(0, way.Length() < 1f ? 0.5f : 1f);
            yield return 1;
        }
        _move = Vector2.Zero;
        _problems.Add($"could not walk to {x - _spot.X}, {z - _spot.Z}: stopped at {Me - _spot}");
    }

    private IEnumerable<int> WalkTo(RockCell cell)
    {
        var to = Tunnels.MiddleOf(Room, cell);
        return WalkTo(to.X, to.Z);
    }

    private IEnumerable<int> Down()
    {
        // Around the hatch, so that nobody falls in from the side
        foreach (int w in WalkTo(Room.X + 1f, Room.Z - 1.5f))
            yield return w;
        foreach (int w in WalkTo(Room.X + 1f, Room.Z + 6.5f))
            yield return w;
        Level(Cellar.FloorDepth, "in the room");
    }

    private void Level(float depth, string where)
    {
        if (MathF.Abs(Me.Y - (Room.Height - depth)) > 0.06f)
            _problems.Add($"not {where} but {Room.Height - Me.Y:0.00} m down");
    }

    /// <summary>Digs out a block from wherever we stand.</summary>
    private IEnumerable<int> DigOut(RockCell cell)
    {
        var to = Tunnels.MiddleOf(Room, cell) - Me;
        // Straight at the wall
        _yaw = MathF.Abs(to.X) > MathF.Abs(to.Z) ? MathF.Atan2(-to.X, 0f) : MathF.Atan2(0f, -to.Z);
        _swing = true;
        foreach (int w in Until(() => Dug(cell), $"{cell} is dug out", 25))
            yield return w;
        _swing = false;
        yield return 10;
    }

    private int Stones() => _session.Pack.CountOf(_session.Data.Find("stone")!.Index);

    private IEnumerable<int> Take(string name, float yaw, float pitch)
    {
        if (DisplayServer.GetName() == "headless")
            yield break;
        (_yaw, Pitch) = (yaw, pitch);
        yield return 40;
        Picture = name;
        yield return 1;
        Picture = null;
        yield return 1;
    }

    private IEnumerable<int> Work()
    {
        bool leads = _role == "miner";
        _session.Teleport(_spot.X + (leads ? -5 : -7), _spot.Z - 3);
        foreach (int w in Until(() => _session.Entities.Count > 0, "someone else is there", 20))
            yield return w;
        yield return leads ? 30 : 60;
        // Again now and then, because the other may still have been too far away the first time.
        int offered = 0;
        bool Met()
        {
            if (_session.People.Count == 0 && offered++ % 60 == 0)
                _session.Greet(_session.Entities.Keys.FirstOrDefault());
            return _session.People.Count == 1;
        }
        foreach (int w in Until(Met, "they have met", 20))
            yield return w;
        for (int i = 0; i < 2; i++)
            _session.GiveItem(_session.Data.Find("stone_pick")!.Index, 1);
        if (leads)
        {
            _session.Allow("mate", true);
            _session.GiveItem(_session.Data.Find("hatch")!.Index, 1);
            foreach (int w in Until(() => _session.Brought >= 0, "it has a hatch", 10))
                yield return w;
            int pick = _session.Hand;
            _session.Hold(Math.Max(0, _session.Brought));
            _session.PlaceHatch(_spot);
            _session.Hold(pick);
        }
        foreach (int w in Until(() => _session.Terrain!.Cellars.Count(c => !c.Natural) == 1, "there is a cellar", 20))
            yield return w;
        if (_problems.Count > 0)
            yield break;
        Next("built a cellar");
        _before = _session.Corrections;
        if (!leads)
        {
            foreach (int w in Until(() => Dug(First), "the first tunnel is dug", 60))
                yield return w;
        }
        foreach (int w in Down())
            yield return w;
        if (leads)
        {
            foreach (int w in WalkTo(Room.X - 1f, Room.Z + 6.5f).Concat(Take("room", MathF.PI / 2f, -0.1f)).Concat(DigOut(Stairs)))
                yield return w;
            var end = Tunnels.CornerOf(Room, Stairs);
            foreach (int w in WalkTo(end.X + 0.6f, end.Y + 1.5f).Concat(DigOut(First)))
                yield return w;
            Next("dug down");
        }
        foreach (int w in WalkTo(First))
            yield return w;
        Level(Tunnels.FloorDepth, "in the tunnel");
        foreach (int w in DigOut(leads ? Mine : Theirs))
            yield return w;
        foreach (int w in Until(() => Dug(Mine) && Dug(Theirs), "both side tunnels are dug", 30))
            yield return w;
        if (_problems.Count > 0)
            yield break;
        Next("dug to both sides");
        foreach (int w in WalkTo(leads ? Mine : Theirs))
            yield return w;
        Level(Tunnels.FloorDepth, "in the side tunnel");
        if (leads)
        {
            foreach (int w in WalkTo(First))
                yield return w;
            if (_session.Terrain!.RockAt(Room.Id, Vein)?.Left != RockState.Full)
                _problems.Add($"the vein is {_session.Terrain.RockAt(Room.Id, Vein)}");
            foreach (int w in Take("vein", MathF.PI / 2f, -0.05f))
                yield return w;
            _yaw = MathF.PI / 2f;
            int had = Stones();
            _swing = true;
            foreach (int w in Until(() => Stones() >= had + 11, "it has 11 stones from the vein", 25))
                yield return w;
            _swing = false;
            yield return 20;
            if (_session.Terrain.RockAt(Room.Id, Vein)?.Left != RockState.Full - 1)
                _problems.Add($"after mining, the vein is {_session.Terrain.RockAt(Room.Id, Vein)}");
            Next("mined stone");
            foreach (int w in Take("stairs", -MathF.PI / 2f, 0.1f))
                yield return w;
        }
        else
            foreach (int w in Until(() => _session.Terrain!.RockAt(Room.Id, Vein)?.Left == RockState.Full - 1, "the vein is less full", 40))
                yield return w;
        // Back up into the open, which only works if nothing holds them down there
        foreach (int w in WalkTo(First).Concat(WalkTo(Room.X - 0.5f, Room.Z + 6.5f)).Concat(WalkTo(Room.X + 1f, Room.Z + 6.5f)).Concat(WalkTo(Room.X + 1f, Room.Z - 1.5f)))
            yield return w;
        if (Me.Y < Room.Height - 0.3f)
            _problems.Add($"still {Room.Height - Me.Y:0.0} m down after coming back up");
        Next("came back up");
        // Until the next save
        yield return 90;
    }

    private IEnumerable<int> Visit()
    {
        _session.Teleport(_spot.X + 1f, _spot.Z - 3f);
        _session.GiveItem(_session.Data.Find("stone_pick")!.Index, 1);
        foreach (int w in Until(() => _session.Terrain!.Cellars.Count(c => !c.Natural) == 1 && Dug(Theirs), "the tunnels are still there", 10))
            yield return w;
        if (_problems.Count > 0)
            yield break;
        _before = _session.Corrections;
        foreach (int w in Down().Concat(WalkTo(First)).Concat(WalkTo(Theirs)))
            yield return w;
        Level(Tunnels.FloorDepth, "in the side tunnel");
        _yaw = MathF.PI;
        _swing = true;
        foreach (int w in Until(() => _refused.Contains(BuildProblem.Claimed), "it is not allowed to dig", 8))
            yield return w;
        _swing = false;
        Next("walked down and was kept from digging");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (_wait == 0 && _spot == default)
        {
            // Everything has to arrive first.
            (_spot, _wait) = (FindSpot(), 60);
        }
        else if (!_done && --_wait <= 0)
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
            GD.Print($"[tunnel] {_role} PROBLEM: {p}");
        GD.Print($"[tunnel] RESULT role={_role} problems={_problems.Count} ground={_session.Terrain!.Fingerprint():x16} corrections={_session.Corrections - _before} largest={_session.LargestCorrection:0.00}m {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
