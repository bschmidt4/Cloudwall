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
/// Checks wear on a server where wood lasts less than a minute. "mender" and "neglecter" each build a foundation and a wall.
/// The mender repairs theirs, so it outlives the other, and the neglecter sees both. The server is then killed. The
/// "returner" finds the mender's wall as worn as it was, and sees it crumble.
/// </summary>
public sealed class WearPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [];
    private readonly IEnumerator<int> _script;
    private readonly List<BuildProblem> _refused = [];
    private int _wait;
    private bool _done;

    public WearPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.BuildRefused += _refused.Add;
        _script = (role == "returner" ? Return() : Work()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; }

    private NVector3 _spot;

    private NVector3 FindSpot()
    {
        var ground = new TerrainMap(_session.Terrain!.Land);
        var start = ground.Land.Starts[0];
        int clear = _session.Data.Building.StartClear + 15;
        for (int ring = clear; ring < 500; ring += 5)
            for (int i = 0; i < 24; i++)
            {
                int x = (int)(start.X + ring * MathF.Cos(i * MathF.Tau / 24f)), z = (int)(start.Z + ring * MathF.Sin(i * MathF.Tau / 24f));
                if (ground.Land.Starts.All(s => new NVector2(s.X - x, s.Z - z).Length() > clear) && Level(ground, x, z, 0) && Level(ground, x, z, 20))
                    return new NVector3(x, ground.HeightAt(x, z), z);
            }
        throw new InvalidOperationException("There is no room for two walls.");
    }

    private static bool Level(TerrainMap ground, int x, int z, int aside) =>
        Enumerable.Range(-3, 7).All(dx => Enumerable.Range(-3, 7).All(dz => MathF.Abs(ground.HeightAt(x + aside + dx, z + dz) - ground.HeightAt(x + aside, z)) < 0.6f
            && !ground.Land.HasWater(x + aside + dx, z + dz) && !ground.Flora.Covers(x + aside + dx, z + dz)));

    private NVector3 Place(bool mender) => _spot + new NVector3(mender ? 0 : 20, 0, 0);

    private Building? BuiltAt(NVector3 at) => _session.Builds?.Buildings.Values.FirstOrDefault(b => NVector2.Distance(new(b.Middle.X, b.Middle.Z), new(at.X, at.Z)) < 5f);
    private Piece? WallAt(NVector3 at) => BuiltAt(at)?.Pieces.FirstOrDefault(p => p.Shape == PieceShape.Wall);

    private IEnumerable<int> Until(Func<bool> done, string what, float seconds)
    {
        int left = (int)(seconds * 30);
        while (!done() && left-- > 0)
            yield return 1;
        if (left <= 0)
            _problems.Add($"waited in vain until {what}");
    }

    private IEnumerable<int> Build(string item, Func<Site?> where)
    {
        var kind = _session.Data.PieceOf(_session.Data.Find(item))!;
        int before = _session.Builds!.Count;
        _session.GiveItem(kind.Item.Index, 1);
        foreach (int w in Until(() => _session.Shoulder != null, $"it has a {item}", 5))
            yield return w;
        if (where() is { } site)
            _session.Place(site);
        else
            _problems.Add($"there is no place for a {item}");
        foreach (int w in Until(() => _session.Shoulder == null, $"the {item} is built. It was refused for {string.Join(", ", _refused)}", 5))
            yield return w;
    }

    private IEnumerable<int> Work()
    {
        bool mends = _role == "mender";
        NVector3 mine = Place(mends), other = Place(!mends);
        _session.GiveItem(_session.Data.Find("stone_hammer")!.Index, 1);
        _session.GiveItem(_session.Data.Find("plank")!.Index, 40);
        _session.Teleport(mine.X, mine.Z + 4f);
        foreach (int w in Until(() => _session.Entities.Count > 0 && NVector3.Distance(_session.Predicted.Position, mine) < 8f, "the other one is there", 20))
            yield return w;
        var foundation = _session.Data.PieceOf(_session.Data.Find("wood_foundation"))!;
        foreach (int w in Build("wood_foundation", () => _session.Builds!.Snap(foundation, mine, 0f, 0, _session.Terrain!)))
            yield return w;
        foreach (int w in Until(() => BuiltAt(mine) != null, "its foundation stands", 5))
            yield return w;
        foreach (int w in Build("wood_wall", () => BuiltAt(mine) is { } b ? new Site(b.Id, new Place(0, 0, 0)) : null))
            yield return w;
        foreach (int w in Until(() => WallAt(mine) != null && WallAt(other) != null, "both walls stand", 15))
            yield return w;
        if (_problems.Count > 0)
            yield break;
        uint wall = WallAt(mine)!.Id, ground = BuiltAt(mine)!.Pieces.First(p => p.Shape == PieceShape.Foundation).Id;
        float Worn(uint piece) => _session.Condition is { } c && c.Piece == piece ? c.Worn : 0f;
        IEnumerable<int> Watch(uint piece, float until)
        {
            for (int i = 0; i < 60 && Worn(piece) < until; i++)
            {
                _session.Inspect(piece);
                yield return 30;
            }
        }
        Pitch = -0.1f;
        foreach (int w in Watch(wall, 0.6f))
            yield return w;
        _notes.Add($"wall {Worn(wall):0.00} worn, repairs take {string.Join(", ", _session.Condition?.Cost.Select(c => $"{c.Count} {c.Kind.Id}") ?? [])}");
        Picture = "worn";
        yield return 1;
        Picture = null;
        if (mends)
        {
            int planks = Planks();
            foreach (uint piece in new[] { wall, ground })
            {
                _session.Mend(piece);
                foreach (int w in Until(() => _session.Condition is { } c && c.Piece == piece && c.Worn < 0.1f, "the piece is repaired", 5))
                    yield return w;
                yield return 15;
            }
            _notes.Add($"repaired with {planks - Planks()} planks");
            if (planks - Planks() is < 3 or > 6)
                _problems.Add($"repairs took {planks - Planks()} planks");
        }
        foreach (int w in Until(() => BuiltAt(Place(false)) == null, "the neglected wall is gone", 60))
            yield return w;
        if (WallAt(Place(true)) == null)
            _problems.Add("the repaired wall is gone too");
        _notes.Add("only the repaired wall is left");
        if (mends)
        {
            _session.Inspect(wall);
            yield return 20;
            _notes.Add($"left it {Worn(wall):0.00} worn");
        }
        // Until the next save
        yield return 90;
    }

    private int Planks() => _session.Pack.CountOf(_session.Data.Find("plank")!.Index);

    private IEnumerable<int> Return()
    {
        var at = Place(true);
        _session.Teleport(at.X, at.Z + 4f);
        foreach (int w in Until(() => WallAt(at) != null, "the wall is still there", 8))
            yield return w;
        if (WallAt(at) is not { } wall)
            yield break;
        _session.Inspect(wall.Id);
        foreach (int w in Until(() => _session.Condition?.Piece == wall.Id, "it knows how worn it is", 5))
            yield return w;
        _notes.Add($"found it {_session.Condition?.Worn:0.00} worn");
        if (_session.Condition?.Worn is not > 0.15f)
            _problems.Add("the wall is like new after the restart");
        foreach (int w in Until(() => BuiltAt(at) == null, "it crumbles", 80))
            yield return w;
        _notes.Add("saw it crumble");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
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
        return (Vector2.Zero, 0f, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[wear] {_role} PROBLEM: {p}");
        GD.Print($"[wear] RESULT role={_role} problems={_problems.Count} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
