using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks fire in the open: makes a campfire, leaves raw meat beside it, lights an arrow at it, sets the grass on fire with that, and lets
/// the hot air above the flames carry a glider up.
/// </summary>
public sealed class FlamePilot : IPilot
{
    private readonly ClientSession _session;
    private readonly List<string> _problems = [];
    private readonly HashSet<ShotLook> _seen = [];
    private readonly IEnumerator<int> _work;
    private int _wait, _step, _lost, _most;
    private float _yaw, _top;
    private bool _done;
    private Vector2 _move;
    private Buttons _buttons;
    private double _clock;

    public FlamePilot(ClientSession session)
    {
        _session = session;
        session.Hurt += (_, amount, _) => _lost += amount;
        session.Died += (cause, _) => _problems.Add($"died of {cause}");
        _work = Work().GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.1f;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (Picture, _clock) = (null, clock);
        foreach (var arrow in _session.Arrows)
            _seen.Add(arrow.Look);
        _most = Math.Max(_most, Burning);
        if (!_done && ++_step > 30 * 80)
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
        return (_move, _yaw, _buttons);
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 450)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add($"waited in vain until {what}");
    }

    private double Now => _session.FrameTick(_clock);
    private int Burning => _session.Frames.Fires.Squares.Values.Count(b => Wildfire.Burning(b, Now) > 0.3f);
    private NVector3 Me => _session.Predicted.Position;
    private void Give(string item, int count) => _session.GiveItem(_session.Data.Find(item)!.Index, count);
    private int SlotOf(string id) => _session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == _session.Data.Find(id)!.Index);

    private IEnumerable<int> Work()
    {
        foreach (int w in Until(() => _session.Terrain != null, "there is land"))
            yield return w;
        yield return 45;
        var (x, z) = BowPilot.Range(_session.Terrain!);
        _session.Teleport(x, z);
        foreach (var (item, count) in new[] { ("bow", 1), ("arrow", 3), ("raw_meat", 1), ("glider", 1), ("stone", 5), ("branch", 4) })
        {
            Give(item, count);
            yield return 4;
        }
        yield return 20;
        _session.Craft(_session.Data.RecipeFor(_session.Data.Find("campfire")!)!, 1);
        foreach (int w in Until(() => _session.Objects.Values.Any(o => o.Kind == ObjectKind.Campfire), "there is a campfire"))
            yield return w;
        yield return 30;
        Picture = "campfire";
        yield return 5;
        _session.DropItem(SlotOf("raw_meat"), 1);
        yield return 45;
        var fire = _session.Objects.Values.First(o => o.Kind == ObjectKind.Campfire).Latest.Position;
        _session.Hold(SlotOf("bow"));
        yield return 10;
        // At the ground on the other side of the fire
        var to = fire - Me;
        _yaw = MathF.Atan2(-to.X, -to.Z);
        Pitch = -0.02f;
        _buttons = Buttons.Attack;
        yield return 45;
        _buttons = Buttons.None;
        yield return 6;
        Picture = "fire-arrow";
        foreach (int w in Until(() => _seen.Contains(ShotLook.FireArrow), "the arrow burns", 60))
            yield return w;
        foreach (int w in Until(() => Burning >= 1, "the grass burns", 120))
            yield return w;
        var at = Middle();
        _session.Teleport(at.X - to.X / to.Length() * 9f, at.Z - to.Z / to.Length() * 9f);
        foreach (int w in Until(() => Burning >= 12, "the fire has spread", 600))
            yield return w;
        Look(Middle());
        yield return 5;
        Picture = "grass-fire";
        yield return 5;
        _session.Hold(SlotOf("glider"));
        at = Hottest();
        _session.Teleport(at.X, at.Z);
        yield return 12;
        float ground = Me.Y;
        _buttons = Buttons.Jump;
        yield return 3;
        _buttons = Buttons.None;
        yield return 5;
        _buttons = Buttons.Jump;
        yield return 3;
        _buttons = Buttons.None;
        foreach (int w in Until(() => _session.Predicted.Gliding, "the glider is open", 20))
            yield return w;
        for (int i = 0; i < 240 && _session.Predicted.Gliding && _top < 12f; i++)
        {
            _top = MathF.Max(_top, Me.Y - ground);
            // Over the hottest part of it
            var hot = Hottest() - Me;
            float away = new Vector2(hot.X, hot.Z).Length();
            _yaw = MathF.Atan2(-hot.X, -hot.Z);
            _move = away > 2f ? new Vector2(0f, 1f) : default;
            yield return 1;
        }
        if (_top < 6f)
            _problems.Add($"the hot air carried it only {_top:0.0} m up");
        Pitch = -1.1f;
        yield return 3;
        Picture = "hot-air";
        yield return 3;
        // Away from the flames, and down
        (_move, Pitch, _yaw) = (new Vector2(0f, 1f), -0.2f, MathF.Atan2(Shared.World.SkyState.WindWay.X, Shared.World.SkyState.WindWay.Y));
        foreach (int w in Until(() => _session.Predicted.Grounded, "it has landed", 600))
            yield return w;
        _move = default;
        _session.Teleport(fire.X + 2.5f, fire.Z);
        foreach (int w in Until(() => _session.Objects.Values.Any(o => o.Kind == ObjectKind.Drop && NVector3.Distance(o.Latest.Position, fire) < 3f && o.Items.Meal.Style == Style.Roasted), "the meat is roasted", 600))
            yield return w;
        Look(fire);
        yield return 20;
        Picture = "roasted";
        yield return 5;
    }

    private void Look(NVector3 at)
    {
        var to = at - Me;
        (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), -0.15f);
    }

    private IEnumerable<NVector3> Places => _session.Frames.Fires.Squares.Where(s => Wildfire.Burning(s.Value, Now) > 0.3f).Select(s => new NVector3(Wildfire.MiddleOf(s.Key).X, s.Value.Ground, Wildfire.MiddleOf(s.Key).Y));

    private NVector3 Middle() => Places.ToList() is { Count: > 0 } all ? all.Aggregate(NVector3.Zero, (sum, p) => sum + p) / all.Count : Me;

    /// <summary>Where the air rises fastest.</summary>
    private NVector3 Hottest() => Places.ToList() is { Count: > 0 } all ? all.MaxBy(p => _session.Frames.Fires.LiftAt(p + new NVector3(0f, 3f, 0f), Now)) : Me;

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[flames] PROBLEM: {p}");
        GD.Print($"[flames] RESULT burning={_most} top={_top:0.0} lost={_lost} arrows={string.Join(",", _seen)} problems={_problems.Count} in {_step / 30} s");
        return _problems.Count == 0 ? 0 : 1;
    }
}
