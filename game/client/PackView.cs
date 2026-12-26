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
public partial class PackView(ClientSession session, QuickBar quickBar, CraftView craft) : CanvasLayer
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

    public PackView() : this(null!, null!, null!) { }

    public override void _Ready()
    {
        Visible = false;
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(center);
        var both = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        both.AddThemeConstantOverride("separation", 14);
        center.AddChild(both);
        both.AddChild(_window);
        both.AddChild(craft);
        var back = new StyleBoxFlat { BgColor = new Color(0.1f, 0.12f, 0.14f, 0.92f) };
        back.SetCornerRadiusAll(8);
        _window.AddThemeStyleboxOverride("panel", back);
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
        _hint.Text = "Drag to move, right-drag for half, drag outside to drop. Keys 1 to 8 hold what is in the top row.";
        _hint.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.6f));
        foreach (var child in new Control[] { _grid, _weight, _weightText, _hint })
            box.AddChild(child);
        AddChild(_held);
        session.PackChanged += Refresh;
        Refresh();
    }

    public override void _ExitTree() => session.PackChanged -= Refresh;

    public void Toggle()
    {
        Visible = !Visible;
        _letThrough = false;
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
        if (!Visible)
            return;
        var pack = session.Pack;
        while (_slots.Count < pack.Slots.Count)
            _slots.Add(NewSlot());
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            slot.Panel.Visible = i < pack.Slots.Count;
            var stack = i < pack.Slots.Count ? pack.Slots[i] : default;
            slot.Color.Visible = !stack.Empty;
            if (stack.Empty)
            {
                slot.Name.Text = slot.Count.Text = "";
                continue;
            }
            var kind = session.Data.Items[stack.Item];
            slot.Color.Color = new Color(kind.Color << 8 | 0xFF);
            slot.Name.Text = kind.Name;
            slot.Count.Text = kind.Uses > 0 ? $"{100 - 100 * stack.Wear / kind.Uses}%" : stack.Count > 1 ? $"{stack.Count}" : "";
        }
        var rules = session.Data.Pack;
        _weight.MaxValue = rules.MaxGrams;
        _weight.Value = pack.Grams;
        _weightFill.BgColor = pack.Grams > rules.ComfortGrams ? new Color(0.9f, 0.55f, 0.2f) : new Color(0.45f, 0.8f, 0.3f);
        _weightText.Text = $"{pack.Grams / 1000f:0.0} of {rules.MaxGrams / 1000f:0} kg" +
            (pack.Slow > 0 ? $", {pack.Slow}% slower" : $", slows you above {rules.ComfortGrams / 1000f:0} kg");
        // What was being dragged may be gone, or something else may have taken its place.
        if (_from >= 0 && (_from >= pack.Slots.Count || pack.Slots[_from] is var now && (now.Empty || now.Item != _dragged.Item || now.Wear != _dragged.Wear)))
            Release();
    }

    private Slot NewSlot()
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
        _grid.AddChild(panel);
        return new Slot(panel, color, name, count);
    }

    /// <summary>The slot at a place on the screen, in the window or in the bar below it, which shows the same top row.</summary>
    private int SlotAt(Vector2 at) => _slots.FindIndex(s => s.Panel.Visible && s.Panel.GetGlobalRect().HasPoint(at)) is >= 0 and var slot ? slot
        : _window.GetGlobalRect().HasPoint(at) ? -1 : quickBar.SlotAt(at);

    public override void _Input(InputEvent e)
    {
        if (!Visible)
            return;
        if (e is InputEventMouseMotion motion)
        {
            _held.Position = motion.Position + new Vector2(14, 10);
            return;
        }
        if (e is not InputEventMouseButton button)
            return;
        // What can be made has buttons of its own.
        // A button must also hear of the release, wherever that happens.
        if (button.Pressed ? _from < 0 && craft.GetGlobalRect().HasPoint(button.Position) : _letThrough)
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
            int slot = SlotAt(button.Position);
            if (_from >= 0 || slot < 0 || session.Pack.Slots[slot] is not { Empty: false } stack)
                return;
            _from = slot;
            _dragged = stack;
            _count = button.ButtonIndex == MouseButton.Left ? stack.Count : (stack.Count + 1) / 2;
            _held.Text = $"{_count} {session.Data.Items[stack.Item].Name}";
            _held.Position = button.Position + new Vector2(14, 10);
            _held.Visible = true;
        }
        else if (_from >= 0)
        {
            int to = SlotAt(button.Position), count = Math.Min(_count, session.Pack.Slots[_from].Count);
            if (to >= 0)
                session.MoveItem(_from, to, count);
            else if (!_window.GetGlobalRect().HasPoint(button.Position) && !craft.GetGlobalRect().HasPoint(button.Position) && !quickBar.GetGlobalRect().HasPoint(button.Position))
                session.DropItem(_from, count);
            Release();
        }
    }
}
