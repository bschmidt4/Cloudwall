using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// The pack window. Drag to move, right-drag to move half, and drag outside to drop. It only ever shows
/// what the server has confirmed.
/// </summary>
public partial class PackView(ClientSession session, QuickBar quickBar, CraftView craft, PeopleView people, ClanView clan, TradeView trade) : CanvasLayer
{
    private const int Columns = Pack.HandSlots, SlotSize = 92, Gap = 6;

    private sealed record Slot(Panel Panel, ItemPicture Picture, Label Name, Label Count);

    private readonly PanelContainer _window = new();
    private readonly GridContainer _grid = new() { Columns = Columns };
    private readonly ProgressBar _weight = new() { ShowPercentage = false, CustomMinimumSize = new Vector2(0, 10) };
    private readonly StyleBoxTexture _weightFill = Skin.Fill();
    private readonly Label _weightText = new(), _powers = new(), _hint = new(), _what = new();
    public static readonly Color RelicColor = new(1f, 0.85f, 0.4f);
    private readonly Label _held = new() { Visible = false };
    private readonly ItemPicture _heldPicture = new() { Position = new Vector2(-52, -14), Size = new Vector2(56, 56) };
    /// <summary>The slot under the mouse, which is brighter.</summary>
    private Panel? _over;
    private readonly List<Slot> _slots = [];
    private readonly GridContainer _wornGrid = new() { Columns = Pack.WornSlots };
    private readonly List<Slot> _worn = [];
    private int _from = -1, _count;
    private bool _letThrough;
    private ItemStack _dragged;

    private const string Help = "Drag to move, right-drag for half, right-click to eat, drink, wear or take in something, shift-click to move to or from a chest, drag outside to drop. Keys 1 to 8 hold what is in the top row.";
    private const string NoRoom = "There is no room in your pack to take it off.";

    /// <summary>What to write in the corner of a slot: how many there are, how good a tool still is, or how full a flask.</summary>
    public static string Amount(ItemKind kind, in ItemStack stack) => kind.Uses > 0 ? $"{100 - 100 * stack.Wear / kind.Uses}%"
        : kind.Holds > 0 ? $"{kind.Holds - stack.Wear}/{kind.Holds}" : stack.Count > 1 ? $"x{stack.Count}" : "";

    /// <summary>What a right-click on something in the pack does, or "" for nothing.</summary>
    public string Use(int slot, bool really)
    {
        var pack = session.Pack;
        if (slot < 0 || slot >= pack.All.Count || pack.All[slot] is not { Empty: false } stack)
            return "";
        var kind = session.Data.KindOf(stack);
        if (slot >= pack.Slots.Count)
        {
            if (really && !session.TakeOff(kind.Worn))
                _hint.Text = NoRoom;
            return "take it off";
        }
        if (kind.Worn != WornOn.None)
        {
            if (really)
                session.Wear(slot);
            return "wear it";
        }
        if (kind.Grants is { } power)
        {
            if (!session.Gains(power))
                return "";
            if (really)
                session.Absorb(slot);
            return "take it in";
        }
        if (!session.Data.FoodOf(stack).Edible)
            return "";
        if (really)
            session.Eat(slot);
        return kind.Holds > 0 ? "drink" : "eat it";
    }

    /// <summary>What there is to know about something, or "".</summary>
    private string About(in ItemStack stack)
    {
        string about = Use(stack);
        if (!stack.Empty && session.Data.KindOf(stack) is { } kind)
            foreach (var also in new[] { kind.Filters ? "keeps poison air out" : "", kind.Dry ? "keeps the rain off" : "", kind.Hides > 0f ? "hides you from animals" : "", kind.Armor > 0f && kind.Shade > 0f ? "keeps the heat away" : "" })
                about += also == "" ? "" : about == "" ? also : $", {also}";
        return about;
    }

