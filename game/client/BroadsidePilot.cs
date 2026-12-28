using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks ships that fight. "broadsider" loads a cannon on one ship and shoots two balloons of another one full of holes. "carpenter" is on that,
/// feels it sink, repairs the balloons, and then asks a mooring post on the ground where the ship is.
/// </summary>
public sealed class BroadsidePilot : IPilot
{
    private const int Second = 30;
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly Func<string> _prompt, _edge;
    private readonly GunField _guns;
    private readonly Func<int> _holes;
    private readonly List<string> _problems = [], _struck = [];
    private readonly IEnumerator<int> _work;
    private int _wait, _step, _heard, _flown, _shown;
    private float _yaw, _sank;
    private NVector3? _goal;
    private bool _done;
    private double _clock;

    public BroadsidePilot(ClientSession session, string role, Func<string> prompt, GunField guns, Func<string> edge, Func<int> holes)
    {
        _holes = holes;
        (_session, _role, _prompt, _guns, _edge) = (session, role, prompt, guns, edge);
        session.Shot += (_, cannon) => _heard += cannon ? 1 : 0;
        session.PieceStruck += (_, piece, worn, _) => _struck.Add($"{session.FindPiece(piece)?.Piece.Shape} {worn:0.00}");
        session.BuildRefused += why => _problems.Add($"was refused: {why}");
        _work = (role == "carpenter" ? Save() : Shoot()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.1f;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (Picture, _clock) = (null, clock);
        // All the way of a ball, and what it does at the end
        _flown = _session.Arrows.Any(a => a.Look == ShotLook.Cannonball) ? 12 : _flown - 1;
        if (_flown > 0 && _shown < 40)
            Picture = $"broadside-{_role}-{_shown++:00}";
        if (!_done && ++_step > 95 * Second)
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
            _problems.Add($"waited in vain until {what}. The prompt was \"{_prompt()}\"");
    }

    private void Give(string item, int count) => _session.GiveItem(_session.Data.Find(item)!.Index, count);
    private static IEnumerable<Piece> PiecesOf(ShipFrame ship) => ship.Hull!.Buildings.Values.SelectMany(b => b.Pieces);
    private static bool Armed(ShipFrame ship) => PiecesOf(ship).Any(p => p.Shape == PieceShape.Cannon);
    private bool At(NVector3 spot) => ((spot - _session.Predicted.Position) with { Y = 0f }).Length() < 0.3f;

    /// <summary>Gets onto the ship with a cannon, or the one without.</summary>
    private IEnumerable<int> Board(bool armed)
    {
        yield return 60;
        ShipFrame? ship = null;
        foreach (int w in Until(() => (ship = _session.Frames.Ships.FirstOrDefault(s => s.Hull != null && Armed(s) == armed)) != null, "there is a ship"))
            yield return w;
        for (int i = 0; i < 10 && ship != null && _session.Predicted.Frame != ship.Id; i++)
        {
            // Not onto a balloon
            var beside = Placed(ship).ToWorld(new NVector3(0f, 0f, 3.4f));
            _session.Teleport(beside.X, beside.Z);
            yield return 40;
        }
        if (ship == null || _session.Predicted.Frame != ship.Id)
            _problems.Add("never got aboard");
    }

    private IEnumerable<int> Shoot()
    {
        foreach (int w in Board(armed: true))
            yield return w;
        Give("fire_powder", 12);
        yield return 5;
        _goal = new NVector3(2.1f, 0f, 3.2f);
        foreach (int w in Until(() => At(_goal.Value), "it stands beside the cannon"))
            yield return w;
        _yaw = -Mathf.Pi / 2f;
        foreach (int w in Until(() => _prompt().Contains("To load this cannon you need 1 cannonball"), "it says what is missing"))
            yield return w;
        Give("cannonball", 3);
        foreach (int w in Until(() => _session.Frames.Ships.Any(s => s.Id != _session.Predicted.Frame && s.Hull != null) && _session.Entities.Count > 0, "someone is on the other ship", 30 * Second))
            yield return w;
        yield return 3 * Second;
        var other = _session.Frames.Ships.First(s => s.Id != _session.Predicted.Frame);
        // First at its side, then at two balloons
        for (int i = -1; i < 2; i++)
        {
            foreach (int w in Until(() => _prompt().Contains("R: load the cannon (4 fire powder and 1 cannonball)"), "it can be loaded"))
                yield return w;
            _guns.Use();
            foreach (int w in Until(() => _guns.Fires, "it is loaded"))
                yield return w;
            int side = i;
            NVector3 Target() => Placed(other).ToWorld(side < 0 ? Side(other) : Balloon(other, side));
            for (int k = 0; k < 30; k++)
            {
                // From the camera, which is behind them and to one side
                var to = Target() - _guns.GetViewport().GetCamera3D().GlobalPosition.ToShared();
                (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
                yield return 1;
            }
            if (!_prompt().Contains("R: fire the cannon") || _prompt().Contains("can't"))
                _problems.Add($"it can't be fired: \"{_prompt()}\"");
            if (i <= 0)
            {
                Picture = "broadside-aimed";
                yield return 5;
            }
            int before = _struck.Count(s => s.StartsWith("Balloon")), all = _struck.Count;
            _guns.Use();
            foreach (int w in Until(() => _heard > side + 1, "the cannon fires"))
                yield return w;
            yield return 2;
            Picture = $"broadside-fired-{i + 1}";
            foreach (int w in Until(() => side < 0 ? _struck.Count > all && _holes() > 0 : _struck.Count(s => s.StartsWith("Balloon")) > before, side < 0 ? "there is a hole in the ship" : "a balloon is hit", 3 * Second))
                yield return w;
            if (i < 0)
            {
                yield return 2 * Second;
                Picture = "broadside-hole";
            }
        }
        float high = Placed(other).Middle.Y;
        yield return 4 * Second;
        if (Placed(other).Middle.Y > high - 1f)
            _problems.Add($"the other ship does not sink: {_session.StateOf(other.Id)}");
        Picture = "broadside-sinking";
        yield return 5;
        _goal = new NVector3(2.6f, 0f, -0.4f);
        foreach (int w in Until(() => At(_goal.Value), "it stands in front of the cannon"))
            yield return w;
        (_yaw, Pitch) = (Mathf.Pi - 0.15f, -0.25f);
        yield return 20;
        Picture = "broadside-cannon";
        yield return 5;
    }

    /// <summary>The middle of a part of its left side.</summary>
    private static NVector3 Side(ShipFrame ship)
    {
        var home = ship.Hull!.Buildings.Values.First();
        return home.Pieces.Where(p => p.Shape is not (PieceShape.Balloon or PieceShape.Sail)).Select(home.MiddleOf).OrderBy(m => m.X + 0.1f * MathF.Abs(m.Z)).First();
    }

    /// <summary>The middle of one of the balloons on the left.</summary>
    private static NVector3 Balloon(ShipFrame ship, int z)
    {
        var home = ship.Hull!.Buildings.Values.First();
        return home.MiddleOf(home.Pieces.First(p => p.Shape == PieceShape.Balloon && p.At.X == -1 && p.At.Z == z));
    }

    private IEnumerable<int> Save()
    {
        foreach (int w in Board(armed: false))
            yield return w;
        Give("stone_hammer", 1);
        yield return 5;
        Give("cloud_silk", 10);
        for (int i = 0; i < 3; i++)
        {
            yield return 5;
            Give("hide", 10);
        }
        ushort aboard = _session.Predicted.Frame;
        ShipFrame ship = _session.Frames.Ship(aboard)!;
        _goal = new NVector3(0.6f, 0f, 1.6f);
        foreach (int w in Until(() => At(_goal.Value), "it stands beside the balloons"))
            yield return w;
        for (int i = 0; i < 8; i++)
            if (_session.Pack.KindIn(i)?.Tool == ToolKind.Hammer)
                _session.Hold(i);
        float high = Placed(ship).Middle.Y;
        foreach (int w in Until(() => _heard >= 1 && _holes() > 0, "there is a hole in the ship", 60 * Second))
            yield return w;
        // Goes there and looks at it.
        _goal = Side(ship) with { Y = 0f } + new NVector3(1.9f, 0f, 1.6f);
        for (int k = 0; k < 2 * Second; k++)
        {
            var to = Side(ship) - Placed(ship).ToLocal(_guns.GetViewport().GetCamera3D().GlobalPosition.ToShared());
            if (At(_goal.Value))
                (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
            yield return 1;
        }
        Picture = "broadside-hole-near";
        yield return 5;
        _goal = new NVector3(0.6f, 0f, 1.6f);
        foreach (int w in Until(() => _heard == 3 && _session.StateOf(aboard) is var s && s.Weight > s.Lift, "the ship is too heavy", 60 * Second))
            yield return w;
        yield return 6 * Second;
        Picture = "broadside-holes";
        // Looks at each of the two, and clicks.
        foreach (float z in new[] { 0f, 3f })
        {
            // The camera moves along whenever they turn.
            for (int k = 0; k < 15; k++)
            {
                var to = Balloon(ship, (int)(z / 3f)) - Placed(ship).ToLocal(_guns.GetViewport().GetCamera3D().GlobalPosition.ToShared());
                (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
                yield return 1;
            }
            foreach (int w in Until(() => _prompt().Contains("Click: repair it"), "the balloon can be repaired"))
                yield return w;
            // The server lets a blow or so pass between two repairs.
            yield return Second;
            var balloon = PiecesOf(ship).First(p => p.Shape == PieceShape.Balloon && p.At.X == -1 && p.At.Z == (int)(z / 3f));
            _session.Mend(balloon.Id);
            foreach (int w in Until(() => !_prompt().Contains("repair it"), "the balloon is whole"))
                yield return w;
        }
        foreach (int w in Until(() => _session.StateOf(aboard) is var s && s.Weight < s.Lift, "the ship can stay up"))
            yield return w;
        yield return 2 * Second;
        float saved = Placed(ship).Middle.Y;
        _sank = high - saved;
        yield return 2 * Second;
        if (_session.Predicted.Frame != aboard || MathF.Abs(Placed(ship).Middle.Y - saved) > 0.05f || _sank < 2f)
            _problems.Add($"the ship was not saved: it sank {_sank:0.0} m, and then {saved - Placed(ship).Middle.Y:0.00} m");

        // A post on the ground knows where it is.
        _goal = null;
        var start = _session.Terrain!.Land.Starts[0];
        _session.Teleport(start.X + 91.5f, start.Z + 2.7f);
        yield return 60;
        (_yaw, Pitch) = (0f, -0.35f);
        foreach (int w in Until(() => _prompt().Contains("E: see where your ships are"), "it stands beside the post"))
            yield return w;
        var post = _session.Builds!.Buildings.Values.SelectMany(b => b.Pieces).First(p => p.Shape == PieceShape.Post);
        _session.UsePiece(post.Id);
        foreach (int w in Until(() => _edge().Contains("Your ship: ") && _edge().Contains("not tied up"), "the post tells where the ship is"))
            yield return w;
        Picture = "mooring-post";
        yield return 5;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[broadside] {_role} PROBLEM: {p}");
        GD.Print(FormattableString.Invariant($"[broadside] RESULT role={_role} shots={_heard} sank={_sank:0.0} struck: {string.Join(", ", _struck)} problems={_problems.Count} in {_step / Second} s"));
        return _problems.Count == 0 ? 0 : 1;
    }
}
