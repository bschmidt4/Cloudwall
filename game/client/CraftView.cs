using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>What the player can make and repair, beside the pack. Rows are kept and updated, so that a click is never lost.</summary>
public partial class CraftView(ClientSession session) : PanelContainer
{
    private static readonly Color Enough = Skin.Bright with { A = 0.7f }, Short = new(1f, 0.45f, 0.36f);

    private sealed record Row(Control Box, ItemPicture Picture, Label Name, Label Needs, Button One, Button? Five);

    private readonly Label _title = new(), _doing = new(), _hint = new();
    private readonly ProgressBar _progress = new() { ShowPercentage = false, MaxValue = 1, CustomMinimumSize = new Vector2(0, 10) };
    private readonly Button _stop = new() { Text = "Stop", FocusMode = FocusModeEnum.None };
    private readonly VBoxContainer _list = new();
    private readonly List<Row> _recipes = [];
    private readonly Dictionary<int, Row> _repairs = [];
    /// <summary>What is being made. Its place stays free otherwise, so that nothing moves away from under the mouse.</summary>
    private Control _now = null!;
    private double _wait;
    private (bool Bench, bool Fire)? _sortedFor;
    private bool _atFire;

    public CraftView() : this(null!) { }

    /// <summary>Whether there is a burning fire, which some things need.</summary>
    public bool AtFire { set => _atFire = value; }

    /// <summary>The bench the player stands at, or null.</summary>
    public RemoteObject? Bench { get; private set; }

