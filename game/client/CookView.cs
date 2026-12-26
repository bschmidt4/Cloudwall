using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Cooking on a fire nearby, beside the pack: choose ingredients, or cook a dish found before.</summary>
public partial class CookView(ClientSession session, ICollisionWorld collision) : PanelContainer
{
    private static readonly Color Faint = new(1, 1, 1, 0.6f);

    private sealed record Row(HBoxContainer Box, Label Name, Label About, Button? Less, Label? Count, Button More);

    private readonly Label _title = new(), _doing = new(), _result = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart }, _known = new();
    private readonly ProgressBar _progress = new() { ShowPercentage = false, MaxValue = 1, CustomMinimumSize = new Vector2(0, 10) };
    private readonly Button _switch = new() { Text = "Make other things" }, _stop = new() { Text = "Stop" }, _cook = new() { Text = "Cook" }, _five = new() { Text = "Cook 5 times" }, _clear = new() { Text = "Clear" };
    private readonly VBoxContainer _list = new(), _dishes = new();
    private readonly Dictionary<ItemKind, Row> _rows = [];
    private readonly Dictionary<Dish, Row> _dishRows = [];
    private readonly Dictionary<ItemKind, int> _pot = [];
    /// <summary>What is on the fire now. More of the same can be added, but nothing else until it is done.</summary>
    private List<ItemKind> _onFire = [];
    private double _wait;

    public CookView() : this(null!, null!) { }

    /// <summary>The player would rather make something else.</summary>
    public event Action? SwitchPressed;
    /// <summary>The burning fire the player could cook on, or null.</summary>
    public RemoteObject? Fire { get; private set; }

    private int InPot => _pot.Values.Sum();
    private List<ItemKind> Pot => [.. _pot.SelectMany(p => Enumerable.Repeat(p.Key, p.Value))];

    /// <summary>Such as "39 food, 6 water, warming for 9 minutes".</summary>
    public static string Describe(in Meal meal)
    {
        var parts = new List<string>();
        if (meal.Food > 0)
            parts.Add($"{meal.Food} food");
        if (meal.Water > 0)
            parts.Add($"{meal.Water} water");
        if (meal.Effect != Effect.None)
            parts.Add($"{meal.Effect.ToString().ToLowerInvariant()} for {meal.Minutes} minutes");
        return string.Join(", ", parts);
    }

    public override void _Ready()
    {
        Visible = false;
        var back = new StyleBoxFlat { BgColor = new Color(0.1f, 0.12f, 0.14f, 0.92f) };
        back.SetCornerRadiusAll(8);
        back.SetContentMarginAll(16);
        AddThemeStyleboxOverride("panel", back);
        CustomMinimumSize = new Vector2(430, 0);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        AddChild(box);
        _title.AddThemeFontSizeOverride("font_size", 20);
        _known.AddThemeFontSizeOverride("font_size", 16);
        var now = new HBoxContainer();
        _doing.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        now.AddChild(_doing);
        now.AddChild(_stop);
        var buttons = new HBoxContainer();
        foreach (var button in new[] { _cook, _five, _clear })
            buttons.AddChild(button);
        // Without focus, or the space bar would press the last button again.
        foreach (var button in new[] { _switch, _stop, _cook, _five, _clear })
            button.FocusMode = FocusModeEnum.None;
        _switch.Pressed += () => SwitchPressed?.Invoke();
        _stop.Pressed += session.StopMaking;
        _cook.Pressed += () => Cook(1);
        _five.Pressed += () => Cook(5);
        _clear.Pressed += () =>
        {
            _pot.Clear();
            Refresh();
        };
        // Always as tall, so that no button moves away from under the mouse.
        _result.CustomMinimumSize = new Vector2(398, 48);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 210), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var scrollDishes = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 180), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        foreach (var (list, around) in new[] { (_list, scroll), (_dishes, scrollDishes) })
        {
            list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            list.AddThemeConstantOverride("separation", 8);
            around.AddChild(list);
        }
        foreach (var child in new Control[] { _title, _switch, now, _progress, scroll, _result, buttons, _known, scrollDishes })
            box.AddChild(child);
        VisibilityChanged += Refresh;
    }

    private void Cook(int times)
    {
        if (Fire is not { } fire || InPot == 0)
            return;
        if (session.Making == null)
            _onFire = Pot;
        session.Cook(fire.Id, Pot, times);
    }

    /// <param name="now">The clock the session is polled with.</param>
    /// <param name="tick">The current tick of the server.</param>
    public void Update(double now, double delta, double tick)
    {
        _progress.Value = session.MakingProgress(now);
        _wait -= delta;
        if (_wait > 0)
            return;
        _wait = 0.15;
        var me = session.Predicted;
        Fire = me.Frame != 0 || session.Data.Cooking == null || session.Vitals == null ? null : session.Objects.Values
            .Where(o => o.Kind == ObjectKind.Campfire && o.Resting && o.SecondsLeft(tick) > 0f && FireShape.InReach(o.Latest, me.Position)
                && !collision.WallBetween(me.Position + new NVector3(0, Drinking.EyeHeight, 0), o.Latest.Position + FireShape.Seen))
            .MinBy(o => NVector3.DistanceSquared(o.Latest.Position, me.Position));
        if (IsVisibleInTree())
            Refresh();
    }

    private void Refresh()
    {
        if (!IsVisibleInTree() || session.Data.Cooking is not { } rules)
            return;
        // What was used up can't be in the pot any more.
        foreach (var (kind, count) in _pot.ToList())
            if (Math.Min(count, session.Pack.CountOf(kind.Index)) is var left && left < count)
            {
                _pot[kind] = left;
                if (left == 0)
                    _pot.Remove(kind);
            }
        _title.Text = Fire != null ? "Cook on the fire" : "You need a burning fire to cook";
        var making = session.Making;
        bool cooking = making is { } m && m.Item == rules.Makes.Index;
        _doing.Text = making == null ? "Choose what to cook" : cooking ? $"Cooking{(making.Value.Left > 1 ? $", {making.Value.Left} left" : "")}" : "Making something else";
        _stop.Disabled = making == null;

        foreach (var kind in session.Data.Items.Where(i => i.Edible))
        {
            int have = session.Pack.CountOf(kind.Index);
            if (!_rows.TryGetValue(kind, out var row))
            {
                if (have == 0)
                    continue;
                _rows[kind] = row = NewRow(_list, kind.Color, () => Change(kind, -1), "+", () => Change(kind, 1));
            }
            row.Box.Visible = have > 0;
            int used = _pot.GetValueOrDefault(kind);
            row.Name.Text = $"{kind.Name} ({have})";
            row.About.Text = kind.Seasoning ? "brings out what the others can do" : kind.Effect != Effect.None ? $"{Describe(session.Data.FoodOf(new ItemStack(kind.Index, 1)))}, can be {kind.Effect.ToString().ToLowerInvariant()}" : Describe(session.Data.FoodOf(new ItemStack(kind.Index, 1)));
            row.Count!.Text = $"{used}";
            row.Less!.Disabled = used == 0;
            row.More.Disabled = used >= have || InPot >= rules.Most;
        }

        var pot = Pot;
        bool busy = making != null && !(cooking && pot.Count == _onFire.Count && pot.GroupBy(i => i).All(g => g.Count() == _onFire.Count(i => i == g.Key)));
        _cook.Disabled = _five.Disabled = Fire == null || pot.Count == 0 || busy;
        _clear.Disabled = pot.Count == 0;
        var dish = pot.Count > 0 ? rules.DishOf(pot) : null;
        _result.Text = busy && pot.Count > 0 ? "Wait until this is done, or stop it, to cook something else." : pot.Count == 0 ? $"Put in up to {rules.Most} ingredients. Some mixes make something special."
            : dish != null && session.Dishes.Contains(dish.Index) ? $"{dish.Name}: {Describe(rules.Cook(pot))}"
            // Whether it will be anything special is for them to find out.
            : $"You don't know this mix. It gives {(int)MathF.Round(pot.Sum(i => i.Food) * rules.Better)} food or more.";

        _known.Text = $"Dishes you know: {session.Dishes.Count} of {rules.Dishes.Count}";
        foreach (var known in rules.Dishes.Where(d => session.Dishes.Contains(d.Index)))
        {
            if (!_dishRows.TryGetValue(known, out var row))
                _dishRows[known] = row = NewRow(_dishes, known.Color, null, "Put in", () => Choose(known));
            row.Name.Text = known.Name;
            row.About.Text = string.Join(" and ", known.Of.Select(i => i.Name.ToLowerInvariant()))
                + (rules.Cook([.. known.Of]).Effect is not Effect.None and var effect ? $", {effect.ToString().ToLowerInvariant()}" : "");
            row.More.Disabled = known.Of.Any(i => session.Pack.CountOf(i.Index) == 0);
        }
    }

    private void Change(ItemKind kind, int by)
    {
        int count = Math.Clamp(_pot.GetValueOrDefault(kind) + by, 0, session.Pack.CountOf(kind.Index));
        if (by > 0 && InPot >= session.Data.Cooking!.Most)
            return;
        if (count == 0)
            _pot.Remove(kind);
        else
            _pot[kind] = count;
        Refresh();
    }

    /// <summary>One of each. More can be added.</summary>
    private void Choose(Dish dish)
    {
        _pot.Clear();
        foreach (var kind in dish.Of)
            _pot[kind] = 1;
        Refresh();
    }

    /// <summary>A button, for the autopilot: "cook", or the id of an ingredient to add or a dish to put in.</summary>
    public Button? ButtonFor(string what) => what == "cook" ? _cook : _rows.FirstOrDefault(r => r.Key.Id == what).Value?.More
        ?? _dishRows.FirstOrDefault(r => r.Key.Id == what).Value?.More;

    private static Row NewRow(VBoxContainer list, uint rgb, Action? less, string moreText, Action more)
    {
        var box = new HBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        box.AddChild(new ColorRect { Color = new Color(rgb << 8 | 0xFF), CustomMinimumSize = new Vector2(34, 34), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        Label name = new(), about = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        about.AddThemeFontSizeOverride("font_size", 13);
        about.AddThemeColorOverride("font_color", Faint);
        text.AddChild(name);
        text.AddChild(about);
        box.AddChild(text);
        Button Add(string label, Action act)
        {
            var button = new Button { Text = label, FocusMode = FocusModeEnum.None, SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(34, 0) };
            button.Pressed += act;
            box.AddChild(button);
            return button;
        }
        Button? minus = null;
        Label? count = null;
        if (less != null)
        {
            minus = Add("-", less);
            box.AddChild(count = new Label { CustomMinimumSize = new Vector2(20, 0), HorizontalAlignment = HorizontalAlignment.Center, SizeFlagsVertical = SizeFlags.ShrinkCenter });
        }
        var row = new Row(box, name, about, minus, count, Add(moreText, more));
        list.AddChild(box);
        return row;
    }
}
