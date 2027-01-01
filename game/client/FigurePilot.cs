using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks found parts of ships. "figurer" hangs one figurehead after another onto its bow, wakes each at the helm and takes it down again, and puts on
/// a wheel and a sail. "figured" must see and hear all of that from a ship ahead of it. "wrecker" takes what is still good off a wreck on an island.
/// </summary>
public sealed class FigurePilot : IPilot
{
    private static readonly ShipDeed[] Deeds = [ShipDeed.Cloak, ShipDeed.Ward, ShipDeed.Mend, ShipDeed.Breath, ShipDeed.Thunder, ShipDeed.Shout, ShipDeed.Leap, ShipDeed.Lunge];
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly FigureField _field;
    private readonly Func<string> _prompt;
    private readonly List<string> _problems = [], _notes = [];
    private readonly List<FigureInfo> _heard = [];
    private readonly List<BuildProblem> _refused = [];
    private readonly IEnumerator<int> _work;
    private int _wait = 60, _step;
    private float _yaw;
    private NVector3? _view;
    private double _clock;
    private bool _done;

    public FigurePilot(ClientSession session, string role, FigureField field, Func<string> prompt)
    {
        (_session, _role, _field, _prompt) = (session, role, field, prompt);
        session.FigureWoke += _heard.Add;
        session.BuildRefused += _refused.Add;
        _work = (role switch { "figurer" => Sail(), "figured" => Watch(), _ => Salvage() }).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = 0f;

    private double Tick => _session.FrameTick(_clock);
    private ShipFrame? Mine => _session.Frames.Ships.FirstOrDefault(s => s.Id == _session.Predicted.Frame);
    private static Building HullOf(ShipFrame ship) => ship.Hull!.Buildings.Values.First();

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 150)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add($"waited in vain until {what}{(_refused.Count > 0 ? $", was refused: {string.Join(" ", _refused)}" : "")}");
        _refused.Clear();
    }

    /// <summary>Onto the ship, to a place along its own axes.</summary>
    private IEnumerable<int> To(ShipFrame ship, float x, float z)
    {
        for (int tries = 0; tries < 8; tries++)
        {
            var goal = ship.PlacedAt(Tick, _session.Frames).ToWorld(new NVector3(x, 0f, z));
            _session.Teleport(goal.X, goal.Z);
            yield return 25;
            if (_session.Predicted.Frame == ship.Id && (_session.Predicted.Position with { Y = 0f } - new NVector3(x, 0f, z)).Length() < 1.5f)
                yield break;
        }
        _problems.Add($"it can't get to {x} {z} on its ship, but is on {_session.Predicted.Frame} at {_session.Predicted.Position}");
    }

    private ItemStack Rolled(string item, ShipDeed deed, int seed)
    {
        var kind = _session.Data.Find(item)!;
        var dice = new Dice((uint)seed);
        while (true)
            if (Find.Roll(kind, FindGrade.Relic, Craftwork.Any(true, ref dice), ref dice) is var find && (ShipDeed)find.Deed == deed)
                return new ItemStack(kind.Index, 1, Find: find);
    }

    private IEnumerable<int> Take(string id)
    {
        ushort item = _session.Data.Find(id)!.Index;
        foreach (int w in Until(() => _session.Pack.Slots.Take(Pack.HandSlots).Any(s => s.Item == item), $"it has {id}"))
            yield return w;
        _session.Hold(_session.Pack.Slots.ToList().FindIndex(s => s.Item == item));
        foreach (int w in Until(() => _session.Pack.Slots[_session.Hand].Item == item, $"it holds {id}"))
            yield return w;
        yield return 8;
    }

    private IEnumerable<int> Sail()
    {
        foreach (int w in Until(() => _session.Frames.Ships.Count() >= 2, "it sees both ships", 600))
            yield return w;
        // Its own is the one with a bow.
        foreach (int w in Until(() => _session.Frames.Ships.Any(s => s.Hull?.Buildings.Count > 0 && HullOf(s).Pieces.Any(p => Prow.Is(p.Shape))), "it sees its ship"))
            yield return w;
        if (_session.Frames.Ships.FirstOrDefault(s => s.Hull?.Buildings.Count > 0 && HullOf(s).Pieces.Any(p => Prow.Is(p.Shape))) is not { } ship)
            yield break;
        var hull = HullOf(ship);
        Piece? On(PieceShape shape) => hull.Pieces.FirstOrDefault(p => p.Shape == shape);
        foreach (int w in To(ship, 0f, 3.2f))
            yield return w;
        _session.GiveItem(_session.Data.Find("stone_hammer")!.Index, 1);
        foreach (int w in Take("stone_hammer"))
            yield return w;
        foreach (int w in Until(() => _session.Entities.Values.Any(e => e.Sample(double.MaxValue).Frame is var on && on != 0 && on != ship.Id), "the other one is aboard", 900))
            yield return w;

        // --- A wheel and a sail out of the pack
        foreach (var (old, id) in new[] { (PieceShape.Helm, "found_helm"), (PieceShape.MastSail, "found_sail") })
        {
            // Where the plain one was, or on a mast that has none
            var place = new Place(-1, 0, 2);
            if (On(old) is { } plain)
            {
                place = plain.At;
                foreach (int w in Take("stone_hammer"))
                    yield return w;
                _session.TakeDown(plain.Id);
                foreach (int w in Until(() => On(old) == null && _session.Brought >= 0, $"the plain {old} is down"))
                    yield return w;
                _session.DropItem(Math.Max(0, _session.Brought), 1);
                foreach (int w in Until(() => _session.Brought < 0, "that lies there"))
                    yield return w;
            }
            var part = Rolled(id, ShipDeed.None, 5);
            _session.GiveItem(part.Item, 1, find: part.Find);
            foreach (int w in Take(id))
                yield return w;
            _session.Place(new Site(hull.Id, place), fromHand: true);
            foreach (int w in Until(() => On(old)?.Stack == part, $"{id} is on the ship"))
                yield return w;
        }

        foreach (var deed in Deeds)
        {
            var figure = Rolled("found_figurehead", deed, 3 + (int)deed);
            var bow = hull.Pieces.First(p => Prow.Is(p.Shape));
            foreach (int w in To(ship, 0f, -1.2f))
                yield return w;
            _session.GiveItem(figure.Item, 1, find: figure.Find);
            foreach (int w in Until(() => _session.OnShoulder == figure, $"it carries what does {deed}"))
                yield return w;
            _session.Place(new Site(hull.Id, bow.At with { Turn = Prow.Wide(bow.Shape) - 1 }));
            foreach (int w in Until(() => On(PieceShape.Figurehead)?.Stack == figure, $"what does {deed} hangs on the bow"))
                yield return w;
            foreach (int w in To(ship, 0f, 3.2f))
                yield return w;
            _view = null;
            _yaw = ship.PlacedAt(Tick, _session.Frames).FacingOut(0f);
            _session.UsePiece(On(PieceShape.Helm)?.Id ?? 0);
            foreach (int w in Until(() => _session.Predicted.Burden == Burden.Helm, "it steers"))
                yield return w;
            yield return 3;
            if (!_prompt().Contains("Click: wake"))
                _problems.Add($"the prompt for {deed} was '{_prompt()}'");
            (int before, int seen) = (_heard.Count, _field.Seen);
            var from = ship.PlacedAt(Tick, _session.Frames).Middle;
            if (!_field.Click())
                _problems.Add("a click does nothing");
            foreach (int w in Until(() => _heard.Count > before, $"{deed} happens"))
                yield return w;
            if (_heard.Count == before || _heard[^1] is not { Seconds: > 0f } || _heard[^1].Deed != deed || _field.Seen != seen + 1)
                _problems.Add($"{deed} was heard as {(_heard.Count == before ? "nothing" : _heard[^1])}, seen {_field.Seen - seen} times");
            yield return 24;
            Picture = $"figure-{deed}-helm".ToLowerInvariant();
            yield return 36;
            if (!_prompt().Contains(" rests for "))
                _problems.Add($"after {deed} the prompt was '{_prompt()}'");
            _notes.Add($"{deed} moved it {NVector3.Distance(from, ship.PlacedAt(Tick, _session.Frames).Middle):0} m");
            if (deed == ShipDeed.Lunge)
                break;
            foreach (int w in Until(() => _heard.Count == 0 || ship.PlacedAt(Tick, _session.Frames).Speed.Length() < 0.3f, "it hangs still again", 300))
                yield return w;
            _session.PutDown();
            foreach (int w in Until(() => _session.Predicted.Burden == Burden.None, "it let go"))
                yield return w;
            foreach (int w in To(ship, 0f, -1.2f))
                yield return w;
            foreach (int w in Take("stone_hammer"))
                yield return w;
            _session.TakeDown(On(PieceShape.Figurehead)?.Id ?? 0);
            foreach (int w in Until(() => _session.OnShoulder == figure, $"it took {deed} down again"))
                yield return w;
            if (deed == ShipDeed.Cloak)
            {
                Picture = "figure-carried";
                yield return 5;
            }
            _session.PutDown();
            foreach (int w in Until(() => _session.OnShoulder.Item == 0, "that lies there"))
                yield return w;
        }
        yield return 30;
    }

    private IEnumerable<int> Watch()
    {
        foreach (int w in Until(() => _session.Frames.Ships.Count() >= 2 && _session.Frames.Ships.All(s => s.Hull?.Buildings.Count > 0), "it sees both ships", 600))
            yield return w;
        var own = _session.Frames.Ships.FirstOrDefault(s => s.Hull?.Buildings.Count > 0 && !HullOf(s).Pieces.Any(p => Prow.Is(p.Shape)));
        var other = _session.Frames.Ships.FirstOrDefault(s => s != own);
        if (own == null || other == null)
        {
            _problems.Add("the ships are missing");
            yield break;
        }
        foreach (int w in To(own, 1.4f, -1f))
            yield return w;
        foreach (var deed in Deeds)
        {
            int seen = _field.Seen;
            // A little beside it, or its own head is in the way.
            NVector3 To() => other.PlacedAt(Tick, _session.Frames).Middle is var at && at - _session.Here is var way ? at + NVector3.Normalize(new NVector3(way.Z, 0f, -way.X)) * way.Length() * 0.3f : default;
            for (int i = 0; i < 900 && !_heard.Exists(h => h.Deed == deed && h.Seconds > 0f); i++)
            {
                _view = To();
                yield return 1;
            }
            if (!_heard.Exists(h => h.Deed == deed))
            {
                _problems.Add($"it never heard of {deed}");
                yield break;
            }
            for (int i = 0; i < 66; i++)
            {
                _view = To();
                Picture = i is 12 or 40 && _session.Predicted.Frame == own.Id ? $"figure-{deed}-{i}".ToLowerInvariant() : null;
                yield return 1;
            }
            if (_field.Seen == 0)
                _problems.Add($"it did not see {deed}");
        }
        _notes.Add($"saw {_field.Seen}");
        if (_field.Seen < Deeds.Length)
            _problems.Add($"it only saw {_field.Seen}");
    }

    private IEnumerable<int> Salvage()
    {
        _session.SetGod(true);
        yield return 20;
        var isles = new List<MovingFrame>();
        foreach (int w in Until(() => (isles = [.. _session.Frames.All.Where(f => f.FallsAt == 0).OrderBy(f => f.Id)]).Count > 0, "there are islands", 900))
            yield return w;
        Piece? good = null;
        ShipFrame? wreck = null;
        foreach (var isle in isles)
        {
            var at = isle.PositionAt(Tick);
            _session.Teleport(at.X, at.Z);
            yield return 60;
            wreck = _session.Frames.Ships.FirstOrDefault(s => s.Hull?.Buildings.Count > 0 && HullOf(s).Pieces.Any(p => p.Kind.Find.Made));
            if (wreck != null)
                break;
        }
        if (wreck == null)
        {
            _problems.Add($"none of {isles.Count} islands has a wreck");
            yield break;
        }
        good = HullOf(wreck).Pieces.First(p => p.Kind.Find.Made);
        var middle = HullOf(wreck).MiddleOf(good);
        // From a few steps away first
        foreach (var (name, x, z) in new[] { ("wreck-far", -9f, -13f), ("wreck-near", 8f, -9f) })
        {
            var stand = wreck.PlacedAt(Tick, _session.Frames).ToWorld(new NVector3(x, 0f, z));
            _session.Teleport(stand.X, stand.Z);
            yield return 45;
            for (int i = 0; i < 20; i++)
            {
                _view = wreck.PlacedAt(Tick, _session.Frames).ToWorld(new NVector3(0f, 1f, -1f));
                yield return 1;
            }
            Picture = name;
            yield return 5;
        }
        _session.GiveItem(_session.Data.Find("stone_hammer")!.Index, 1);
        foreach (int w in To(wreck, 1.2f, middle.Z < -3f ? -1.5f : middle.Z + 1.2f))
            yield return w;
        foreach (int w in Take("stone_hammer"))
            yield return w;
        for (int i = 0; i < 20; i++)
        {
            _view = wreck.PlacedAt(Tick, _session.Frames).ToWorld(middle);
            yield return 1;
        }
        string prompt = _prompt();
        Picture = "wreck-part";
        yield return 5;
        var wants = good.Stack;
        _session.TakeDown(good.Id);
        foreach (int w in Until(() => _session.OnShoulder == wants || _session.Pack.Slots.Contains(wants), $"it has the {good.Shape} of the wreck"))
            yield return w;
        _notes.Add($"took {good.Kind.Item.Name}, the prompt was '{prompt}'");
        yield return 20;
        Picture = "wreck-taken";
        yield return 10;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        Picture = null;
        if (!_done && ++_step > SimConfig.TickRate * 150)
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
        if (_view is { } view)
        {
            var to = view - (_session.Here + new NVector3(0f, Drinking.EyeHeight, 0f));
            (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y, MathF.Sqrt(to.X * to.X + to.Z * to.Z)));
        }
        else
            Pitch = 0f;
        return (Vector2.Zero, _yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[figure] PROBLEM: {problem}");
        GD.Print($"[figure] RESULT: {(_problems.Count == 0 ? "ok" : "failed")}, {_role}: {string.Join(", ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
