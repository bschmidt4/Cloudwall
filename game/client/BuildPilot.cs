using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks building. "builder" digs a cellar and builds a two-story house over it together with "helper", then walks through
/// all of it. "guest" looks at it once the server was killed and restarted, and must not be able to change anything.
/// </summary>
public sealed class BuildPilot : IPilot
{
    private const int StageLimit = 1500;

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _stages = [];
    private readonly List<BuildProblem> _refused = [];
    private readonly Queue<(string Item, Place At)> _plan = new();
    private readonly IEnumerator<int> _script;
    private (string Item, Place At) _now;
    private NVector3 _spot;
    private int _step, _since, _wait, _tries, _before;
    private bool _done, _asked, _walking, _slipped;
    private float _yaw;
    private Vector2 _move;

    public BuildPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.BuildRefused += _refused.Add;
        _script = (role == "guest" ? Look() : Work()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    /// <summary>How far up the camera looks, or null to leave it.</summary>
    public float? Pitch { get; private set; }
    /// <summary>Whether to click on what the player looks at.</summary>
    public bool Click { get; private set; }

    private NVector3 Me => _session.Predicted.Position;
    private Building? House => _session.Builds!.Buildings.Values.MaxBy(b => b.Pieces.Count);
    private bool Stands(string item, Place at) => House?.Pieces.Any(p => p.Kind.Item.Id == item && p.At == at) == true;
    private void GoTo(NVector3 at) => _session.Teleport(at.X, at.Z);

    /// <summary>A flat and open place far enough from the start points, the same for everyone.</summary>
    internal static NVector3 FindSpot(ClientSession session)
    {
        var ground = new TerrainMap(session.Terrain!.Land);
        var start = ground.Land.Starts[0];
        int clear = session.Data.Building.StartClear + 25;
        for (int ring = clear; ring < 500; ring += 8)
            for (int i = 0; i < 24; i++)
            {
                int x = (int)(start.X + ring * MathF.Cos(i * MathF.Tau / 24f)), z = (int)(start.Z + ring * MathF.Sin(i * MathF.Tau / 24f));
                if (ground.Land.Starts.Any(s => new Vector2(s.X - x, s.Z - z).Length() < clear))
                    continue;
                float low = float.MaxValue, high = float.MinValue;
                for (int dx = -6; dx <= 7; dx++)
                    for (int dz = -6; dz <= 13; dz++)
                    {
                        float height = ground.HeightAt(x + dx, z + dz);
                        bool bad = !float.IsFinite(height) || ground.Land.HasWater(x + dx, z + dz) || ground.Flora.Covers(x + dx, z + dz);
                        (low, high) = bad ? (0f, 1000f) : (MathF.Min(low, height), MathF.Max(high, height));
                    }
                // Foundations reach down far, but nothing may stick out above them.
                if (ground.HeightAt(x, z) is var middle && high < middle + 0.1f && low > middle - 2f)
                    return new NVector3(x, middle, z);
            }
        throw new InvalidOperationException("There is no room for a house.");
    }

    private void Next(string done)
    {
        _stages.Add($"{done} {(_step - _since) / 30f:0.0}s");
        _since = _step;
    }

    private void Check(bool good, string problem)
    {
        if (!good)
            _problems.Add(problem);
    }

    /// <summary>Waits for something, for a while. Each number is how many steps to wait before going on.</summary>
    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 300)
    {
        int left = limit;
        while (!done() && left-- > 0)
            yield return 1;
        Check(left > 0, $"waited in vain until {what} (holding {_session.Shoulder}, {_session.Predicted.Burden}, at {_session.Predicted.Position}, ping {_session.RoundTripMs} ms, {_tries} tries)");
    }

