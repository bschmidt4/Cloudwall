using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks building ships. "shipwright" lays a keel with the mouse, builds a small ship on it from the ground, goes aboard, puts something into its chest,
/// and builds and takes down a wall by looking at it. "stowaway" is a stranger who robs the chest but can take nothing apart. "salvager" looks at the
/// ship once the server was killed and restarted.
/// </summary>
public sealed class ShipwrightPilot : IPilot
{
    private const int TimeLimit = 130 * SimConfig.TickRate, Stones = 5;

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _stages = [];
    private readonly List<BuildProblem> _refused = [];
    private readonly IEnumerator<int> _script;
    private NVector3 _spot;
    private int _step, _wait, _since, _aboard = -1;
    private float _yaw, _largest;
    private Vector2 _move;
    private bool _done;

    public ShipwrightPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.BuildRefused += _refused.Add;
        _script = (role switch { "shipwright" => Work(), "stowaway" => Rob(), _ => Look() }).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; }
    /// <summary>Whether to click on what the player looks at.</summary>
    public bool Click { get; private set; }

    private ShipFrame? Ship => _session.Frames.Ships.FirstOrDefault();
    private Building? Home => Ship?.Hull!.Buildings.Values.FirstOrDefault();
    private Placed On => _session.Frames.At(Ship!.Id, _session.FrameTick(_clock));
    private double _clock;
    private ushort Item(string id) => _session.Data.Find(id)!.Index;
    private int Aboard => TestShip.Small(_session.Data).Count;

    private void Check(bool good, string problem)
    {
        if (!good)
            _problems.Add(problem);
    }

    private void Next(string done)
    {
        _stages.Add($"{done} {(_step - _since) / 30f:0.0}s");
        _since = _step;
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 300)
    {
        int left = limit;
        while (!done() && left-- > 0)
            yield return 1;
        Check(left > 0, $"waited in vain until {what} (holding {_session.Shoulder}, {_session.Predicted.Burden}, at {_session.Predicted.Position} on {_session.Predicted.Frame}, refused {string.Join(", ", _refused.TakeLast(4))})");
    }

    /// <summary>Goes to a place beside or on the ship, along its axes.</summary>
    private void GoTo(NVector3 local)
    {
        var at = On.ToWorld(local);
        _session.Teleport(at.X, at.Z);
    }

    private IEnumerable<int> WalkTo(float x, float z)
    {
        for (int left = 240; left > 0; left--)
        {
            var on = On;
            NVector3 way = (new NVector3(x, 0, z) - on.ToLocal(_session.Here)) with { Y = 0 };
            if (way.Length() < 0.3f)
            {
                _move = Vector2.Zero;
                yield break;
            }
            way = on.Out(way);
            (_yaw, _move) = (MathF.Atan2(-way.X, -way.Z), new Vector2(0, 1));
            yield return 1;
        }
        _move = Vector2.Zero;
        _problems.Add($"could not walk to {x}, {z}: stopped at {On.ToLocal(_session.Here)}");
    }

    private IEnumerable<int> Board()
    {
        GoTo(new NVector3(0.8f, 0, -0.9f));
        foreach (int w in Until(() => _session.Predicted.Frame == Ship!.Id, "it is aboard"))
            yield return w;
        yield return 10;
        _aboard = _session.Corrections;
        foreach (int w in WalkTo(-1.2f, -0.9f).Concat(WalkTo(-2.3f, 2.5f)))
            yield return w;
    }

    private IEnumerable<int> Take(string item)
    {
        if (_session.Brought < 0)
            _session.GiveItem(Item(item), 1);
        foreach (int w in Until(() => _session.Brought >= 0, $"it has {item}"))
            yield return w;
        _session.Hold(Math.Max(0, _session.Brought));
        yield return 3;
    }

    /// <summary>Looks somewhere, takes a picture and builds with the mouse.</summary>
    private IEnumerable<int> ByEye(float yaw, float pitch, string picture)
    {
        (_yaw, Pitch) = (yaw, pitch);
        yield return 45;
        Picture = picture;
        Click = true;
        yield return 1;
        (Picture, Click) = (null, false);
    }

    private IEnumerable<int> Photo(string name, NVector3 local, float pitch)
    {
        if (DisplayServer.GetName() == "headless")
            yield break;
        GoTo(local);
        yield return 10;
        NVector3 way = On.Out(new NVector3(0, 0, 3f) - local);
        (_yaw, Pitch) = (MathF.Atan2(-way.X, -way.Z), pitch);
        yield return 40;
        Picture = name;
        yield return 1;
        Picture = null;
    }

    private IEnumerable<int> Work()
    {
        _session.Teleport(_spot.X, _spot.Z + 4f);
        yield return 30;
        foreach (int w in Take("keel"))
            yield return w;
        foreach (int w in ByEye(0.3f, -0.5f, "keel"))
            yield return w;
        foreach (int w in Until(() => Home?.Pieces.Count == 1, "the keel lies there"))
            yield return w;
        if (Ship == null)
            yield break;
        Check(MathF.Abs(On.Yaw - 0.3f) < 0.01f, $"its bow points along {On.Yaw}");
        Next("laid a keel");
        foreach (var (kind, at) in TestShip.Small(_session.Data).Skip(1))
        {
            var middle = Home!.MiddleOf(kind.Shape, at);
            bool Stands() => Home.Pieces.Any(p => p.Kind == kind && p.At == at);
            for (int tries = 0; tries < 3 && !Stands(); tries++)
            {
                GoTo(new NVector3((middle.X < 0f) == (tries % 2 == 0) ? -5.8f : 5.8f, 0, middle.Z));
                foreach (int w in Take(kind.Item.Id))
                    yield return w;
                _session.PlaceBrought(new Site(Home.Id, at));
                for (int i = 0; i < 24 && _session.Brought >= 0; i++)
                    yield return 1;
            }
            foreach (int w in Until(Stands, $"{kind.Item.Id} is at {at}", 30))
                yield return w;
        }
        Check(Home!.Pieces.All(p => p.Strength > 0), "something hangs in the air");
        var shape = ShipShape.Of(Home);
        Check(_session.Data.Ships!.Rise(shape) > 0.5f && shape is { Helm: true, Engines: > 0f, Sails: > 0f }, $"it would not fly: {shape}");
        Next($"built {Home.Pieces.Count} pieces");
        foreach (int w in Photo("ship", new NVector3(-9f, 0, -7f), 0.1f))
            yield return w;

        foreach (int w in Board())
            yield return w;
        var chest = Home.Pieces.Single(p => p.Shape == PieceShape.Chest);
        _session.GiveItem(Item("stone"), Stones);
        foreach (int w in Until(() => _session.Pack.CountOf(Item("stone")) == Stones, "it has stones"))
            yield return w;
        _session.UsePiece(chest.Id);
        foreach (int w in Until(() => _session.Chest != null, "the chest is open", 60))
            yield return w;
        _session.MoveInChest(false, Enumerable.Range(0, _session.Pack.Slots.Count).First(i => _session.Pack.KindIn(i)?.Index == Item("stone")), true, 2, Stones);
        foreach (int w in Until(() => _session.Chest?.Slots[2].Count == Stones, "the stones are in the chest", 60))
            yield return w;
        _session.CloseChest();
        Next("filled its chest");

        // One wall too many, at the front of the left side.
        int before = Home.Pieces.Count;
        foreach (int w in WalkTo(-3f, 1.8f).Concat(Take("wood_wall")))
            yield return w;
        Check(_session.Predicted.Frame == Ship!.Id && _session.InHand?.Id == "wood_wall", "it could not carry a wall aboard");
        foreach (int w in ByEye(On.FacingOut(0f), -0.35f, "wall"))
            yield return w;
        foreach (int w in Until(() => Home.Pieces.Count == before + 1, "the wall is built with the mouse", 60))
            yield return w;
        if (Home.Pieces.Count != before + 1)
            yield break;
        var wall = Home.Pieces.MaxBy(p => p.Id)!;
        Check(wall is { Shape: PieceShape.Wall, At: { X: -1, Level: 0, Z: 0 } } && (wall.At.Turn & 1) == 0, $"the wall went to {wall.At}");
        _session.GiveItem(Item("stone_hammer"), 1);
        int Hammer() => Enumerable.Range(0, Pack.HandSlots).FirstOrDefault(i => _session.Pack.KindIn(i)?.Tool == ToolKind.Hammer, -1);
        foreach (int w in Until(() => Hammer() >= 0, "it has a hammer"))
            yield return w;
        _session.Hold(Math.Max(0, Hammer()));
        yield return 5;
        _session.TakeDown(wall.Id);
        foreach (int w in Until(() => Home.Pieces.Count == before && _session.Brought >= 0, "it is taken down again", 60))
            yield return w;
        _session.DropItem(Math.Max(0, _session.Brought), 1);
        foreach (int w in Until(() => _session.Objects.Values.Any(o => o.Frame == Ship!.Id && o.Items.Item == Item("wood_wall")), "the wall lies on the deck", 60))
            yield return w;
        Next("built with the mouse aboard");
        foreach (int w in Photo("aboard", new NVector3(0.8f, 0, -0.9f), -0.25f))
            yield return w;
        // Until the stranger was there, and the next save.
        foreach (int w in Until(() => _session.Entities.Values.Any(e => e.Sample(double.MaxValue).Frame == Ship!.Id), "someone else comes aboard", 900))
            yield return w;
        yield return 330;
    }

    private IEnumerable<int> Rob()
    {
        _session.Teleport(_spot.X - 9f, _spot.Z);
        foreach (int w in Until(() => Home?.Pieces.Count >= Aboard, "the ship is finished", 2400))
            yield return w;
        if (Home == null)
            yield break;
        // Until something is in the chest and its owner is done.
        foreach (int w in Until(() => _session.Objects.Values.Any(o => o.Frame == Ship!.Id), "something lies on the deck", 1200).Concat(Board()))
            yield return w;
        var chest = Home.Pieces.Single(p => p.Shape == PieceShape.Chest);
        _session.UsePiece(chest.Id);
        foreach (int w in Until(() => _session.Chest?.Slots[2].Count == Stones, "it sees what is in the chest", 60))
            yield return w;
        _session.MoveInChest(true, 2, false, Enumerable.Range(0, _session.Pack.Slots.Count).First(i => _session.Pack.Slots[i].Empty), Stones);
        foreach (int w in Until(() => _session.Pack.CountOf(Item("stone")) == Stones, "it has the stones", 60))
            yield return w;
        _session.CloseChest();
        Next("robbed the chest");
        _session.GiveItem(Item("stone_hammer"), 1);
        yield return 30;
        _session.Hold(Enumerable.Range(0, Pack.HandSlots).FirstOrDefault(i => _session.Pack.KindIn(i)?.Tool == ToolKind.Hammer));
        yield return 10;
        _refused.Clear();
        _session.TakeDown(chest.Id);
        yield return 30;
        Check(_refused is [BuildProblem.Private], $"taking the chest apart was answered with {string.Join(", ", _refused)}");
        yield return 60;
    }

    private IEnumerable<int> Look()
    {
        _session.Teleport(_spot.X - 9f, _spot.Z);
        foreach (int w in Until(() => Home?.Pieces.Count >= Aboard, "the ship is there"))
            yield return w;
        if (Home == null)
            yield break;
        foreach (int w in Until(() => _session.Objects.Values.Any(o => o.Frame == Ship!.Id && o.Items.Item == Item("wood_wall")), "the wall lies on the deck"))
            yield return w;
        foreach (int w in Board())
            yield return w;
        _session.UsePiece(Home.Pieces.Single(p => p.Shape == PieceShape.Chest).Id);
        foreach (int w in Until(() => _session.Chest != null, "the chest is open", 60))
            yield return w;
        Check(_session.Chest?.Slots.All(s => s.Empty) == true, "what was stolen is back in the chest");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_step, _clock) = (_step + 1, clock);
        if (_step == 20)
            _spot = BuildPilot.FindSpot(_session);
        if (_step < 30 || _done)
            return (Vector2.Zero, _yaw, Buttons.None);
        if (_aboard >= 0 && _session.Corrections != _aboard)
            (_aboard, _largest) = (_session.Corrections, MathF.Max(_largest, _session.VisualOffset.Length()));
        if (_wait > 0)
            _wait--;
        if (_wait == 0)
        {
            try
            {
                // Everything after the first problem would only fail as well.
                if (_script.MoveNext() && _problems.Count == 0)
                    _wait = _script.Current;
                else
                    _done = true;
            }
            catch (Exception e)
            {
                _done = true;
                _problems.Add(e.ToString());
            }
        }
        if (_step > TimeLimit && !_done)
        {
            _done = true;
            _problems.Add($"took too long after {string.Join("; ", _stages)}");
        }
        return (_move, _yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        ulong print = 14695981039346656037;
        void Add(uint v) => print = (print ^ v) * 1099511628211;
        if (Ship is { } ship)
        {
            foreach (float f in new[] { On.Middle.X, On.Middle.Y, On.Middle.Z, On.Yaw })
                Add(BitConverter.SingleToUInt32Bits(f));
            foreach (var p in Home!.Pieces.OrderBy(p => p.Id))
                foreach (int v in new[] { ship.Id, (int)p.Id, p.Kind.Index, p.At.X, p.At.Level, p.At.Z, p.At.Turn, p.Strength })
                    Add((uint)v);
        }
        // On a ship that lies still everyone agrees on where they are.
        Check(_largest < 0.06f, $"was corrected by {_largest:0.000} m aboard");
        foreach (string p in _problems)
            GD.Print($"[yard] {_role} PROBLEM: {p}");
        GD.Print($"[yard] RESULT role={_role} problems={_problems.Count} ship={print:x16} pieces={Home?.Pieces.Count} largest={_largest:0.000} {string.Join("; ", _stages)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