    public override void _Ready()
    {
        Skin.Glass(this);
        CustomMinimumSize = new Vector2(430, 0);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        AddChild(box);
        Skin.Head(_title, 19);
        var now = new HBoxContainer();
        _doing.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        now.AddChild(_doing);
        now.AddChild(_stop);
        _stop.Pressed += session.StopMaking;
        _progress.CustomMinimumSize = new Vector2(0, 6);
        _now = now;
        _hint.AddThemeFontSizeOverride("font_size", 15);
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.AddThemeColorOverride("font_color", Skin.Bright with { A = 0.75f });
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 430), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _list.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_list);
        foreach (var child in new Control[] { _title, now, _progress, scroll, _hint })
            box.AddChild(child);
    }

    /// <summary>Keeps track of the bench, and shows the latest while open.</summary>
    /// <param name="now">The clock the session is polled with.</param>
    public void Update(double now, double delta)
    {
        _progress.Value = session.MakingProgress(now);
        _wait -= delta;
        if (_wait > 0)
            return;
        _wait = 0.15;
        var me = session.Predicted;
        Bench = me.Frame != 0 ? null : session.Objects.Values
            .Where(o => o.Kind == ObjectKind.Bench && o.Resting && BenchShape.InReach(o.Latest, me.Position))
            .MinBy(o => NVector3.DistanceSquared(o.Latest.Position, me.Position));
        if (IsVisibleInTree())
            Refresh();
    }

    /// <summary>What the player is making, for when this is closed.</summary>
    public string Doing(double now) => session.Making is not { } m ? ""
        : m.Recipe == null && session.Data.Ballista is { } ropes && m.Item == ropes.Aims.Ball.Index && m.Ticks == 2 * ropes.CutTicks ? $"Pulling the bolt out {100 * session.MakingProgress(now):0}%"
        : m.Recipe == null && session.Data.Ballista is { } cuts && m.Item == cuts.Aims.Ball.Index && m.Ticks == cuts.CutTicks ? $"Cutting the rope {100 * session.MakingProgress(now):0}%"
        : $"{(m.Recipe != null ? "Making" : m.Item == session.Data.Cooking?.Makes.Index ? "Cooking" : session.Data.IsBall(session.Data.Items[m.Item]) ? "Loading" : "Repairing")} {session.Data.Items[m.Item].Name.ToLowerInvariant()}{(m.Left > 1 ? $" ({m.Left} left)" : "")} {100 * session.MakingProgress(now):0}%";

    private int Have(ItemKind kind)
    {
        if (!kind.Large || session.God)
            return session.Pack.CountOf(kind.Index);
        int count = session.Shoulder == kind.Index ? 1 : 0;
        if (Bench is not { } bench)
            return count;
        foreach (var o in session.Objects.Values)
            if (o.Resting && NVector3.Distance(o.Latest.Position, bench.Latest.Position) < Crafting.SupplyReach)
                count += o.Kind == ObjectKind.Log ? (kind == session.Data.Gathering?.Log ? 1 : 0)
                    : o.Kind == ObjectKind.Drop ? (!o.Items.Empty && o.Items.Item == kind.Index ? 1 : 0)
                    : o.Cargo.Where(c => c.Item == kind.Index).Sum(c => c.Count);
        return count;
    }

    private bool Fill(Label label, IReadOnlyList<(ItemKind Kind, int Count)> needs, string before = "")
    {
        bool enough = needs.All(n => Have(n.Kind) >= n.Count);
        label.Text = before + string.Join("   ", needs.Select(n => $"{n.Kind.Name} {Have(n.Kind)}/{n.Count}"));
        label.AddThemeColorOverride("font_color", enough ? Enough : Short);
        return enough;
    }

    private void Refresh()
    {
        _title.Text = session.God ? "Make anything" : Bench != null ? "Make at the workbench" : "Make by hand";
        var making = session.Making;
        _doing.Text = making != null ? Doing(0).Split(" 0%")[0] : "Not making anything";
        _stop.Disabled = making == null;
        _now.Modulate = _progress.Modulate = Colors.White with { A = making == null ? 0.45f : 1f };
        var recipes = session.Data.Recipes;
        while (_recipes.Count < recipes.Count)
        {
            var recipe = recipes[_recipes.Count];
            _recipes.Add(NewRow(recipe.Makes, () => session.Craft(recipe, 1), recipe.Makes.Stands != null ? null : () => session.Craft(recipe, 5)));
        }
        int hidden = 0;
        foreach (var recipe in recipes)
        {
            var row = _recipes[recipe.Index];
            row.Box.Visible = recipe.KnownTo(session.Known);
            hidden += row.Box.Visible ? 0 : 1;
            if (!row.Box.Visible)
                continue;
            row.Name.Text = (recipe.Count > 1 ? $"{recipe.Count} " : "") + recipe.Makes.Name;
            bool enough = Fill(row.Needs, recipe.Needs, session.God ? "" : recipe.AtBench && Bench == null ? "At a workbench:   " : recipe.AtFire && !_atFire ? "At a burning fire:   " : "");
            row.One.Disabled = !enough || !Here(recipe) || (making != null && making.Value.Recipe != recipe);
            if (row.Five != null)
                row.Five.Disabled = row.One.Disabled;
        }
        for (int i = 0; i < session.Pack.Slots.Count; i++)
        {
            var cost = Crafting.RepairCost(session.Data, session.Pack.Slots[i]);
            if (!_repairs.TryGetValue(i, out var row))
            {
                if (cost.Count == 0)
                    continue;
                int slot = i;
                _repairs[i] = row = NewRow(session.Pack.KindIn(i)!, () => session.Repair(slot), null, "Repair");
            }
            row.Box.Visible = cost.Count > 0;
            if (cost.Count == 0)
                continue;
            var tool = session.Pack.Slots[i];
            var kind = session.Data.KindOf(tool);
            row.Picture.Show(kind, kind.Color);
            row.Name.Text = $"{kind.Name}, {100 - 100 * tool.Wear / kind.Uses}% left";
            row.One.Disabled = !Fill(row.Needs, cost, Bench == null && !session.God ? "At a workbench:   " : "") || Bench == null && !session.God || making != null;
        }
        Sort();
        _hint.Text = hidden > 0 ? "Pick up new materials to find out what else can be made." : "";
    }

    private bool Here(Recipe recipe) => session.God || (recipe.AtBench ? Bench != null : !recipe.AtFire || _atFire);

    /// <summary>What a bench or fire is for comes first at one. Only when arriving or leaving, so that nothing moves away from under the mouse.</summary>
    private void Sort()
    {
        bool atBench = Bench != null;
        if (_sortedFor == (atBench, _atFire))
            return;
        _sortedFor = (atBench, _atFire);
        var recipes = session.Data.Recipes;
        var rows = recipes.OrderBy(r => !Here(r) ? 2 : r.AtBench || r.AtFire ? 0 : 1).Select(r => _recipes[r.Index].Box);
        rows = atBench ? _repairs.Values.Select(r => r.Box).Concat(rows) : rows.Concat(_repairs.Values.Select(r => r.Box));
        int i = 0;
        foreach (var row in rows.ToList())
            _list.MoveChild(row, i++);
    }

    /// <summary>What can't be made right now, and the button of everything else. For the automated check.</summary>
    public (List<string> Barred, Action<Recipe> Press) Offers()
    {
        Refresh();
        return ([.. session.Data.Recipes.Where(r => !_recipes[r.Index].Box.Visible || _recipes[r.Index].One.Disabled).Select(r => r.Makes.Name)], r => _recipes[r.Index].One.EmitSignal(BaseButton.SignalName.Pressed));
    }

    /// <summary>Where the button for making something is on the screen, for the autopilot.</summary>
    public Vector2 ButtonFor(Recipe recipe) => _recipes[recipe.Index].One.GetGlobalRect().GetCenter();

    private Row NewRow(ItemKind kind, Action one, Action? five, string verb = "Make")
    {
        var box = new HBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        var picture = new ItemPicture { CustomMinimumSize = new Vector2(44, 44), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        picture.Show(kind, kind.Color);
        box.AddChild(picture);
        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        Label name = new(), needs = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        needs.AddThemeFontSizeOverride("font_size", 13);
        text.AddChild(name);
        text.AddChild(needs);
        box.AddChild(text);
        // Without focus, or the space bar would press the last button again.
        Button Add(string label, Action act)
        {
            var button = new Button { Text = label, FocusMode = FocusModeEnum.None, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            button.AddThemeFontSizeOverride("font_size", 15);
            button.Pressed += act;
            box.AddChild(button);
            return button;
        }
        var row = new Row(box, picture, name, needs, Add(verb, one), five == null ? null : Add("x5", five));
        _list.AddChild(box);
        return row;
    }
}
