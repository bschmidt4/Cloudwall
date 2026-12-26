using System;
using System.Collections.Generic;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// The pack window. Drag to move, right-drag to move half, and drag outside to drop. It only ever shows
/// what the server has confirmed.
/// </summary>
public partial class PackView(ClientSession session, QuickBar quickBar, CraftView craft, CookView cook, PeopleView people) : CanvasLayer
{
    private const int Columns = Pack.HandSlots, SlotSize = 92, Gap = 6;

    private sealed record Slot(Panel Panel, ColorRect Color, Label Name, Label Count);

    private readonly PanelContainer _window = new();
    private readonly GridContainer _grid = new() { Columns = Columns };
    private readonly ProgressBar _weight = new() { ShowPercentage = false, CustomMinimumSize = new Vector2(0, 10) };
    private readonly StyleBoxFlat _weightFill = new() { BgColor = new Color(0.45f, 0.8f, 0.3f) };
    private readonly Label _weightText = new(), _hint = new();
    private readonly Label _held = new() { Visible = false };
    private readonly List<Slot> _slots = [];
    private int _from = -1, _count;
    private bool _letThrough;
    private ItemStack _dragged;

    private const string Help = "Drag to move, right-drag for half, right-click food to eat it, shift-click to move to or from a chest, drag outside to drop. Keys 1 to 8 hold what is in the top row.";
    private bool _cooking;

    private void Show(bool cooking)
    {
        _cooking = cooking;
        Refresh();
    }

    private readonly PanelContainer _chestWindow = new() { Visible = false };
    private readonly GridContainer _chestGrid = new() { Columns = 4 };
    private readonly List<Slot> _chestSlots = [];
    /// <summary>Whether what is being dragged came from the chest.</summary>
    private bool _fromChest;

    public PackView() : this(null!, null!, null!, null!, null!) { }

    /// <summary>Whether it was opened to look into a chest.</summary>
    public bool ForChest { get; private set; }