    private string Use(in ItemStack stack)
    {
        if (stack.Empty)
            return "";
        var kind = session.Data.KindOf(stack);
        return kind.Vessel is { } vessel ? $"take it in hand and press E at a campfire to cook. Holds {vessel.Most} ingredients{(vessel.Sips > 0 ? " and water" : ". Quick, but things burn easily in it")}"
            : kind.Grants is { } power ? session.Gains(power) ? $"{Doing(power)} {Gain(session.Powers[power] + 1) - Gain(session.Powers[power]):0.#}% more, for good" : "you have taken in all that can help you"
            : kind.Holds > 0 ? stack.Wear >= kind.Holds ? "empty. Press E beside water to fill it" : $"water for {kind.Holds - stack.Wear} {(kind.Holds - stack.Wear == 1 ? "drink" : "drinks")}"
            : kind.Weapon is { } w ? $"does {w.Damage}, reaches {w.Reach:0.#} m{(w.TwoHanded ? ", takes both hands" : "")}. Click to strike, hold for a heavy one, right-click to guard"
            : kind.Bow is { Gun: true } g ? $"does {g.Damage} up to {g.Range:0} meters away, and less beyond. Hold to aim, let go to fire, right-click to lower it"
            : kind.Spell is { } spell ? $"click to {MagicField.Describe(spell)}. Costs {spell.Cost}% of your breath"
            : kind.Grapple > 0 ? $"click to throw its hook at anything solid up to {kind.Grapple} m away, and hold to be pulled there"
            : kind.Loads is { } load ? $"takes one {load.Powder.Name.ToLowerInvariant()} and one {load.Ball.Name.ToLowerInvariant()} to load. Click with it in hand"
            : kind.Bow is { } b ? $"does {b.Damage} and what the arrow does. Hold to draw it, let go to shoot, right-click to lower it"
            : kind.Arrow is { } arrow ? $"does {arrow.Damage} more than the bow alone{(arrow.Poison > 0 ? $", and {arrow.Poison} by poison" : "")}"
            : kind.Worn == WornOn.Arm ? "right-click to guard behind it" + (stack.Traits != Trait.None ? $". Lasts {kind.Uses} blows and weighs {kind.Grams / 1000f:0.#} kg" : "") : kind.Armor > 0f ? $"takes away {kind.Armor * 100f:0}% of every blow{(kind.Warmth > 0.5f ? " and keeps the cold away" : kind.Warmth > 0f ? " and a little of the cold" : "")}"
            : kind.Glide > 0f ? $"glides {kind.Glide:0.#} m for each one it sinks, and lasts {kind.Uses} flights"
            : kind.Warmth > 0f ? "keeps the cold away" : kind.Shade > 0f ? "keeps the heat away"
            : session.Data.FoodOf(stack) is { Edible: true } food ? FireView.Describe(food) : "";
    }

    /// <summary>How many percent better someone is with this many essences.</summary>
    public float Gain(int count) => 100f * (session.Data.Powers?.After(count) ?? 0f);

    private static string Doing(Power power) => power switch
    {
        Power.Health => "gives you health,", Power.Stamina => "gives you stamina,", Power.Running => "lets you run faster,",
        Power.Gliding => "lets you glide further,", _ => "lets you carry more,",
    };

    private readonly PanelContainer _chestWindow = new() { Visible = false };
    private readonly Label _chestTitle = new();
    private readonly GridContainer _chestGrid = new() { Columns = 4 };
    private readonly List<Slot> _chestSlots = [];
    /// <summary>Whether what is being dragged came from the chest.</summary>
    private bool _fromChest;

    public PackView() : this(null!, null!, null!, null!, null!, null!) { }

