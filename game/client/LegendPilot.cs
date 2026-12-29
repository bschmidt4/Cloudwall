using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks the two legendary powers. "raiser" raises a hill under a house and then a wall, "rider" is at that house and must ride up with it without any
/// corrections, and "holder" holds a cloud island in its place.
/// </summary>
public sealed class LegendPilot : IPilot
{
    private const float Away = 27f;
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly LegendField _field;
    private readonly GroundReader _ground;
    private readonly List<string> _problems = [], _notes = [];
    private readonly List<LegendNote> _said = [];
    private readonly IEnumerator<int> _work;
    private int _wait = 60, _step, _corrections, _told;
    private float _yaw, _worst;
    private double _clock;
    private bool _done, _watches;
    private Buttons _buttons;

    /// <summary>Whether something is solid straight below a place, and how high that is.</summary>
    public delegate float? GroundReader(NVector3 from, float down);

    public LegendPilot(ClientSession session, string role, LegendField field, GroundReader ground)
    {
        (_session, _role, _field, _ground) = (session, role, field, ground);
        session.LegendSaid += _said.Add;
        _work = (role switch { "raiser" => Raise(), "rider" => Ride(), _ => Hold() }).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.05f;

    private NVector3 Me => _session.Predicted.Position;
    private Building? House => _session.Builds?.Buildings.Values.FirstOrDefault();

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 300)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add("waited in vain until " + what);
    }

    private void Look(NVector3 at)
    {
        var to = at - (Me + new NVector3(0f, Drinking.EyeHeight, 0f));
        (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y, MathF.Sqrt(to.X * to.X + to.Z * to.Z)));
    }

    private IEnumerable<int> Learn(Spell deed)
    {
        _session.LearnGift(Gift.Legends.First(g => g.Deed == deed));
        foreach (int w in Until(() => _session.Predicted.Gift == deed && _session.Powers.Gift.Deed == deed, $"it knows {deed}"))
            yield return w;
        yield return 10;
    }

    private IEnumerable<int> Raise()
    {
        var start = _session.Terrain!.Land.Starts[0];
        _session.Teleport(start.X, start.Z);
        foreach (int w in Until(() => House != null, "it sees a house"))
            yield return w;
        var house = House!.Middle;
        _session.Teleport(house.X, house.Z + Away);
        yield return 40;
        foreach (int w in Learn(Spell.Landrise))
            yield return w;
        foreach (int w in Until(() => _session.Entities.Values.Any(e => NVector3.Distance(e.Sample(double.MaxValue).Position, house) < 12f), "the rider is there", 900))
            yield return w;
        yield return 60;
        float before = House!.Origin.Y, ground = _session.Terrain.StandingHeightAt(house.X, house.Z);
        Look(house with { Y = ground });
        yield return 5;
        Picture = "legend-before";
        yield return 5;
        _buttons = Buttons.Gift;
        for (int i = 0; i < 4; i++)
        {
            yield return 70;
            Picture = $"legend-rises-{i}";
        }
        yield return 40;
        _buttons = Buttons.None;
        foreach (int w in Until(() => _session.Rises.Count == 0, "the land is still again"))
            yield return w;
        yield return 30;
        float up = House.Origin.Y - before, risen = _session.Terrain.StandingHeightAt(house.X, house.Z) - ground;
        if (up < 5f || MathF.Abs(up - risen) > 0.05f)
            _problems.Add($"the house rose by {up} m, and the ground below it by {risen} m");
        _notes.Add($"a house rose by {up:0.0} m, rests for {LegendField.Rest(_session.PowerRests)}");
        if (_session.PowerRests < 6000)
            _problems.Add($"its power rests for only {_session.PowerRests} s");
        if (_field.Puffs == 0)
            _problems.Add("there was no dust");
        Picture = "legend-hill";
        yield return 5;
        _session.Teleport(house.X + 70f, house.Z + 50f);
        yield return 60;
        Look(House.Middle);
        yield return 60;
        Picture = "legend-hill-far";
        yield return 5;

        // A wall somewhere else, which nothing keeps from it now.
        _session.SetGod(true);
        var stand = BuildPilot.FindSpot(_session);
        _session.Teleport(stand.X, stand.Z);
        yield return 60;
        Pitch = -0.075f;
        _yaw = 0.8f;
        yield return 5;
        _buttons = Buttons.Gift;
        yield return 25;
        if (_session.Rises.Count == 0)
            _problems.Add($"no wall rises: {string.Join(", ", _said)}, {_session.Predicted.Gift} costs {_session.Predicted.GiftCost}, waits {_session.Predicted.GiftWait}, held {_session.Predicted.GiftHeld}, at {Me}");
        for (int i = 0; i < 270; i++)
        {
            _yaw = 0.8f - 1.6f * i / 270f;
            yield return 1;
        }
        _buttons = Buttons.None;
        yield return 90;
        (_yaw, Pitch) = (0f, 0f);
        yield return 10;
        Picture = "legend-wall";
        yield return 5;
        _session.Teleport(stand.X + 45f, stand.Z + 45f);
        yield return 60;
        Look(stand + new NVector3(0f, 4f, -18f));
        yield return 40;
        Picture = "legend-wall-far";
        yield return 30;
    }

    private IEnumerable<int> Ride()
    {
        var start = _session.Terrain!.Land.Starts[0];
        _session.Teleport(start.X, start.Z);
        foreach (int w in Until(() => House != null, "it sees a house"))
            yield return w;
        var house = House!;
        // Beside its wall, on ground that rises with it
        _session.Teleport(house.Middle.X, house.Middle.Z);
        yield return 60;
        _notes.Add($"stands {Me.Y - house.Origin.Y:0.00} m above the floor");
        Pitch = -0.2f;
        float before = Me.Y, origin = house.Origin.Y;
        foreach (int w in Until(() => _session.Rises.Count > 0, "the land rises", 1500))
            yield return w;
        _corrections = _session.Corrections;
        _watches = true;
        yield return 200;
        Picture = "legend-rider";
        foreach (int w in Until(() => _session.Rises.Count == 0, "the land is still again", 600))
            yield return w;
        _watches = false;
        yield return 30;
        float up = Me.Y - before, floor = house.Origin.Y - origin;
        if (floor < 5f || MathF.Abs(up - floor) > 0.1f)
            _problems.Add($"it rose by {up} m, and the house by {floor} m");
        // What it feels has to be where it is drawn.
        if (_ground(Me + new NVector3(0f, 0.5f, 0f), 2f) is not { } solid || MathF.Abs(solid - Me.Y) > 0.15f)
            _problems.Add($"what is solid below it is not where it stands: {_ground(Me + new NVector3(0f, 0.5f, 0f), 2f)} and {Me.Y}");
        if (_worst > 0.3f)
            _problems.Add($"it was corrected by {_worst} m on the way up");
        _notes.Add($"rode up {up:0.0} m, corrected by {_worst:0.00} m at most");
        yield return 30;
    }

    private IEnumerable<int> Hold()
    {
        _session.SetGod(true);
        foreach (int w in Until(() => _session.Frames.All.Any(f => f.FallsAt == 0 && f.Radius < 90f), "there is an island", 900))
            yield return w;
        var island = _session.Frames.All.Where(f => f.FallsAt == 0 && f.Radius < 90f).MinBy(f => NVector3.Distance(f.PositionAt(_session.FrameTick(_clock)), Me))!;
        ushort id = island.Id;
        foreach (int w in Learn(Spell.Anchor))
            yield return w;
        for (int i = 0; i < 20 && _session.Predicted.Frame != id; i++)
        {
            // Onto its middle, wherever that is free
            var at = island.PositionAt(_session.FrameTick(_clock)) + new NVector3(i % 5 * 4f, 0f, i / 5 * 4f);
            _session.Teleport(at.X, at.Z);
            yield return 30;
        }
        if (_session.Predicted.Frame != id)
        {
            _problems.Add("it can't get on the island");
            yield break;
        }
        _said.Clear();
        _watches = true;
        _buttons = Buttons.Gift;
        yield return 4;
        _buttons = Buttons.None;
        foreach (int w in Until(() => _said.Contains(LegendNote.Holds), "it is told that it holds the island"))
            yield return w;
        yield return 240;
        _watches = false;
        var tick = _session.FrameTick(_clock);
        if (_session.Frames.Get(id) is not { } held || !held.IsHeld(tick) || held.VelocityAt(tick).Length() > 0.001f)
        {
            _problems.Add("the island still moves");
            yield break;
        }
        if (_worst > 0.3f)
            _problems.Add($"it was corrected by {_worst} m as the island stopped");
        if (_field.Chained == 0)
            _problems.Add("no chains hang from the island");
        _notes.Add($"held an island of {held.Radius:0} m, corrected by {_worst:0.00} m at most");
        var middle = held.PositionAt(tick);
        foreach (var (name, far, below) in new[] { ("legend-chains", 2.4f, 30f), ("legend-chains-far", 3.6f, 30f) })
        {
            if (DisplayServer.GetName() == "headless")
                break;
            // Through the air, as there may be no land below it
            _session.Soar(true);
            foreach (int w in Until(() => _session.Soaring, "it flies"))
                yield return w;
            for (int i = 0; i < 40; i++)
            {
                _session.SoarOn((middle + new NVector3(held.Radius * far, -below * 0.6f, 10f) - Me) * 0.2f);
                yield return 1;
            }
            yield return 60;
            Look(middle - new NVector3(0f, below, 0f));
            yield return 60;
            Picture = name;
            yield return 5;
        }
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        Picture = null;
        if (_watches)
        {
            if (_session.Corrections != _corrections && _told++ < 12)
                GD.Print($"[legend] corrected in step {_step}: {_session.LastCorrection.Mine.Position - _session.LastCorrection.Theirs.Position}, speeds {_session.LastCorrection.Mine.Velocity} and {_session.LastCorrection.Theirs.Velocity}, {_session.LastCorrection.Mine.Flags} and {_session.LastCorrection.Theirs.Flags}, air {_session.LastCorrection.Mine.AirTicks} and {_session.LastCorrection.Theirs.AirTicks}");
            _corrections = _session.Corrections;
            _worst = MathF.Max(_worst, _session.VisualOffset.Length());
        }
        if (!_done && ++_step > 30 * 120)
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
        return (Vector2.Zero, _yaw, _buttons);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[legend] PROBLEM: {problem}");
        GD.Print($"[legend] RESULT: {(_problems.Count == 0 ? "ok" : "failed")}, {_role}: {string.Join(", ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
