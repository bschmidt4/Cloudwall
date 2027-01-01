using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks sleeping bodies and beds. "dreamer" builds a floor on a wall above a bed, and leaves the game up there. "thief" finds
/// the body, robs it, kills it, and leaves up there too. "waker" is the dreamer again, wakes up in the bed, and takes the wall
/// away, so that the body of the thief comes down with the floor.
/// </summary>
public sealed class SleepPilot : IPilot
{
    private const int StepLimit = 60 * 30;

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _done = [];
    private readonly List<BuildProblem> _refused = [];
    private readonly IEnumerator<int> _script;
    private int _step, _wait;
    private bool _finished;
    private float _yaw;
    private Buttons _buttons;
    private int _ticks;
    private NVector3 _spot;
    private Sleep? _slept;
    private int _kills;

    public SleepPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.BuildRefused += _refused.Add;
        session.Slept += sleep => _slept = sleep;
        session.HitReceived += (_, _, killed, _) => _kills += killed ? 1 : 0;
        _script = (role switch { "dreamer" => Dream(), "thief" => Steal(), _ => Wake() }).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; }

    private NVector3 Me => _session.Predicted.Position;
    private Building? House => _session.Builds!.Buildings.Values.MaxBy(b => b.Pieces.Count);
    private Piece? Find(string item) => House?.Pieces.FirstOrDefault(p => p.Kind.Item.Id == item);
    private RemoteEntity? Body => _session.Entities.Values.FirstOrDefault(e => e.Slumber != Slumber.Awake);
    private static NVector3 Where(RemoteEntity e) => e.Sample(double.MaxValue).Position;
    private void Give(string item, int count = 1) => _session.GiveItem(_session.Data.Find(item)!.Index, count);

    private void Check(bool good, string problem)
    {
        if (!good)
            _problems.Add(problem);
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 300)
    {
        int left = limit;
        while (!done() && left-- > 0)
            yield return 1;
        Check(left > 0, $"waited in vain until {what}. Refused: {string.Join(", ", _refused)}");
        if (left > 0)
            _done.Add(what);
    }

    private IEnumerable<int> Build(string item, Func<Site?> where)
    {
        NVector3 aside = _spot + new NVector3(0f, 0f, 3.2f);
        _session.Teleport(aside.X, aside.Z);
        yield return 10;
        Give(item);
        foreach (int w in Until(() => _session.Brought >= 0, $"it carries a {item}"))
            yield return w;
        yield return 3;
        if (where() is { } site)
            _session.PlaceBrought(site);
        foreach (int w in Until(() => Find(item) != null, $"the {item} stands", 60))
            yield return w;
    }

    private Site? In(Place at) => House is { } house ? new Site(house.Id, at) : null;

    private IEnumerable<int> Dream()
    {
        foreach (int w in Build("wood_foundation", () => _session.Builds!.Snap(_session.Data.PieceOf(_session.Data.Find("wood_foundation"))!, _spot, 0f, 0, _session.Terrain!)))
            yield return w;
        foreach (int w in Build("wood_wall", () => In(new Place(0, 0, 0))).Concat(Build("bed", () => In(new Place(0, 0, 0, 2)))).Concat(Build("wood_floor", () => In(new Place(0, 1, 0)))))
            yield return w;
        foreach (int w in Until(() => _session.Bed.Piece != 0 && _session.Bed.Piece == Find("bed")?.Id, "the new bed is theirs", 60))
            yield return w;
        Give("stone", 10);
        yield return Look(new NVector3(2.2f, 0f, 3.6f), -0.1f);
        Picture = "bed";
        yield return 2;
        Picture = null;
        var top = House!.MiddleOf(PieceShape.Floor, new Place(0, 1, 0));
        _session.Teleport(top.X, top.Z);
        foreach (int w in Until(() => _session.Predicted.Grounded && MathF.Abs(Me.Y - top.Y) < 0.05f, "they stand on the upper floor", 90))
            yield return w;
        // Until it is saved
        yield return 90;
    }

    /// <summary>Goes somewhere beside the house and looks at its middle.</summary>
    private int Look(NVector3 from, float pitch)
    {
        _session.Teleport(_spot.X + from.X, _spot.Z + from.Z);
        (_yaw, Pitch) = (MathF.Atan2(from.X, from.Z), pitch);
        return DisplayServer.GetName() == "headless" ? 15 : 45;
    }

    private IEnumerable<int> Steal()
    {
        yield return Look(new NVector3(0f, 0f, 6f), 0f);
        foreach (int w in Until(() => Body != null && House?.Pieces.Count == 4, "there is a body beside a house"))
            yield return w;
        if (Body is not { } body)
            yield break;
        var top = House!.MiddleOf(PieceShape.Floor, new Place(0, 1, 0));
        Check(NVector3.Distance(Where(body), top) < 0.3f, $"the body lies at {Where(body)} and not on the floor at {top}");
        Check(body is { Slumber: Slumber.Asleep, Name: "" }, $"the body is {body.Slumber} and called {body.Name}");
        // Not from the ground below
        _session.Rob(body.Id);
        yield return 20;
        Check(Body?.Slumber == Slumber.Asleep, "robbed someone from far away");
        Give("club");
        _session.Teleport(top.X + 1.1f, top.Z);
        (_yaw, Pitch) = (MathF.PI / 2f, -0.5f);
        foreach (int w in Until(() => MathF.Abs(Me.Y - top.Y) < 0.05f && _session.Pack.Slots.Take(Pack.HandSlots).Any(i => _session.Data.KindOf(i)?.Weapon != null), "they stand beside the body", 150))
            yield return w;
        _session.Hold(Enumerable.Range(0, Pack.HandSlots).First(i => _session.Pack.KindIn(i)?.Weapon != null));
        yield return DisplayServer.GetName() == "headless" ? 5 : 45;
        Picture = "body";
        yield return 2;
        Picture = null;
        _session.Rob(Body!.Id);
        foreach (int w in Until(() => Body?.Slumber == Slumber.Robbed, "the body is robbed", 60))
            yield return w;
        foreach (int w in Until(() => _session.Objects.Values.Any(o => o.Kind == ObjectKind.Drop && NVector3.Distance(o.Latest.Position, Me) < 2.5f), "a bag lies there", 60))
            yield return w;
        yield return 20;
        if (_session.Objects.Values.Where(o => o.Kind == ObjectKind.Drop).MinBy(o => NVector3.Distance(o.Latest.Position, Me)) is { } bag)
            _session.PickUp(bag.Id);
        foreach (int w in Until(() => _session.Pack.CountOf(_session.Data.Find("stone")!.Index) == 10, "they have the stones", 60))
            yield return w;
        _buttons = Buttons.Attack;
        foreach (int w in Until(() => _kills == 1 && Body == null, "the body is dead and gone", 400))
            yield return w;
        _buttons = Buttons.None;
        yield return 90;
    }

    private IEnumerable<int> Wake()
    {
        foreach (int w in Until(() => _slept != null && House?.Pieces.Count == 4, "they heard what happened"))
            yield return w;
        Check(_slept is { Fate: SleepFate.Killed, Cause: DeathCause.Slain, By: "" }, $"they were told {_slept}");
        Check(_session.Woke == Waking.Bed && _session.Bed.In > 200, $"they woke up at {_session.Woke}, with {_session.Bed.In} s until the next time");
        Check(_session.Pack.Empty, "they still carry something");
        var floor = House!.MiddleOf(PieceShape.Floor, default);
        yield return 30;
        Check(NVector3.Distance(Me, floor) < 0.3f, $"they woke up at {Me} and not beside the bed at {floor}");
        foreach (int w in Until(() => Body != null, "the thief sleeps here"))
            yield return w;
        if (Body is not { } body)
            yield break;
        float above = Where(body).Y - floor.Y;
        Check(MathF.Abs(above - PieceForm.Grid) < 0.1f, $"the thief lies {above:0.00} m up");
        Give("stone_hammer");
        yield return 20;
        _session.Hold(Enumerable.Range(0, Pack.HandSlots).First(i => _session.Pack.KindIn(i)?.Tool == ToolKind.Hammer));
        yield return 5;
        _session.TakeDown(Find("wood_wall")!.Id);
        foreach (int w in Until(() => House!.Pieces.Count == 2, "the floor fell", 60))
            yield return w;
        foreach (int w in Until(() => Body is { } b && Where(b).Y < floor.Y + 0.6f, "the thief fell with it", 120))
            yield return w;
        Check(Body is { Slumber: Slumber.Asleep }, "the thief lost something");
        yield return Look(new NVector3(2.2f, 0f, 3.6f), -0.2f);
        Picture = "fallen";
        yield return 2;
        Picture = null;
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (_step == 20)
            _spot = BuildPilot.FindSpot(_session);
        if (_step < 30 || _finished)
            return (Vector2.Zero, _yaw, Buttons.None);
        if (_wait > 0)
            _wait--;
        if (_wait == 0)
            try
            {
                if (_script.MoveNext() && _problems.Count == 0 && _step < StepLimit)
                    _wait = _script.Current;
                else
                    _finished = true;
            }
            catch (Exception e)
            {
                _finished = true;
                _problems.Add(e.ToString());
            }
        // Every strike with a weapon takes a press of its own.
        return (Vector2.Zero, _yaw, ++_ticks % 10 == 0 ? Buttons.None : _buttons);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _finished;

    public int Report()
    {
        Check(_step < StepLimit, "it took too long");
        foreach (string p in _problems)
            GD.Print($"[sleep] {_role} PROBLEM: {p}");
        GD.Print($"[sleep] RESULT role={_role} problems={_problems.Count} corrections={_session.Corrections} {string.Join("; ", _done)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
