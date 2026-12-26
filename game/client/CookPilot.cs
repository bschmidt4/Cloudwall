using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks cooking. "cook" makes a fire on a mountain and finds two dishes by trying, with the buttons a player has, then
/// eats and feels warmer. "diner" comes back as the same person after a restart, and cooks a dish from memory.
/// </summary>
public sealed class CookPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly List<string> _problems = [], _notes = [], _found = [];
    private int _step, _stage, _since;
    private float _felt;
    private bool _done;

    public CookPilot(ClientSession session, string role)
    {
        (_session, _role) = (session, role);
        session.DishFound += dish => _found.Add(dish.Id);
        session.MakingChanged += problem =>
        {
            if (problem != CraftProblem.None)
                _problems.Add($"stage {_stage}: {problem}");
        };
    }

    public string? Picture { get; private set; }
    public bool? WantsPack { get; private set; } = false;
    /// <summary>A button to press in this frame. See <see cref="CookView.ButtonFor"/>.</summary>
    public string? Click { get; private set; }
    private string? _click;

    private ushort Item(string id) => _session.Data.Find(id)!.Index;
    private int Count(string id) => _session.Pack.CountOf(Item(id));
    private bool FireBurns => _session.Objects.Values.Any(o => o.Kind == ObjectKind.Campfire && o.Resting);
    private int Meals(string dish) => _session.Pack.Slots.Where(s => _session.Data.DishOf(s)?.Id == dish).Sum(s => s.Count);

    private void Next(string note = "")
    {
        if (note != "")
            _notes.Add(note);
        (_stage, _since) = (_stage + 1, _step);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (_step < 45 || _done)
            return default;
        int waited = _step - _since;
        if (waited > 30 * 20)
        {
            _problems.Add($"stuck at stage {_stage}");
            _done = true;
        }
        else if (_role == "cook")
            Cook(waited);
        else
            Remember(waited);
        return default;
    }

    /// <summary>Presses one button after another, with time for the window to follow.</summary>
    private void Press(int waited, params string[] buttons)
    {
        if (waited % 10 == 0 && waited / 10 is >= 1 and var i && i <= buttons.Length)
            _click = buttons[i - 1];
    }

    private void Cook(int waited)
    {
        switch (_stage)
        {
            case 0:
                var top = _session.Terrain!.Land.Starts.Concat(_session.Terrain.Land.Places).First(p => p.Name == "Mountains");
                _session.Teleport(top.X, top.Z);
                foreach (var (id, count) in new[] { ("stone", 5), ("branch", 8), ("root", 4), ("berries", 3), ("herb", 2) })
                    _session.GiveItem(Item(id), count);
                Next();
                break;
            case 1 when waited > 30:
                _session.Craft(_session.Data.RecipeFor(_session.Data.Items.First(i => i.Stands == ObjectKind.Campfire))!, 1);
                Next();
                break;
            case 2 when FireBurns:
                Next("fire");
                break;
            case 3 when waited > 60:
                WantsPack = true;
                Next();
                break;
            // First something that is not known to be good
            case 4:
                Press(waited, "root", "root", "herb", "cook");
                if (waited == 55)
                    Picture = "cooking";
                if (Meals("ember_roots") == 1)
                    Next("cooked ember roots");
                break;
            case 5:
                Press(waited, "berries");
                if (waited == 25)
                    Picture = "cooking-again";
                if (waited == 40)
                    _click = "cook";
                // The herb and a root are still in the pot from before.
                if (waited > 50 && _session.Making == null && Count("berries") == 2)
                    Next($"then {string.Join(", ", _session.Pack.Slots.Where(s => s.Meal != default).Select(s => _session.Data.NameOf(s)))}");
                break;
            case 6:
                WantsPack = false;
                // Away from the fire, to feel the cold
                if (waited == 5)
                    _session.Teleport(_session.Predicted.Position.X + 12f, _session.Predicted.Position.Z);
                if (waited < 90)
                    break;
                _felt = _session.Weather.Feels;
                _session.Eat(Array.FindIndex([.. _session.Pack.Slots], s => _session.Data.DishOf(s)?.Id == "ember_roots"));
                Next();
                break;
            case 7 when waited > 60:
                if (_session.Vitals is not { Effect: Effect.Warming, EffectFor: > 520f } || MathF.Abs(_session.Weather.Feels - _felt - 0.5f) > 0.1f)
                    _problems.Add($"eating should warm: felt {_felt:0.00}, then {_session.Weather.Feels:0.00}, {_session.Vitals?.Effect} for {_session.Vitals?.EffectFor}");
                if (!_found.Contains("ember_roots") || Meals("ember_roots") != 0)
                    _problems.Add($"found {string.Join(", ", _found)}, with {Meals("ember_roots")} ember roots left");
                Next($"ate, felt {_felt:0.00}, then {_session.Weather.Feels:0.00}");
                Picture = "warmed";
                _done = true;
                break;
        }
    }

    private void Remember(int waited)
    {
        switch (_stage)
        {
            case 0:
                if (!_found.Contains("ember_roots"))
                    _problems.Add("forgot what ember roots are made of");
                if (_session.Vitals is not { Effect: Effect.Warming })
                    _problems.Add("is no longer warmed by the meal from before");
                _session.GiveItem(Item("herb"), 2);
                _session.GiveItem(Item("root"), 2);
                // The fire is still burning where they left it.
                var fire = _session.Objects.Values.First(o => o.Kind == ObjectKind.Campfire).Latest.Position;
                _session.Teleport(fire.X, fire.Z + 1.5f);
                Next();
                break;
            case 1 when waited > 45:
                WantsPack = true;
                Next();
                break;
            case 2:
                Press(waited, "ember_roots", "cook");
                if (waited == 25)
                    Picture = "from-memory";
                if (Meals("ember_roots") == 1)
                {
                    Next("cooked it from memory");
                    _done = true;
                }
                break;
        }
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        (Click, _click, Picture) = (_click, null, _shot ? null : Picture);
        _shot = Picture != null;
        return _done && !_shot;
    }

    private bool _shot;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[cook] {_role} PROBLEM: {p}");
        GD.Print($"[cook] RESULT role={_role} problems={_problems.Count} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