    private IEnumerable<int> Work()
    {
        bool leads = _role == "builder";
        GoTo(_spot + new NVector3(leads ? -5 : -7, 0, -4));
        yield return 30;
        foreach (int w in Until(() => _session.Entities.Count > 0, "someone else is there"))
            yield return w;
        // Getting to know each other
        yield return leads ? 30 : 60;
        if (_session.Entities.Keys.FirstOrDefault() is var other)
            _session.Greet(other);
        foreach (int w in Until(() => _session.People.Count == 1, "they have met"))
            yield return w;
        if (leads)
        {
            _session.Allow("helper", true);
            foreach (int w in Until(() => _session.People is [{ Allowed: true }], "the helper is allowed"))
                yield return w;
            GoTo(_spot + new NVector3(-3, 0, 0));
            Give("hatch");
            foreach (int w in Until(() => _session.Brought >= 0, "it has a hatch"))
                yield return w;
            _session.Hold(Math.Max(0, _session.Brought));
            _session.PlaceHatch(_spot);
        }
        foreach (int w in Until(() => _session.Terrain!.Cellars.Count(c => !c.Natural) == 1 && _session.Brought < 0, "there is a cellar", 600))
            yield return w;
        Next("dug a cellar");

        var cellar = _session.Terrain!.Cellars.Where(c => !c.Natural).First();
        var origin = new NVector3(cellar.X - 0.5f, 0, cellar.Z - 0.5f);
        var all = SampleHouse.Pieces().ToList();
        if (leads)
        {
            // The first one shows whether the house lines up with the cellar.
            foreach (int w in Place(all[0], origin, () => _session.Builds!.Snap(_session.Data.PieceOf(_session.Data.Find(all[0].Item))!,
                new NVector3(origin.X - 1.5f, cellar.Height, origin.Z + 7.5f), 0.4f, 0, _session.Terrain!)))
                yield return w;
        }
        foreach (int w in Until(() => House != null, "the first piece is there", 600))
            yield return w;
        Check(MathF.Abs(House!.Origin.X - origin.X) + MathF.Abs(House.Origin.Z - origin.Z) + MathF.Abs(House.Yaw) < 0.001f, "the house does not line up with the cellar");
        for (int i = 1; i < all.Count; i++)
        {
            if (i % 2 == (leads ? 0 : 1))
                continue;
            var piece = all[i];
            foreach (int w in Place(piece, origin, () => House is { } house && house.Fits(_session.Data.PieceOf(_session.Data.Find(piece.Item))!, piece.At) == BuildProblem.None
                ? new Site(house.Id, piece.At) : null))
                yield return w;
            if (leads && i is 26 or 70)
                foreach (int w in Photo(i == 26 ? "halfway" : "nearly", new NVector3(-9, 0, -9), 0.05f))
                    yield return w;
        }
        foreach (int w in Until(() => all.TrueForAll(p => Stands(p.Item, p.At)), "the house is finished", 900))
            yield return w;
        Next($"built {all.Count} pieces");
        Check(House!.Pieces.All(p => p.Strength > 0), "something hangs in the air");
        if (!leads)
        {
            foreach (int w in Until(() => House.Pieces.Any(p => p.Open), "the door is opened", 900))
                yield return w;
            yield return 700;
            yield break;
        }
        foreach (int w in Photo("house", new NVector3(-9, 0, -11), 0.12f))
            yield return w;
        foreach (int w in Walk(origin, cellar))
            yield return w;
    }

    private void Give(string item) => _session.GiveItem(_session.Data.Find(item)!.Index, 1);

    private IEnumerable<int> Place((string Item, Place At) piece, NVector3 origin, Func<Site?> where)
    {
        _now = piece;
        var kind = _session.Data.PieceOf(_session.Data.Find(piece.Item))!;
        // Whatever holds it up may be the other one's to build.
        foreach (int w in Until(() => where() != null, $"{piece} has support", 600))
            yield return w;
        if (where() is not { } site)
            yield break;
        // Not where it goes, but close by.
        _session.Builds!.TryOpen(site, out var house);
        var middle = house!.MiddleOf(kind.Shape, site.At);
        var aside = new NVector3(origin.X + 1.5f - middle.X, 0, origin.Z + 1.6f - middle.Z);
        aside = aside.Length() > 0.5f ? NVector3.Normalize(aside) * (piece.At.Level == 0 ? -2.6f : 2.2f) : new NVector3(2.2f, 0, 0);
        for (_tries = 0; _tries < 4 && !Stands(piece.Item, piece.At); _tries++)
        {
            // Over the stairs there is no ground to stand on, and the server would not take them there.
            for (int i = 0; i < 3 && !float.IsFinite(_session.Terrain!.HeightAt(middle.X + aside.X, middle.Z + aside.Z)); i++)
                aside = new NVector3(aside.Z, 0, -aside.X);
            GoTo(middle + aside);
            if (_session.Brought < 0)
                Give(piece.Item);
            foreach (int w in Until(() => _session.Brought >= 0, $"it has {piece.Item}"))
                yield return w;
            yield return 3;
            _session.PlaceBrought(site);
            for (int i = 0; i < 24 && _session.Brought >= 0; i++)
                yield return 1;
            aside = new NVector3(aside.Z, 0, -aside.X);
        }
        foreach (int w in Until(() => Stands(piece.Item, piece.At), $"{piece} stands. It was refused for {string.Join(", ", _refused.TakeLast(4))}", 30))
            yield return w;
    }

    private IEnumerable<int> Photo(string name, NVector3 from, float pitch)
    {
        // Pictures are only for looking at it by hand.
        if (DisplayServer.GetName() == "headless")
            yield break;
        GoTo(_spot + from);
        yield return 10;
        (_yaw, Pitch) = (MathF.Atan2(from.X - 1.5f, from.Z - 3f), pitch);
        yield return 35;
        Picture = name;
        yield return 1;
        Picture = null;
        yield return 1;
    }

