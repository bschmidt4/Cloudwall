using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks hunting and clothes. "hunter" chases an animal on foot until it is caught, makes a flask and a cloak from hides,
/// and wears it on a mountain. "companion" stands by and must see the kill and the cloak. "wearer" is the hunter again after
/// a restart.
/// </summary>
public sealed class HuntPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [];
    private int _step, _stage, _since, _kills, _stuck, _swings;
    private NVector3 _before;
    private bool _done, _shot;

    public HuntPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.CreatureGone += (_, killed) => _kills += killed ? 1 : 0;
    }

    public string? Picture { get; private set; }
    public bool? WantsPack { get; private set; } = false;
    /// <summary>A slot to right-click in this frame.</summary>
    public int? RightClick { get; private set; }
    private int? _click;

    private ushort Item(string id) => _session.Data.Find(id)!.Index;
    private int Count(string id) => _session.Pack.CountOf(Item(id));
    private int Slot(string id) => _session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == Item(id));
    private bool Wears(string id) => _session.Pack.Worn.Any(s => !s.Empty && s.Item == Item(id));
    private int FlaskWear => Slot("water_flask") is >= 0 and var slot ? _session.Pack.Slots[slot].Wear : -1;

    private void Next(string note = "")
    {
        if (note != "")
            _notes.Add(note);
        (_stage, _since) = (_stage + 1, _step);
    }

    private void Expect(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    private void Go(string place)
    {
        var to = _session.Terrain!.Land.Starts.Concat(_session.Terrain.Land.Places).First(p => p.Name == place);
        _session.Teleport(to.X, to.Z);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (_step < 45 || _done)
            return default;
        int waited = _step - _since;
        // Catching something takes a while, and whoever watches has to wait for it.
        if (waited > 30 * (_role == "companion" ? 75 : _stage == 1 && _role != "wearer" ? 55 : 20))
        {
            _problems.Add($"stuck at stage {_stage}, with {_session.Creatures.Count} animals near");
            _done = true;
            return default;
        }
        if (_role == "companion")
            Watch();
        else if (_role == "wearer")
            Remember(waited);
        else
            return Hunt(waited, clock);
        return default;
    }

    /// <summary>Runs towards a place, jumping over whatever is in the way.</summary>
    private (Vector2, float, Buttons) Run(NVector3 to, Buttons buttons = Buttons.None)
    {
        var me = _session.Predicted.Position;
        _stuck = NVector3.Distance(me, _before) < 0.05f ? _stuck + 1 : 0;
        _before = me;
        float yaw = MathF.Atan2(me.X - to.X, me.Z - to.Z);
        if (_stuck > 8)
            buttons |= Buttons.Jump;
        // Around a tree
        if (_stuck > 30)
            yaw += _step / 45 % 2 == 0 ? 1.3f : -1.3f;
        return (new Vector2(0, 1), yaw, buttons);
    }

    private (Vector2, float, Buttons) Hunt(int waited, double clock)
    {
        var me = _session.Predicted.Position;
        switch (_stage)
        {
            case 0:
                _session.GiveItem(Item("stone_axe"), 1);
                Next();
                break;
            case 1:
                if (_kills > 0)
                {
                    Next($"caught one after {waited / 30} s and {_swings} swings");
                    break;
                }
                double view = _session.ViewTick(clock);
                var flat = new NVector2(me.X, me.Z);
                if (_session.Creatures.Values.MinBy(c => NVector2.Distance(c.Trail.At(view), flat)) is not { } prey)
                    break;
                var at = prey.Trail.At(view);
                float distance = NVector2.Distance(at, flat);
                bool swing = distance < 1.9f && _step % 2 == 0;
                _swings += swing && _session.Predicted.AttackCooldown == 0 ? 1 : 0;
                if (distance < 2.6f && Picture == null && !_shot && !_notes.Contains("saw it"))
                {
                    _notes.Add("saw it");
                    Picture = "prey";
                }
                return distance < 1f ? (Vector2.Zero, MathF.Atan2(me.X - at.X, me.Z - at.Y), swing ? Buttons.Attack : Buttons.None)
                    : Run(new NVector3(at.X, me.Y, at.Y), (distance < 25f ? Buttons.Sprint : Buttons.None) | (swing ? Buttons.Attack : Buttons.None));
            case 2:
                if (Count("raw_meat") > 0 && Count("hide") + Count("feather") > 0)
                {
                    Next($"got {Count("raw_meat")} meat, {Count("hide")} hide, {Count("feather")} feathers");
                    break;
                }
                if (waited > 40 && _session.Objects.Values.Where(o => o.Kind == ObjectKind.Drop).MinBy(o => NVector3.Distance(o.Latest.Position, me)) is { } drop)
                {
                    if (waited % 10 == 0)
                        _session.PickUp(drop.Id);
                    if (NVector3.Distance(drop.Latest.Position, me) > 2f)
                        return Run(drop.Latest.Position);
                }
                break;
            case 3:
                _session.GiveItem(Item("hide"), 6 - Count("hide"));
                Next();
                break;
            case 4 when Count("hide") == 6:
                _session.Craft(_session.Data.RecipeFor(_session.Data.Find("water_flask")!)!, 1);
                Next();
                break;
            case 5 when Slot("water_flask") >= 0 && _session.Making == null:
                Expect(FlaskWear == 4, $"a new flask should be empty, but {FlaskWear} of 4 are missing");
                _session.Craft(_session.Data.RecipeFor(_session.Data.Find("fur_cloak")!)!, 1);
                Next("flask");
                break;
            case 6 when Slot("fur_cloak") >= 0 && _session.Making == null:
                WantsPack = true;
                Next("cloak");
                break;
            case 7:
                if (waited == 20)
                    _click = Slot("fur_cloak");
                if (Wears("fur_cloak") && waited > 40)
                {
                    Picture = "worn";
                    Next("worn");
                }
                break;
            case 8 when waited > 20:
                WantsPack = false;
                if (waited == 40)
                    Picture = "cloak";
                // Long enough for the companion to look
                if (waited > 90)
                {
                    Go("Mountains");
                    Next();
                }
                break;
            case 9 when waited > 75:
                Expect(_session.Weather.Feels is > -Vitals.Pleasant and < 0f, $"a mountain with a cloak feels like {_session.Weather.Feels:0.00}");
                Next($"mountain feels {_session.Weather.Feels:0.00}");
                Go("Lake 1");
                break;
            case 10 when waited > 45:
                if (waited % 30 == 0)
                    _session.Drink();
                if (FlaskWear == 0)
                {
                    Next("filled");
                    _done = true;
                }
                break;
        }
        return default;
    }

    private void Watch()
    {
        switch (_stage)
        {
            case 0 when _kills > 0:
                Next("saw a kill");
                break;
            case 1 when _session.Entities.Values.Any(e => e.Dress.Back.Item == Item("fur_cloak")):
                Next("saw the cloak");
                _done = true;
                break;
        }
        // The hunter needs its time.
        if (_step - _since < 30 * 19)
            return;
        if (_step < 30 * 75)
            _since = _step - 30 * 19;
    }

    private void Remember(int waited)
    {
        if (waited < 30)
            return;
        Expect(Wears("fur_cloak"), "the cloak is gone");
        Expect(FlaskWear == 0, $"the flask should be full, but lacks {FlaskWear}");
        _notes.Add("still wears it");
        _done = true;
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        (RightClick, _click, Picture) = (_click, null, _shot ? null : Picture);
        _shot = Picture != null;
        return _done && !_shot;
    }

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[hunt] {_role} PROBLEM: {p}");
        GD.Print($"[hunt] RESULT role={_role} problems={_problems.Count} corrections={_session.Corrections} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
