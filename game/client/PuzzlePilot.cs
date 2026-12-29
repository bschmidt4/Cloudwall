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
/// see, walks in and empties the chest. "guesser" touches things from afar and must see every stone as it is, and stands on a plate where the
/// runes only answer then. "late" comes after a restart. KINDS in the environment says which puzzles there must have been.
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
    private bool _done, _walks, _read;
    private MovingFrame _island = null!;
    private IslandShape _shape = null!;

    /// <summary>What E would touch now, and how an island is drawn.</summary>
    private readonly Func<int?> _aimed;
    private readonly Func<ushort, PuzzleView?> _view;

    public PuzzlePilot(ClientSession session, string role, Func<int?> aimed, Func<ushort, PuzzleView?> view)
    {
        (_session, _role, _aimed, _view) = (session, role, aimed, view);
        session.Died += (cause, _) => Problem($"died of {cause}");
        session.TabletRead += _ => _read = true;
        _work = Work().GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch => _pitch;
    private float _pitch = -0.25f;
    private bool _strikes;
    /// <summary>The voice of the guesser: a file that says how many runes glow and which comes next.</summary>
    private string Voice => System.IO.Path.Combine(OS.GetEnvironment("VOICE") is { Length: > 0 } folder ? folder : System.IO.Path.GetTempPath(), $"voice-{_island.ShapeSeed}");

    /// <summary>A person can only touch what the game offers them.</summary>
    private IEnumerable<int> Offers(int stone) => Until(() => _aimed() == stone, $"E touches {stone}", 45);

    private void Problem(string what) => _problems.Add(what);
    private double Tick => _session.FrameTick(_clock);
    private bool Open => _session.Frames.Get(_island.Id)?.Open == true;
    private byte[] Stones => _session.PuzzleOn(_island.Id)?.Stones ?? [];

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (_clock, Picture) = (clock, null);
        if (!_done && ++_step > 30 * 220)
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
        return (_walks ? new Vector2(0, 1) : Vector2.Zero, _yaw, _strikes ? Buttons.Attack : Buttons.None);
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
            foreach (int w in _shape.Puzzle switch { PuzzleKind.Order => InOrder(), PuzzleKind.Voices => ByVoice(), _ => ByTrying() })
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
            else if (!view.Drawn.SequenceEqual(view.Expected(Stones)) || view.DoorDrawn || !view.AllLit)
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
                foreach (int w in Until(() => Chest is { State: CacheState.Empty or CacheState.Offers }, "the chest is empty", 240))
                    yield return w;
                _notes.Add("out came " + string.Join(", ", _session.Objects.Values.Where(o => o.Kind == ObjectKind.Drop && !o.Items.Empty).Select(o => $"{o.Items.Count} {_session.Data.Items[o.Items.Item].Id}")));
            }
        }
        foreach (var missing in OS.GetEnvironment("KINDS").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(k => Enum.Parse<PuzzleKind>(k, ignoreCase: true)).Except(_kinds))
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
            _read = false;
            foreach (int w in Offers(ClientSession.FirstTablet + i))
                yield return w;
            _session.Touch(_island.Id, ClientSession.FirstTablet + i);
            foreach (int w in Until(() => _read, "a tablet says something"))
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
        var solver = new PuzzleSolver(_shape);
        for (int steps = 0; steps < 60 && !Open; steps++)
        {
            byte[] before = Stones;
            if (solver.Next(before) is not { } step)
            {
                // The last ball may still be on its way.
                if (!solver.Done(before))
                    Problem($"no way to solve {_shape.Name}");
                yield break;
            }
            foreach (int w in _shape.Puzzle switch { PuzzleKind.Balls => Push(step), PuzzleKind.Elements => Bring(step), _ => Touch(step.Stone) })
                yield return w;
            if (!Open)
                solver.Saw(before, step, Stones);
            if (steps == 2)
            {
                GoTo(_shape.Site(SiteKind.Vault).At + NVector3.Transform(new NVector3(4f, 0f, 11f), _shape.Door.Turn), _shape.VaultYaw + 0.3f);
                yield return 25;
                Picture = $"vault-{_shape.Puzzle}".ToLowerInvariant();
                yield return 2;
            }
        }
    }

    private IEnumerable<int> Push(PuzzleStep step)
    {
        if (step.Stone == _shape.StateCount)
        {
            foreach (int w in Touch(step.Stone))
                yield return w;
            yield return 35;
            yield break;
        }
        byte[] before = Stones;
        var (x, z) = IslandShape.Way(step.Way);
        var way = NVector3.Transform(new NVector3(x, 0f, z), _shape.Door.Turn);
        GoTo(_shape.PlaceOf(step.Stone, before) - way * 1.5f, MathF.Atan2(-way.X, -way.Z));
        yield return 14;
        foreach (int w in Offers(step.Stone))
            yield return w;
        _session.Touch(_island.Id, step.Stone);
        foreach (int w in Until(() => !Stones.SequenceEqual(before), $"ball {step.Stone} rolls"))
            yield return w;
        yield return 10;
        Picture = "vault-ball-rolls";
        yield return 1;
        foreach (int w in Until(() => _session.PuzzleOn(_island.Id)!.Moves.All(m => Tick > m.Still + 12), "it lies still", 150))
            yield return w;
    }

    private bool _shot;

    private IEnumerable<int> Bring(PuzzleStep step)
    {
        byte[] before = Stones;
        // Fire from a staff does the same as fire from the bowl. Once is enough to see that.
        if (step.With == Element.Fire && !_shot)
        {
            _shot = true;
            var staff = _session.Data.Find("staff_fire")!;
            _session.GiveItem(staff.Index, 1);
            foreach (int w in Until(() => _session.Pack.Slots.Any(s => !s.Empty && s.Item == staff.Index), "a staff is there"))
                yield return w;
            _session.Hold(Enumerable.Range(0, _session.Pack.Slots.Count).First(i => !_session.Pack.Slots[i].Empty && _session.Pack.Slots[i].Item == staff.Index));
            var stone = _shape.Stones[step.Stone];
            NVector3 feet = stone.At + NVector3.Transform(new NVector3(0f, 0f, 4f), NQuaternion.CreateFromAxisAngle(NVector3.UnitY, stone.Yaw)), at = stone.At + new NVector3(0f, IslandShape.BowlSize.Y * 0.7f, 0f);
            GoTo(feet, stone.Yaw);
            yield return 45;
            for (int i = 0; i < 6; i++)
            {
                var to = at - ArrowFlight.Shoulder(_session.Predicted.Position, _yaw);
                (_yaw, _pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Asin(to.Y / to.Length()));
            }
            yield return 5;
            Picture = "vault-staff";
            _strikes = true;
            yield return 2;
            _strikes = false;
            foreach (int w in Until(() => !Stones.SequenceEqual(before), "a bolt changes the bowl"))
                yield return w;
            _pitch = -0.25f;
            yield return 30;
            yield break;
        }
        int source = Enumerable.Range(0, _shape.Stones.Count).First(i => _shape.Gives(i) == step.With);
        GoTo(_shape.Stones[source]);
        yield return 14;
        foreach (int w in Offers(source))
            yield return w;
        _session.Touch(_island.Id, source);
        foreach (int w in Until(() => _session.Carries.What == step.With, $"they carry {step.With}"))
            yield return w;
        foreach (int w in Touch(step.Stone))
            yield return w;
        if (_session.Carries.What != Element.None)
            Problem("still carries what was put into a bowl");
    }

    /// <summary>Does what the other one says, who stands on the plate.</summary>
    private IEnumerable<int> ByVoice()
    {
        for (int i = 0; i < IslandShape.VoicesLength; i++)
        {
            string says = "";
            bool Hears()
            {
                try { says = System.IO.File.ReadAllText(Voice); }
                catch (System.IO.IOException) { }
                return says.StartsWith($"{i} ") && Enum.TryParse<Rune>(says[2..], out _);
            }
            // The other one may still be watching elsewhere.
            foreach (int w in Until(Hears, $"someone says rune {i}", i == 0 ? 30 * 40 : 90))
                yield return w;
            if (!Hears())
                yield break;
            if (_session.Heeds.Says != Whisper.Nothing)
                Problem("heard from a plate they don't stand on");
            foreach (int w in Touch(Enumerable.Range(0, _shape.Stones.Count).First(k => _shape.Stones[k].Rune == Enum.Parse<Rune>(says[2..]))))
                yield return w;
            if (i == 2)
                Picture = "vault-voices";
        }
    }

    private IEnumerable<int> StandOnPlate()
    {
        GoTo(_shape.Plates[0].At, _shape.Plates[0].Yaw);
        foreach (int w in Until(() => _session.Heeds.Says == Whisper.Rune && _session.Heeds.Island == _island.Id, "the plate says something"))
            yield return w;
        Picture = "vault-plate";
        // Which rune comes next is told a little after the last one lights up, or much later if that message got lost on the way. No rune comes twice.
        var told = new Dictionary<int, Rune>();
        for (int i = 0; i < 30 * 60 && !Open; i++)
        {
            int lit = Stones.Take(_shape.Stones.Count).Count(s => s != 0);
            if (_session.Heeds.Says == Whisper.Rune && !told.Any(t => t.Key != lit && t.Value == _session.Heeds.Rune))
                try { System.IO.File.WriteAllText(Voice, $"{lit} {told[lit] = _session.Heeds.Rune}"); }
                catch (System.IO.IOException) { }
            yield return 1;
        }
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
        if (_shape.Puzzle == PuzzleKind.Voices)
            foreach (int w in StandOnPlate())
                yield return w;
        foreach (int w in Until(() => Open, "someone opens the vault", 30 * 100))
            yield return w;
        // The rest are solved meanwhile. Nobody hears of that from afar.
        if (islands.Skip(1).Any(i => _session.Frames.Get(i.Id)?.Open == true))
            Problem("heard of a vault far away");
        foreach (var island in islands.Skip(1))
        {
            foreach (int w in Visit(island))
                yield return w;
            if (_shape.Puzzle == PuzzleKind.Voices)
                foreach (int w in StandOnPlate())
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