    /// <summary>Walks to a place in the house, going by its grid.</summary>
    private IEnumerable<int> WalkTo(NVector3 origin, float x, float z)
    {
        var to = origin + new NVector3(x, 0, z);
        for (int left = 240; left > 0; left--)
        {
            NVector3 way = (to - Me) with { Y = 0 };
            if (way.Length() < 0.35f)
            {
                _move = Vector2.Zero;
                yield break;
            }
            _yaw = MathF.Atan2(-way.X, -way.Z);
            _move = new Vector2(0, 1);
            yield return 1;
        }
        _move = Vector2.Zero;
        _problems.Add($"could not walk to {x}, {z}: stopped at {Me - origin}");
    }

    private IEnumerable<int> Walk(NVector3 origin, Cellar cellar)
    {
        GoTo(origin + new NVector3(1.5f, 0, -6f));
        yield return 45;
        (_before, _walking) = (_session.Corrections, true);
        float floor = House!.Origin.Y;
        var door = House.Pieces.Single(p => p.Shape == PieceShape.Door);
        // Closed doors keep people out.
        for (int i = 0; i < 60; i++)
        {
            (_yaw, _move) = (MathF.PI, new Vector2(0, 1));
            yield return 1;
        }
        _move = Vector2.Zero;
        Check(Me.Z < origin.Z - 3f, $"walked through a closed door to {Me - origin}");
        // The last steps are still on their way, and would lead through the door.
        yield return 20;
        _session.UsePiece(door.Id);
        foreach (int w in Until(() => door.Open, "the door is open", 60))
            yield return w;
        foreach (int w in WalkTo(origin, 1.5f, -1.5f))
            yield return w;
        Check(MathF.Abs(Me.Y - floor) < 0.05f, $"not on the floor but {Me.Y - floor:0.00} m above it");
        // Down into the cellar and back up
        foreach (int w in WalkTo(origin, 1.5f, 7f))
            yield return w;
        Check(MathF.Abs(Me.Y - (cellar.Height - Cellar.FloorDepth)) < 0.05f, $"not in the cellar but {Me.Y - cellar.Height:0.00} m from the ground");
        foreach (int w in WalkTo(origin, 1.5f, -1.5f))
            yield return w;
        foreach (int w in WalkTo(origin, 4.5f, -1.5f).Concat(WalkTo(origin, 4.5f, 1.5f)).Concat(WalkTo(origin, 4.5f, 7f)))
            yield return w;
        Check(MathF.Abs(Me.Y - floor - PieceForm.Grid) < 0.05f, $"not on the upper floor but {Me.Y - floor:0.00} m up");
        foreach (int w in Photo2("upstairs"))
            yield return w;
        // Across several floors to the chest
        foreach (int w in WalkTo(origin, -1f, 7f))
            yield return w;
        _walking = false;
        Next("walked through the house");
        _session.GiveItem(_session.Data.Find("stone")!.Index, 5);
        foreach (int w in Until(() => _session.Pack.CountOf(_session.Data.Find("stone")!.Index) == 5, "it has stones"))
            yield return w;
        var chest = House.Pieces.Single(p => p.Shape == PieceShape.Chest);
        _session.UsePiece(chest.Id);
        foreach (int w in Until(() => _session.Chest != null, "the chest is open", 60))
            yield return w;
        _session.MoveInChest(false, 0, true, 2, 5);
        foreach (int w in Until(() => _session.Chest?.Slots[2].Count == 5, "the stones are in the chest", 60))
            yield return w;
        foreach (int w in Photo2("chest"))
            yield return w;
        _session.CloseChest();
        // One wall too many, built and taken down by looking at it
        foreach (int w in ByEye(origin))
            yield return w;
        Next("used a chest and the mouse");
        // Until the next save
        yield return 90;
    }

    private string Tell(in MoveState s) => $"{s.Position - House!.Origin} speed {s.Velocity} {s.Flags} air {s.AirTicks} wait {s.JumpWait} stamina {s.Stamina}";

    private IEnumerable<int> Photo2(string name)
    {
        Pitch = -0.2f;
        yield return DisplayServer.GetName() == "headless" ? 1 : 25;
        Picture = name;
        yield return 1;
        Picture = null;
    }