    /// <summary>Whether it was opened to look into a chest.</summary>
    public bool ForChest { get; private set; }
    /// <summary>Whether it was opened to deal with a trader.</summary>
    public bool ForTrade { get; private set; }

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
        // Side by side, or they would reach down to the quick bar.
        var below = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        below.AddThemeConstantOverride("separation", 14);
        below.AddChild(clan);
        below.AddChild(people);
        left.AddChild(below);
        both.AddChild(left);
        both.AddChild(craft);
        both.AddChild(trade);
        Skin.Glass(_window, 4f);
        Skin.Glass(_chestWindow);
        Skin.Head(_chestTitle, 17);
        var chestBox = new VBoxContainer();
        chestBox.AddThemeConstantOverride("separation", 10);
        chestBox.AddChild(_chestTitle);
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
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.AddThemeColorOverride("font_color", Skin.Bright with { A = 0.75f });
        _hint.AddThemeFontSizeOverride("font_size", 14);
        _hint.AddThemeConstantOverride("line_spacing", -2);
        // As in a book: what one points at has its name on a line, and below it what there is to know.
        Skin.Head(_what, 17);
        _what.CustomMinimumSize = new Vector2(0, 32);
        var top = new HBoxContainer();
        var title = new Label { Text = "Pack", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        Skin.Head(title, 19);
        title.RemoveThemeStyleboxOverride("normal");
        top.AddChild(title);
        top.AddChild(_weightText);
        _weight.CustomMinimumSize = new Vector2(0, 6);
        Skin.Chip(_held, Colors.White);
        _held.AddChild(_heldPicture);
        _wornGrid.AddThemeConstantOverride("h_separation", Gap);
        var worn = new HBoxContainer();
        worn.AddThemeConstantOverride("separation", 14);
        worn.AddChild(_wornGrid);
        var about = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        about.AddChild(_what);
        about.AddChild(_hint);
        worn.AddChild(about);
        _powers.AddThemeColorOverride("font_color", RelicColor);
        foreach (var child in new Control[] { top, _weight, _grid, worn, _powers })
            box.AddChild(child);
        AddChild(_held);
        session.PackChanged += Refresh;
        session.PowersChanged += Refresh;
        session.ChestChanged += Refresh;
        session.WaresChanged += Refresh;
        Refresh();
    }

    public override void _ExitTree()
    {
        session.PackChanged -= Refresh;
        session.PowersChanged -= Refresh;
        session.ChestChanged -= Refresh;
        session.WaresChanged -= Refresh;
    }

    public void Toggle()
    {
        Visible = !Visible;
        _letThrough = false;
        ForChest = Visible && session.Chest != null;
        ForTrade = Visible && session.Wares != null;
        Release();
        Refresh();
    }

    private void Light(Panel? now)
    {
        if (now == _over)
            return;
        _over?.AddThemeStyleboxOverride("panel", Skin.Slot(false));
        (_over = now)?.AddThemeStyleboxOverride("panel", Skin.Slot(true));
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
        _chestTitle.Text = session.FindPiece(session.ChestId)?.Piece.Shape == PieceShape.Engine ? "In the engine" : "In the chest";
        trade.Visible = session.Chest == null && session.Wares != null;
        craft.Visible = session.Chest == null && session.Wares == null;
        if (!Visible)
            return;
        var pack = session.Pack;
        Fill(_slots, _grid, pack.Slots);
        Fill(_worn, _wornGrid, pack.Worn);
        for (int i = 0; i < _worn.Count; i++)
            if (pack.Worn[i].Empty)
                _worn[i].Name.Text = $"{(WornOn)(i + 1)}";
        if (session.Chest is { } chest)
            Fill(_chestSlots, _chestGrid, chest.Slots);
        _weight.MaxValue = pack.MaxGrams;
        _weight.Value = pack.Grams;
        _weightFill.ModulateColor = pack.Grams > pack.ComfortGrams ? Skin.Bad : Skin.Good;
        _weightText.Text = $"{pack.Grams / 1000f:0.0} of {pack.MaxGrams / 1000f:0} kg" +
            (pack.Slow > 0 ? $", {pack.Slow}% slower" : $", slows you above {pack.ComfortGrams / 1000f:0} kg");
        var powers = Enum.GetValues<Power>().Where(p => session.Powers[p] > 0).Select(p => $"{p.ToString().ToLowerInvariant()} +{Gain(session.Powers[p]):0.#}%").ToList();
        _powers.Visible = powers.Count > 0;
        _powers.Text = $"From essences: {string.Join(", ", powers)}";
        // What was being dragged may be gone, or something else may have taken its place.
        var source = _fromChest ? session.Chest : pack;
        if (_from >= 0 && (source == null || _from >= source.All.Count || source.All[_from] is var now && (now.Empty || !now.Same(_dragged))))
            Release();
    }

