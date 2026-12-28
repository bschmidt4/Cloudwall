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
/// Checks cooking, with the keys that a player has. "cook" makes a fire on a mountain, fries something in a pan, eats it, and
/// leaves a pot with water and food on the fire. "diner" comes back as the same person after a restart, finds it all still
/// there, throws one more thing in and serves it.
/// </summary>
public sealed class CookPilot(ClientSession session, string role, Action<Key> press, Func<string> prompt) : IPilot
{
    private readonly List<string> _problems = [], _notes = [];
    private int _step, _stage, _since;
    private float _food;
    private bool _done, _shot;

    /// <summary>Down at the fire.</summary>
    public float? Pitch => -0.45f;

    public string? Picture { get; private set; }
    public bool? WantsPack => false;

    private ushort Item(string id) => session.Data.Find(id)!.Index;
    private int Count(string id) => session.Pack.CountOf(Item(id));
    private RemoteObject? Fire => session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Campfire && o.Resting);
    private PotView? Pot => Fire?.Pot;
    private IEnumerable<ItemStack> Meals => session.Pack.Slots.Where(s => s.Meal != default);

    private void Next(string note = "")
    {
        if (note != "")
            _notes.Add(note);
        (_stage, _since) = (_stage + 1, _step);
    }

    /// <summary>Takes something in hand, and presses E once it is there.</summary>
    private void Use(string id, int waited, Key key = Key.E, string says = "")
    {
        if (waited == 5)
            Hold(id);
        if (waited != 25)
            return;
        if (says != "" && !prompt().Contains(says))
            _problems.Add($"stage {_stage}: \"{says}\" expected in \"{prompt()}\"");
        press(key);
    }

    private void Hold(string id)
    {
        int slot = Array.FindIndex([.. session.Pack.Slots], s => !s.Empty && s.Item == Item(id));
        if (slot < 0)
            _problems.Add($"stage {_stage}: no {id}");
        else if (slot < Pack.HandSlots)
            session.Hold(slot);
        else
            session.MoveItem(slot, 7, session.Pack.Slots[slot].Count);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        // Always looks at the fire, as that is what the prompts and keys go by.
        float yaw = Fire is { } fire && fire.Latest.Position - session.Here is var to ? MathF.Atan2(-to.X, -to.Z) : 0f;
        if (_step < 45 || _done)
            return (default, yaw, default);
        int waited = _step - _since;
        if (waited > 30 * 45)
        {
            _problems.Add($"stuck at stage {_stage}: \"{prompt()}\"");
            _done = true;
        }
        else if (role == "cook")
            Cook(waited);
        else
            Dine(waited);
        return (default, yaw, default);
    }

    private void Cook(int waited)
    {
        switch (_stage)
        {
            case 0:
                var top = session.Terrain!.Land.Starts.Concat(session.Terrain.Land.Places).First(p => p.Name == "Mountains");
                session.Teleport(top.X, top.Z);
                foreach (var (id, count) in new[] { ("pan", 1), ("pot", 1), ("root", 4), ("berries", 3), ("raw_meat", 3), ("water_flask", 1), ("stone", 5), ("branch", 8) })
                    session.GiveItem(Item(id), count);
                Next();
                break;
            case 1 when waited > 30:
                session.Craft(session.Data.RecipeFor(session.Data.Items.First(i => i.Stands == ObjectKind.Campfire))!, 1);
                Next();
                break;
            case 2 when Fire != null:
                Next("fire");
                break;
            case 3 when Pot != null:
                Next();
                break;
            case 3:
                Use("pan", waited, says: "put the stone pan on");
                break;
            case 4 when Pot!.In.Count == 1:
                Next();
                break;
            case 4:
                Use("raw_meat", waited, says: "throw in raw meat");
                break;
            case 5 when Pot!.In.Count == 2:
                Next();
                break;
            case 5:
                Use("raw_meat", waited);
                break;
            case 6:
                if (waited == 60)
                    Picture = "frying";
                if (Pot!.In.All(f => f.Stage == Stage.Done))
                    Next($"done after {waited / 30} s");
                break;
            case 7:
                if (waited == 10)
                {
                    if (!prompt().Contains("done") || !prompt().Contains("X: serve"))
                        _problems.Add($"the prompt says \"{prompt()}\"");
                    Picture = "done";
                    press(Key.X);
                }
                if (Meals.Any())
                {
                    var meal = Meals.First();
                    if (meal.Meal.Style != Style.Fried || meal.Meal.Effect == Effect.Queasy || !session.Data.NameOf(meal).Contains("fried meat", StringComparison.OrdinalIgnoreCase))
                        _problems.Add($"cooked {session.Data.NameOf(meal)}: {meal.Meal}");
                    Next($"cooked {session.Data.NameOf(meal)}");
                }
                break;
            case 8 when waited > 20:
                _food = session.Vitals!.Value.Food;
                session.Eat(Array.FindIndex([.. session.Pack.Slots], s => s.Meal != default));
                Next();
                break;
            case 9 when waited == 60 && Meals.Any() && _food > 98f:
                Next("too full to eat it");
                break;
            case 9 when !Meals.Any():
                Next($"ate it at {_food:0} food");
                break;
            // The pan off, and the pot on
            case 10 when Pot == null:
                if (Count("pan") != 1)
                    _problems.Add("the pan is gone");
                Next();
                break;
            case 10:
                if (waited % 30 == 10)
                    press(Key.X);
                break;
            case 11 when Pot != null:
                Next();
                break;
            case 11:
                Use("pot", waited);
                break;
            // A flask from nowhere is full.
            case 12 when Pot!.Sips > 0:
                Next("water in it");
                break;
            case 12:
                Use("water_flask", waited, says: "pour in some water");
                break;
            case 13 when Pot!.In.Count == 1:
                Next();
                break;
            case 13:
                Use("root", waited);
                break;
            case 14 when Pot!.In.Count == 2:
                Next();
                break;
            case 14:
                Use("berries", waited);
                break;
            case 15 when waited > 45:
                Picture = "stewing";
                Next("a root and a berry left in the pot");
                _done = true;
                break;
        }
    }

    private List<ItemStack> _old = [];

    private void Dine(int waited)
    {
        switch (_stage)
        {
            case 0 when Fire != null:
                if (Pot is not { In: [var first, var second], Sips: > 0 } || first.Item != Item("root") || second.Item != Item("berries") || session.Data.Items[Pot.Vessel].Id != "pot")
                    _problems.Add($"the pot was not as it was left: {Pot}");
                Next($"still there, {string.Join(" and ", Pot?.In.Select(f => f.Stage) ?? [])}");
                break;
            case 1 when Pot!.In.Count == 3:
                Next();
                break;
            case 1:
                Use("raw_meat", waited, says: "throw in raw meat");
                break;
            case 2:
                if (waited == 40)
                    Picture = "after-restart";
                if (Pot!.In[2].Stage is not (Stage.Done or Stage.Dark))
                    break;
                // Who was too full earlier still has the first one.
                _old = [.. Meals];
                press(Key.X);
                Next();
                break;
            case 3 when Meals.Except(_old).FirstOrDefault() is { Empty: false } meal:
                if (meal.Meal.Style is not (Style.Stew or Style.Soup) || Pot is not { Bare: true })
                    _problems.Add($"served {meal.Meal}, with {Pot} left");
                Next($"served {session.Data.NameOf(meal)}");
                _done = true;
                break;
        }
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        if (_shot)
            Picture = null;
        _shot = Picture != null;
        return _done && !_shot;
    }

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[cook] {role} PROBLEM: {p}");
        GD.Print($"[cook] RESULT role={role} problems={_problems.Count} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
