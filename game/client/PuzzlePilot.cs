using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks puzzles and vaults. "solver" runs into the closed door of a vault, solves the puzzle of every island with only what a player can
/// see, walks in and empties the chest. "guesser" touches things from afar and must see every stone as it is. "late" comes after a restart.
/// </summary>
public sealed class PuzzlePilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [];
    private readonly IEnumerator<int> _work;
    private int _wait = 60, _step;
    private float _yaw;
    private double _clock;
    private bool _done, _walks;
    private MovingFrame _island = null!;
    private IslandShape _shape = null!;

    /// <summary>What E would touch now, and how an island is drawn.</summary>
    private readonly Func<int?> _aimed;
    private readonly Func<ushort, PuzzleView?> _view;

    public PuzzlePilot(ClientSession session, string role, Func<int?> aimed, Func<ushort, PuzzleView?> view)
    {
        (_session, _role, _aimed, _view) = (session, role, aimed, view);
        session.Died += (cause, _) => Problem($"died of {cause}");
        _work = Work().GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch => -0.25f;

    /// <summary>A person can only touch what the game offers them.</summary>
    private IEnumerable<int> Offers(int stone) => Until(() => _aimed() == stone, $"E touches {stone}", 45);

    private void Problem(string what) => _problems.Add(what);
    private double Tick => _session.ServerTick(_clock);
    private bool Open => _session.Frames.Get(_island.Id)?.Open == true;
    private byte[] Stones => _session.PuzzleOn(_island.Id)?.Stones ?? [];

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_clock, Picture) = (clock, null);
        if (!_done && ++_step > 30 * 170)
        {
            Problem("took too long");
            _done = true;
        }
        if (!_done && --_wait <= 0)
        {
            if (_work.MoveNext())
                _wait = _work.Current;
            else
                _done = true;
        }
        return (_walks ? new Vector2(0, 1) : Vector2.Zero, _yaw, Buttons.None);
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 90)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            Problem($"waited in vain until {what} on {_shape.Name}, stones {string.Join("", Stones)}, at {_session.Predicted.Position} on {_session.Predicted.Frame}");
    }

    /// <summary>To a place on the island, looking along a direction.</summary>
    private void GoTo(NVector3 local, float yaw)
    {
        var at = local + _island.PositionAt(Tick);
        _session.Teleport(at.X, at.Z);
        _yaw = yaw;
    }

    private void GoTo(PuzzleStone stone) =>
        GoTo(stone.At + NVector3.Transform(new NVector3(0f, 0f, 1.1f), NQuaternion.CreateFromAxisAngle(NVector3.UnitY, stone.Yaw)), stone.Yaw);

    private void Choose(MovingFrame island) => (_island, _shape) = (island, IslandShape.Of(island.ShapeSeed, island.Radius));

    private IEnumerable<int> Touch(int stone)
    {
        byte[] before = Stones;
        if (Open)
            yield break;
        GoTo(_shape.Stones[stone]);
        yield return 14;
        foreach (int w in Offers(stone))
            yield return w;
        _session.Touch(_island.Id, stone);
        foreach (int w in Until(() => !Stones.SequenceEqual(before), $"stone {stone} changes"))
            yield return w;
        // The last touch opens the door, and that message comes right behind.
        yield return 3;
    }

    private float AlongDoor => NVector3.Dot(_session.Predicted.Position - _shape.Site(SiteKind.Vault).At, NVector3.Transform(NVector3.UnitZ, _shape.Door.Turn));

    /// <summary>Walks at the door from outside, and says how far from the middle of the vault that ends.</summary>
    private IEnumerable<int> WalkIn()
    {
        GoTo(_shape.Site(SiteKind.Vault).At + NVector3.Transform(new NVector3(0f, 0f, 3.6f), _shape.Door.Turn), _shape.VaultYaw);
        yield return 25;
        int corrections = _session.Corrections;
        _walks = true;
        yield return 45;
        _walks = false;
        yield return 15;
        if (_session.Corrections - corrections > 2)
            Problem($"{_session.Corrections - corrections} corrections at the door");
    }

    private RemoteObject? Chest => _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Cache && o.Frame == _island.Id && NVector3.Distance(o.Placed.Position, _shape.VaultChest.At) < 0.01f);

    private IEnumerable<int> Work()
    {
        var islands = _session.Frames.All.Where(f => (f.LeavesAt - Tick) * SimConfig.TickDelta > 240).OrderBy(f => f.Id).Take(5).ToList();
        if (islands.Count == 0)
        {
            Problem("no island stays long enough");
            yield break;
        }
        if (_role != "solver")
        {
            foreach (int w in _role == "late" ? Late() : Guess(islands))
                yield return w;
            yield break;
        }
        foreach (var island in islands)
        {
            Choose(island);
            // Whoever watches has to find the first one as it was.
            if (island == islands[0])
            {
                yield return 90;
                foreach (int w in WalkIn())
                    yield return w;
                if (AlongDoor < 1.9f)
                    Problem($"walked through the closed door, to {AlongDoor:0.0} m");
                Picture = "vault-closed";
            }
            else
            {
                foreach (int w in Visit(island))
                    yield return w;
            }
            foreach (int w in Until(() => Stones.Length > 0, "the puzzle is known"))
                yield return w;
            foreach (int w in _shape.Puzzle == PuzzleKind.Order ? InOrder() : ByTrying())
                yield return w;
            foreach (int w in Until(() => Open, "the vault opens"))
                yield return w;
            if (!Open)
                yield break;
            yield return 40;
            Picture = $"vault-solved-{island.Id}-{_shape.Puzzle}".ToLowerInvariant();
            _notes.Add($"{_shape.Puzzle} on {_shape.Name}");
            _kinds.Add(_shape.Puzzle);
            yield return 60;
            if (_view(island.Id) is not { } view)
                Problem($"{_shape.Name} is not drawn");
            else if (!view.Drawn.SequenceEqual(Stones.Select(s => _shape.Puzzle == PuzzleKind.Wind ? s : (byte)Math.Min(1, (int)s))) || view.DoorDrawn)
                Problem($"{_shape.Name} is drawn as {string.Join("", view.Drawn)} with its door {(view.DoorDrawn ? "shut" : "open")}, but the stones are {string.Join("", Stones)}");
            if (island == islands[0])
            {
                yield return 80;
                Picture = "vault-open";
                yield return 2;
                foreach (int w in WalkIn())
                    yield return w;
                if (AlongDoor > 0.6f)
                    Problem($"could not walk in, only to {AlongDoor:0.0} m");
                foreach (int w in Until(() => Chest is { Full: true }, "the chest in the vault is there"))
                    yield return w;
                if (Chest is { } chest)
                    _session.PickUp(chest.Id);
                foreach (int w in Until(() => Chest is { Full: false }, "the chest is empty"))
                    yield return w;
                _notes.Add("took " + string.Join(", ", _session.Pack.Slots.Where(s => !s.Empty).Select(s => $"{s.Count} {_session.Data.Items[s.Item].Id}")));
            }
        }
        foreach (var missing in Enum.GetValues<PuzzleKind>().Except(_kinds))
            Problem($"no island had a puzzle of the kind {missing}");
        yield return 60;
        Compare();
    }

    private readonly HashSet<PuzzleKind> _kinds = [];

    private IEnumerable<int> InOrder()
    {
        for (int i = 0; i < _shape.Tablets.Count; i++)
        {
            GoTo(_shape.Tablets[i]);
            yield return 14;
            int known = _session.CluesFor(_island.Id)?.Count(c => c != null) ?? 0;
            foreach (int w in Offers(ClientSession.FirstTablet + i))
                yield return w;
            _session.Touch(_island.Id, ClientSession.FirstTablet + i);
            foreach (int w in Until(() => _session.CluesFor(_island.Id)?.Count(c => c != null) > known, "a tablet says something"))
                yield return w;
        }
        Picture = "vault-tablet";
        var clues = _session.CluesFor(_island.Id)!;
        if (clues.Any(c => c == null))
        {
            Problem("the tablets don't tell everything");
            yield break;
        }
        foreach (var rune in clues)
            foreach (int w in Touch(Enumerable.Range(0, _shape.Stones.Count).First(i => _shape.Stones[i].Rune == rune)))
                yield return w;
    }

    /// <summary>Finds out what each stone does, and then looks for the shortest way.</summary>
    private IEnumerable<int> ByTrying()
    {
        int count = _shape.Stones.Count, turns = _shape.Puzzle == PuzzleKind.Glow ? 2 : 4;
        var does = new int[count][];
        for (int i = 0; i < count && !Open; i++)
        {
            byte[] before = Stones;
            foreach (int w in Touch(i))
                yield return w;
            does[i] = [.. Stones.Select((s, k) => (s - before[k] + turns) % turns)];
        }
        if (Open)
            yield break;
        Picture = $"vault-{_shape.Puzzle}".ToLowerInvariant();
        static string Key(byte[] s) => string.Join("", s);
        var from = new Dictionary<string, (byte[]? Before, int Stone)> { [Key(Stones)] = (null, -1) };
        var next = new Queue<byte[]>([Stones]);
        while (next.TryDequeue(out var now))
        {
            if (_shape.Puzzle == PuzzleKind.Glow ? now.All(s => s == 1) : _shape.Trace(now))
            {
                var way = new List<int>();
                for (var (before, stone) = from[Key(now)]; before != null; (before, stone) = from[Key(before!)])
                    way.Insert(0, stone);
                foreach (int stone in way)
                    foreach (int w in Touch(stone))
                        yield return w;
                yield break;
            }
            for (int i = 0; i < count; i++)
            {
                byte[] then = [.. now.Select((s, k) => (byte)((s + does[i][k]) % turns))];
                if (from.TryAdd(Key(then), (now, i)))
                    next.Enqueue(then);
            }
        }
        Problem($"no way to solve {_shape.Name}");
    }

    private IEnumerable<int> Guess(List<MovingFrame> islands)
    {
        Choose(islands[0]);
        GoTo(_shape.Site(SiteKind.Vault).At + NVector3.Transform(new NVector3(2.5f, 0f, 10f), _shape.Door.Turn), _shape.VaultYaw);
        yield return 30;
        byte[] before = Stones;
        for (int i = 0; i < _shape.Stones.Count; i++)
        {
            if (NVector3.Distance(_session.Predicted.Position, _shape.Stones[i].At) > 4.5f)
                _session.Touch(_island.Id, i);
            yield return 7;
        }
        if (!Stones.SequenceEqual(before))
            Problem("touched a stone from afar");
        foreach (int w in Until(() => Open, "someone opens the vault", 30 * 100))
            yield return w;
        // The rest are solved meanwhile. Nobody hears of that from afar.
        if (islands.Skip(1).Any(i => _session.Frames.Get(i.Id)?.Open == true))
            Problem("heard of a vault far away");
        foreach (var island in islands.Skip(1))
        {
            foreach (int w in Visit(island))
                yield return w;
            foreach (int w in Until(() => Open, "it is open", 30 * 130))
                yield return w;
        }
        yield return 60;
        Compare();
    }

    private IEnumerable<int> Visit(MovingFrame island)
    {
        Choose(island);
        GoTo(_shape.Site(SiteKind.Vault).At + NVector3.Transform(new NVector3(2.5f, 0f, 10f), _shape.Door.Turn), _shape.VaultYaw);
        yield return 30;
    }

    private IEnumerable<int> Late()
    {
        foreach (var island in _session.Frames.All.OrderBy(f => f.Id).ToList())
            foreach (int w in Visit(island))
                yield return w;
        Compare();
        foreach (var island in _session.Frames.All.Where(f => f.Open).OrderBy(f => f.Id).Take(1))
        {
            Choose(island);
            foreach (int w in WalkIn())
                yield return w;
            if (AlongDoor > 0.6f)
                Problem($"could not walk in after the restart, only to {AlongDoor:0.0} m");
            foreach (int w in Until(() => Chest is { Full: false }, "the chest is empty"))
                yield return w;
        }
    }

    private void Compare()
    {
        foreach (var f in _session.Frames.All.Where(f => f.Open).OrderBy(f => f.Id))
            GD.Print($"[same] {f.Id} {string.Join("", _session.PuzzleOn(f.Id)?.Stones ?? [])}");
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[puzzle] {_role} PROBLEM: {p}");
        GD.Print($"[puzzle] RESULT role={_role} problems={_problems.Count} in {_step / 30} s; {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