    private void Fill(List<Slot> slots, GridContainer grid, IReadOnlyList<ItemStack> stacks)
    {
        while (slots.Count < stacks.Count)
            slots.Add(NewSlot(grid));
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            slot.Panel.Visible = i < stacks.Count;
            var stack = i < stacks.Count ? stacks[i] : default;
            slot.Picture.Visible = !stack.Empty;
            if (stack.Empty)
            {
                slot.Name.Text = slot.Count.Text = "";
                slot.Name.Visible = true;
                slot.Name.Modulate = Colors.White;
                continue;
            }
            var kind = session.Data.KindOf(stack);
            slot.Name.Modulate = stack.Traits == Trait.None ? Colors.White : RelicColor;
            slot.Picture.Show(kind, session.Data.ColorOf(stack));
            // The names of relics are longer.
            slot.Name.AddThemeFontSizeOverride("font_size", stack.Traits == Trait.None ? 12 : 11);
            slot.Name.AddThemeConstantOverride("line_spacing", stack.Traits == Trait.None ? -1 : -3);
            slot.Name.Text = session.Data.NameOf(stack);
            // Its picture is enough in the grid. The name is shown below when someone points at it.
            slot.Name.Visible = Art.Arts.Icon(kind) == null;
            slot.Count.Text = Amount(kind, stack);
        }
    }

    private Slot NewSlot(GridContainer grid)
    {
        var panel = new Panel { CustomMinimumSize = new Vector2(SlotSize, SlotSize), MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", Skin.Slot(false));
        var picture = new ItemPicture { Position = new Vector2(12, 10), Size = new Vector2(SlotSize - 24, SlotSize - 24) };
        var name = new Label
        {
            Position = new Vector2(3, 57), Size = new Vector2(SlotSize - 6, 33), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        name.AddThemeFontSizeOverride("font_size", 12);
        var count = new Label { Position = new Vector2(4, SlotSize - 26), Size = new Vector2(SlotSize - 11, 20), HorizontalAlignment = HorizontalAlignment.Right };
        count.AddThemeFontSizeOverride("font_size", 14);
        Skin.Float(count);
        foreach (var child in new Control[] { picture, name, count })
            panel.AddChild(child);
        grid.AddChild(panel);
        return new Slot(panel, picture, name, count);
    }

    /// <summary>The slot at a place on the screen, in the window or in the bar below it, which shows the same top row.</summary>
    private (bool Chest, int Slot) SlotAt(Vector2 at) => _chestWindow.IsVisibleInTree() && _chestWindow.GetGlobalRect().HasPoint(at)
        ? (true, _chestSlots.FindIndex(s => s.Panel.Visible && s.Panel.GetGlobalRect().HasPoint(at))) : (false, PackSlotAt(at));

    /// <summary>For testing: the middle of a slot on the screen.</summary>
    public Vector2 CenterOf(int slot) => _slots[slot].Panel.GetGlobalRect().GetCenter();

    /// <summary>Counts like <see cref="Pack.All"/>.</summary>
    private int PackSlotAt(Vector2 at) => _slots.FindIndex(s => s.Panel.Visible && s.Panel.GetGlobalRect().HasPoint(at)) is >= 0 and var slot ? slot
        : _worn.FindIndex(s => s.Panel.GetGlobalRect().HasPoint(at)) is >= 0 and var worn ? session.Pack.Slots.Count + worn
        : _window.GetGlobalRect().HasPoint(at) ? -1 : quickBar.SlotAt(at);

    /// <summary>Parts of the window with buttons of their own.</summary>
    private bool HasButtons(Vector2 at) => (craft.IsVisibleInTree() && craft.GetGlobalRect().HasPoint(at)) || (people.IsVisibleInTree() && people.GetGlobalRect().HasPoint(at)) || (clan.IsVisibleInTree() && clan.GetGlobalRect().HasPoint(at))
        || (trade.IsVisibleInTree() && trade.GetGlobalRect().HasPoint(at));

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
            _held.Position = motion.Position + new Vector2(34, 6);
            var (chest, over) = SlotAt(motion.Position);
            _hint.Text = Help;
            var seen = over >= 0 && (chest ? session.Chest : session.Pack) is { } holds && over < holds.All.Count ? holds.All[over] : default;
            _what.Text = seen.Empty ? "" : session.Data.NameOf(seen);
            Light(over < 0 ? null : chest ? _chestSlots[over].Panel : over < _slots.Count ? _slots[over].Panel : _worn[over - session.Pack.Slots.Count].Panel);
            if (session.Wares != null && !chest && over >= 0 && over < session.Pack.Slots.Count && session.Pack.Slots[over] is { Empty: false } goods)
                _hint.Text = trade.Offer(goods, goods.Count) is { Count: > 0 } offer
                    ? $"{session.Data.NameOf(goods)}: the trader gives {offer.Coins} for {(offer.Count == 1 ? "it" : offer.Count == goods.Count ? $"all {offer.Count}" : $"{offer.Count} of them")}. Shift-click to sell, shift-right-click for half."
                    : $"{session.Data.NameOf(goods)}: the trader gives nothing for {(goods.Count == 1 ? "it" : "so few")}.";
            else if (over >= 0 && (chest ? session.Chest : session.Pack) is { } shown && over < shown.All.Count && About(shown.All[over]) is { Length: > 0 } about)
                _hint.Text = $"{char.ToUpperInvariant(about[0])}{Controls.Say(about)[1..]}." + (chest ? " Shift-click to take it." : over >= session.Pack.Slots.Count && session.Pack.Slots.All(s => !s.Empty) ? " " + NoRoom : Use(over, really: false) is { Length: > 0 } use ? $" Right-click to {use}." : "");
            return;
        }
        if (e is not InputEventMouseButton button)
            return;
        // Typing ends with a click anywhere else.
        if (button.Pressed && GetViewport().GuiGetFocusOwner() is LineEdit field && !field.GetGlobalRect().HasPoint(button.Position))
            field.ReleaseFocus();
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
            // A list that opened may have swallowed the last release.
            _letThrough = false;
            var (inChest, slot) = SlotAt(button.Position);
            if (_from >= 0 || slot < 0 || (inChest ? session.Chest : session.Pack)?.All[slot] is not { Empty: false } stack)
                return;
            if (button.ShiftPressed && session.Wares != null && !inChest)
            {
                trade.Sell(slot, button.ButtonIndex == MouseButton.Left ? stack.Count : (stack.Count + 1) / 2);
                return;
            }
            if (button.ShiftPressed)
            {
                MoveAcross(inChest, slot, stack);
                return;
            }
            (_fromChest, _from) = (inChest, slot);
            _dragged = stack;
            _count = button.ButtonIndex == MouseButton.Left ? stack.Count : (stack.Count + 1) / 2;
            _held.Text = $"{_count} {session.Data.NameOf(stack)}";
            _heldPicture.Show(session.Data.KindOf(stack), session.Data.ColorOf(stack));
            _held.ResetSize();
            _held.Position = button.Position + new Vector2(34, 6);
            _held.Visible = true;
        }
        else if (_from >= 0)
        {
            var (toChest, to) = SlotAt(button.Position);
            int count = Math.Min(_count, (_fromChest ? session.Chest! : session.Pack).All[_from].Count);
            if (to == _from && !_fromChest && !toChest && button.ButtonIndex == MouseButton.Right)
                Use(to, really: true);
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