    /// <summary>Uses the camera and the mouse, as a player would.</summary>
    private IEnumerable<int> ByEye(NVector3 origin)
    {
        foreach (int w in WalkTo(origin, -1.5f, 4.5f))
            yield return w;
        int before = House!.Pieces.Count;
        Give("wood_doorway");
        // At the edge of the floor in front
        (_yaw, Pitch) = (0f, -0.55f);
        foreach (int w in Until(() => _session.Brought >= 0, "it has a doorway"))
            yield return w;
        _session.Hold(Math.Max(0, _session.Brought));
        yield return 45;
        Picture = "ghost";
        Click = true;
        yield return 1;
        (Picture, Click) = (null, false);
        foreach (int w in Until(() => House.Pieces.Count == before + 1, "the doorway is built with the mouse", 60))
            yield return w;
        if (House.Pieces.Count != before + 1)
            yield break;
        var built = House.Pieces.MaxBy(p => p.Id)!;
        Check(built is { Shape: PieceShape.Doorway, At.Level: 1 }, $"the doorway went to {built.At}");
        Give("stone_hammer");
        int Hammer() => Enumerable.Range(0, Pack.HandSlots).FirstOrDefault(i => _session.Pack.KindIn(i)?.Tool == ToolKind.Hammer, -1);
        foreach (int w in Until(() => Hammer() >= 0, "it has a hammer"))
            yield return w;
        _session.Hold(Math.Max(0, Hammer()));
        yield return 5;
        _session.TakeDown(built.Id);
        foreach (int w in Until(() => House.Pieces.Count == before && _session.Brought >= 0, "it is taken down again", 60))
            yield return w;
        _session.DropItem(Math.Max(0, _session.Brought), 1);
    }

    private IEnumerable<int> Look()
    {
        GoTo(_spot + new NVector3(-6, 0, -5));
        foreach (int w in Until(() => House?.Pieces.Count > 50, "the house is there", 200))
            yield return w;
        yield return 60;
        // A stranger can't change or open anything.
        Give("wood_foundation");
        yield return 20;
        _refused.Clear();
        _session.PlaceBrought(_session.Builds!.Snap(_session.Data.PieceOf(_session.Data.Find("wood_foundation"))!, Me + new NVector3(0, 0, -3), 0f, 0, _session.Terrain!)!.Value);
        yield return 20;
        Check(_refused is [BuildProblem.Claimed], $"a stranger building was answered with {string.Join(", ", _refused)}");
        _session.DropItem(Math.Max(0, _session.Brought), 1);
        GoTo(_spot + new NVector3(1, 0, -5));
        yield return 20;
        _refused.Clear();
        _session.UsePiece(House!.Pieces.Single(p => p.Shape == PieceShape.Door).Id);
        yield return 20;
        Check(_refused is [BuildProblem.Private], $"a stranger at the door was answered with {string.Join(", ", _refused)}");
        Next("could not change anything");
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        // While walking through the house, every one of these is a place where the client and the server disagree.
        // Except for one lost packet, which costs a tick of walking.
        if (_walking && _session.Corrections != _before && _session.VisualOffset.Length() < 0.16f && !_slipped)
            (_slipped, _before) = (true, _session.Corrections);
        if (_walking && _session.Corrections != _before)
        {
            _problems.Add($"was corrected by {_session.VisualOffset.Length():0.000} m at {Me - House!.Origin}, moving {_move}: {Tell(_session.LastCorrection.Mine)} but really {Tell(_session.LastCorrection.Theirs)}");
            _before = _session.Corrections;
        }
        if (_step == 20)
            _spot = FindSpot(_session);
        if (_step < 30 || _done)
            return (Vector2.Zero, _yaw, Buttons.None);
        if (_wait > 0)
            _wait--;
        if (_wait == 0 && !_done)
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
        if (_step - _since > StageLimit && !_asked)
        {
            _asked = _done = true;
            _problems.Add($"stuck at {_now} after {string.Join("; ", _stages)}");
        }
        return (_move, _yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        ulong print = 14695981039346656037;
        void Add(uint v) => print = (print ^ v) * 1099511628211;
        foreach (var b in _session.Builds!.Buildings.Values.OrderBy(b => b.Id))
        {
            foreach (float f in new[] { b.Origin.X, b.Origin.Y, b.Origin.Z, b.Yaw })
                Add(BitConverter.SingleToUInt32Bits(f));
            foreach (var p in b.Pieces.OrderBy(p => p.Id))
                foreach (int v in new[] { (int)p.Id, p.Kind.Index, p.At.X, p.At.Level, p.At.Z, p.At.Turn, p.Open ? 1 : 0, p.Shallow ? 1 : 0, p.Strength })
                    Add((uint)v);
        }
        foreach (string p in _problems)
            GD.Print($"[build] {_role} PROBLEM: {p}");
        GD.Print($"[build] RESULT role={_role} problems={_problems.Count} world={print:x16} pieces={_session.Builds.Count} cellars={_session.Terrain!.Cellars.Count(c => !c.Natural)} " +
                 $"corrections={_session.Corrections} refused={_refused.Count} {string.Join("; ", _stages)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