    public override void _Ready()
    {
        Visible = false;
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(center);
        var both = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        both.AddThemeConstantOverride("separation", 14);
        center.AddChild(both);
        both.AddChild(_chestWindow);
        var left = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        left.AddThemeConstantOverride("separation", 14);
        left.AddChild(_window);
        left.AddChild(people);
        both.AddChild(left);
        both.AddChild(craft);
        both.AddChild(cook);
        craft.SwitchPressed += () => Show(cooking: true);
        cook.SwitchPressed += () => Show(cooking: false);
        var back = new StyleBoxFlat { BgColor = new Color(0.1f, 0.12f, 0.14f, 0.92f) };
        back.SetCornerRadiusAll(8);
        _window.AddThemeStyleboxOverride("panel", back);
        var chestBack = (StyleBoxFlat)back.Duplicate();
        chestBack.SetContentMarginAll(16);
        _chestWindow.AddThemeStyleboxOverride("panel", chestBack);
        var chestBox = new VBoxContainer();
        chestBox.AddThemeConstantOverride("separation", 10);
        chestBox.AddChild(new Label { Text = "In the chest" });
        _chestGrid.AddThemeConstantOverride("h_separation", Gap);
        _chestGrid.AddThemeConstantOverride("v_separation", Gap);
        chestBox.AddChild(_chestGrid);
        _chestWindow.AddChild(chestBox);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        var margin = new MarginContainer();
        foreach (string side in new[] { "left", "right", "top", "bottom" })
            margin.AddThemeConstantOverride("margin_" + side, 16);
        margin.AddChild(box);
        _window.AddChild(margin);
        _grid.AddThemeConstantOverride("h_separation", Gap);
        _grid.AddThemeConstantOverride("v_separation", Gap);
        _weight.AddThemeStyleboxOverride("fill", _weightFill);
        _hint.Text = Help;
        _hint.CustomMinimumSize = new Vector2(0, 52);
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.6f));
        foreach (var child in new Control[] { _grid, _weight, _weightText, _hint })
            box.AddChild(child);
        AddChild(_held);
        session.PackChanged += Refresh;
        session.ChestChanged += Refresh;
        Refresh();
    }

    public override void _ExitTree()
    {
        session.PackChanged -= Refresh;
        session.ChestChanged -= Refresh;
    }

    /// <param name="cooking">Whether to show what can be cooked, rather than what can be made.</param>
    public void Toggle(bool cooking)
    {
        Visible = !Visible;
        _letThrough = false;
        ForChest = Visible && session.Chest != null;
        _cooking = cooking;
        Release();
        Refresh();
    }

    private void Release()
    {
        _from = -1;
        _held.Visible = false;
    }

    private void Refresh()
    {
        // There is only room for one of them beside the pack.
        _chestWindow.Visible = session.Chest != null;
        craft.Visible = session.Chest == null && !_cooking;
        cook.Visible = session.Chest == null && _cooking;
        if (!Visible)
            return;
        var pack = session.Pack;
        Fill(_slots, _grid, pack);
        if (session.Chest is { } chest)
            Fill(_chestSlots, _chestGrid, chest);
        var rules = session.Data.Pack;
        _weight.MaxValue = rules.MaxGrams;
        _weight.Value = pack.Grams;
        _weightFill.BgColor = pack.Grams > rules.ComfortGrams ? new Color(0.9f, 0.55f, 0.2f) : new Color(0.45f, 0.8f, 0.3f);
        _weightText.Text = $"{pack.Grams / 1000f:0.0} of {rules.MaxGrams / 1000f:0} kg" +
            (pack.Slow > 0 ? $", {pack.Slow}% slower" : $", slows you above {rules.ComfortGrams / 1000f:0} kg");
        // What was being dragged may be gone, or something else may have taken its place.
        var source = _fromChest ? session.Chest : pack;
        if (_from >= 0 && (source == null || _from >= source.Slots.Count || source.Slots[_from] is var now && (now.Empty || !now.Same(_dragged))))
            Release();
    }

    private void Fill(List<Slot> slots, GridContainer grid, Pack pack)
    {
        while (slots.Count < pack.Slots.Count)
            slots.Add(NewSlot(grid));
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            slot.Panel.Visible = i < pack.Slots.Count;
            var stack = i < pack.Slots.Count ? pack.Slots[i] : default;
            slot.Color.Visible = !stack.Empty;
            if (stack.Empty)
            {
                slot.Name.Text = slot.Count.Text = "";
                continue;
            }
            var kind = session.Data.Items[stack.Item];
            slot.Color.Color = new Color(session.Data.ColorOf(stack) << 8 | 0xFF);
            slot.Name.Text = session.Data.NameOf(stack);
            slot.Count.Text = kind.Uses > 0 ? $"{100 - 100 * stack.Wear / kind.Uses}%" : stack.Count > 1 ? $"{stack.Count}" : "";
        }
    }

    private Slot NewSlot(GridContainer grid)
    {
        var panel = new Panel { CustomMinimumSize = new Vector2(SlotSize, SlotSize), MouseFilter = Control.MouseFilterEnum.Ignore };
        var color = new ColorRect { Position = new Vector2(20, 8), Size = new Vector2(SlotSize - 40, 36), MouseFilter = Control.MouseFilterEnum.Ignore };
        var name = new Label
        {
            Position = new Vector2(2, 46), Size = new Vector2(SlotSize - 4, 40), HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        name.AddThemeFontSizeOverride("font_size", 13);
        var count = new Label { Position = new Vector2(4, 4), Size = new Vector2(SlotSize - 10, 20), HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var child in new Control[] { color, name, count })
            panel.AddChild(child);
        grid.AddChild(panel);
        return new Slot(panel, color, name, count);
    }

    /// <summary>The slot at a place on the screen, in the window or in the bar below it, which shows the same top row.</summary>
    private (bool Chest, int Slot) SlotAt(Vector2 at) => _chestWindow.IsVisibleInTree() && _chestWindow.GetGlobalRect().HasPoint(at)
        ? (true, _chestSlots.FindIndex(s => s.Panel.Visible && s.Panel.GetGlobalRect().HasPoint(at))) : (false, PackSlotAt(at));

    private int PackSlotAt(Vector2 at) => _slots.FindIndex(s => s.Panel.Visible && s.Panel.GetGlobalRect().HasPoint(at)) is >= 0 and var slot ? slot
        : _window.GetGlobalRect().HasPoint(at) ? -1 : quickBar.SlotAt(at);

    /// <summary>Parts of the window with buttons of their own.</summary>
    private bool HasButtons(Vector2 at) => (cook.IsVisibleInTree() && cook.GetGlobalRect().HasPoint(at)) || (craft.IsVisibleInTree() && craft.GetGlobalRect().HasPoint(at)) || (people.IsVisibleInTree() && people.GetGlobalRect().HasPoint(at));

    /// <summary>Moves a whole stack across, onto the same kind if there is any, and otherwise to the first free place.</summary>
    private void MoveAcross(bool fromChest, int slot, in ItemStack stack)
    {
        if (session.Chest is not { } chest)
            return;
        var to = (fromChest ? session.Pack : chest).Slots;
        int best = -1;
        for (int i = to.Count - 1; i >= 0; i--)
            if (to[i].Empty && (best < 0 || to[best].Empty))
                best = i;
            else if (!to[i].Empty && to[i].Same(stack) && to[i].Count < session.Data.Items[stack.Item].Stack)
                best = i;
        if (best >= 0)
            session.MoveInChest(fromChest, slot, !fromChest, best, stack.Count);
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible)
            return;
        if (e is InputEventMouseMotion motion)
        {
            _held.Position = motion.Position + new Vector2(14, 10);
            var (chest, over) = SlotAt(motion.Position);
            _hint.Text = over >= 0 && (chest ? session.Chest : session.Pack) is { } shown && over < shown.Slots.Count && session.Data.FoodOf(shown.Slots[over]) is { Edible: true } food
                ? $"{session.Data.NameOf(shown.Slots[over])}: {CookView.Describe(food)}. {(chest ? "Shift-click to take it." : "Right-click to eat it.")}" : Help;
            return;
        }
        if (e is not InputEventMouseButton button)
            return;
        // What can be made has buttons of its own.
        // A button must also hear of the release, wherever that happens.
        if (button.Pressed ? _from < 0 && HasButtons(button.Position) : _letThrough)
        {
            _letThrough = button.Pressed;
            return;
        }
        // Clicks here must not also attack, dig or take hold of the mouse.
        GetViewport().SetInputAsHandled();
        if (button.ButtonIndex is not (MouseButton.Left or MouseButton.Right))
            return;
        if (button.Pressed)
        {
            var (inChest, slot) = SlotAt(button.Position);
            if (_from >= 0 || slot < 0 || (inChest ? session.Chest : session.Pack)?.Slots[slot] is not { Empty: false } stack)
                return;
            if (button.ShiftPressed)
            {
                MoveAcross(inChest, slot, stack);
                return;
            }
            (_fromChest, _from) = (inChest, slot);
            _dragged = stack;
            _count = button.ButtonIndex == MouseButton.Left ? stack.Count : (stack.Count + 1) / 2;
            _held.Text = $"{_count} {session.Data.NameOf(stack)}";
            _held.Position = button.Position + new Vector2(14, 10);
            _held.Visible = true;
        }
        else if (_from >= 0)
        {
            var (toChest, to) = SlotAt(button.Position);
            int count = Math.Min(_count, (_fromChest ? session.Chest! : session.Pack).Slots[_from].Count);
            if (to == _from && !_fromChest && !toChest && button.ButtonIndex == MouseButton.Right && session.Data.FoodOf(session.Pack.Slots[to]).Edible)
                session.Eat(to);
            else if (to >= 0 && (_fromChest || toChest))
                session.MoveInChest(_fromChest, _from, toChest, to, count);
            else if (to >= 0)
                session.MoveItem(_from, to, count);
            else if (!_fromChest && !toChest && !_window.GetGlobalRect().HasPoint(button.Position) && !HasButtons(button.Position) && !quickBar.GetGlobalRect().HasPoint(button.Position))
                session.DropItem(_from, count);
            Release();
        }
    }
}
