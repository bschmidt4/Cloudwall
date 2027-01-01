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
public partial class PackView(ClientSession session, QuickBar quickBar, CraftView craft, PeopleView people, ClanView clan) : CanvasLayer
{
    private const int Columns = Pack.HandSlots, Gap = 6;

    private sealed record Slot(Panel Panel, ItemPicture Picture, Label Name, Label Count);

    private readonly PanelContainer _window = new();
    private readonly GridContainer _grid = new() { Columns = Columns };
    private readonly ProgressBar _weight = new() { ShowPercentage = false, CustomMinimumSize = new Vector2(0, 10) };
    private readonly StyleBoxTexture _weightFill = Skin.Fill();
    private readonly Label _weightText = new(), _powers = new(), _hint = new();
    /// <summary>About what the mouse points at.</summary>
    private readonly Card _card = new();
    public static readonly Color RelicColor = new(1f, 0.85f, 0.4f);
    public static readonly Color WonderColor = new(1f, 0.55f, 0.9f);
    private readonly Label _held = new() { Visible = false };
    private readonly ItemPicture _heldPicture = new() { Position = new Vector2(-52, -14), Size = new Vector2(56, 56) };
    /// <summary>The slot under the mouse, which is brighter.</summary>
    private Panel? _over;
    private readonly List<Slot> _slots = [];
    /// <summary>The player beside the windows, with their clan below them. The windows are in the middle of what is left.</summary>
    private readonly DollView _doll = new(session);
    private readonly VBoxContainer _aside = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HBoxContainer _below = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    /// <summary>What is worn, left of what is carried.</summary>
    private readonly GridContainer _wornGrid = new() { Columns = 2 };
    /// <summary>From head to foot, then what is held and carried.</summary>
    private static readonly string[] Order = ["Head", "Body", "Legs", "Feet", "Hands", "Back", "Arm", "Charm"];
    private readonly CenterContainer _center = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly VBoxContainer _things = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    /// <summary>How wide the windows are without the slots, together with some space around them.</summary>
    private const float Windows = 618f;
    /// <summary>How wide a slot is. They are smaller in small windows.</summary>
    private int _size = 64;
    private bool _turns;
    private readonly List<Slot> _worn = [];
    private readonly Label _guards = new();
    private int _from = -1, _count;
    private bool _letThrough;
    private ItemStack _dragged;

    private const string Help = "Drag to move, right-drag for half, drag outside to drop. Right-click to eat, drink, wear or take in. Shift-click to move to or from a chest. Keys 1 to 8 hold the top row.";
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
            if (really && !session.TakeOff(kind.Worn, slot - pack.SlotFor(kind.Worn)))
                _card.Show(session.Data.NameOf(stack), ColorOf(stack), NoRoom, _worn[slot - pack.Slots.Count].Panel.GetGlobalRect());
            return "take it off";
        }
        if (kind.Worn != WornOn.None)
        {
            if (really)
                session.Wear(slot);
            return "wear it";
        }
        if (kind.Fruit)
        {
            if (really)
                session.Absorb(slot);
            return session.Powers.Gift.Made ? "eat it, and lose the power you have" : "eat it";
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
        {
            SoundField.Swallow(kind);
            session.Eat(slot);
        }
        return kind.Holds > 0 ? "drink" : "eat it";
    }

    private static bool Plain(in ItemStack stack) => stack.Traits == Trait.None && !stack.Find.Made;
    /// <summary>What color its name has: that of relics if it is as rare as one.</summary>
    public static Color ColorOf(in ItemStack stack) => stack.Traits != Trait.None || stack.Find.Grade == FindGrade.Relic ? RelicColor : stack.Find.Grade == FindGrade.Wonder ? WonderColor : Colors.White;

    /// <summary>What there is to know about something, or "".</summary>
    private string About(in ItemStack stack)
    {
        string about = Use(stack);
        if (!stack.Empty && session.Data.KindOf(stack) is { } kind && !kind.Find.Made)
            foreach (var also in new[] { kind.Filters ? "keeps poison air out" : "", kind.Dry ? "keeps the rain off" : "", kind.Hides > 0f ? "hides you from animals" : "", kind.Armor > 0f && kind.Shade > 0f ? "keeps the heat away" : "", kind.Dyes >= 0 ? $"dyes found clothes {Shared.Items.Find.PaintNames[kind.Dyes]}, if you drag it onto them" : "" })
                about += also == "" ? "" : about == "" ? also : $", {also}";
        if (!stack.Empty && !stack.Find.Made)
            foreach (string use in Uses(session.Data.Items[stack.Item]))
                about += about == "" ? use : $". {char.ToUpperInvariant(use[0])}{use[1..]}";
        return about;
    }

    /// <summary>What else something is good for. Of what can be made with it, only what they have found out.</summary>
    private IEnumerable<string> Uses(ItemKind kind)
    {
        var data = session.Data;
        if (kind.Tool != ToolKind.None)
            yield return kind.Tool switch
            {
                ToolKind.Axe => "click to fell trees and to cut up trunks and logs", ToolKind.Pick => "click to break boulders and what grows in them",
                ToolKind.Shovel => "right-click to dig, and hold F to raise the ground", ToolKind.Hammer => "click to mend what is built, and press X to take it down",
                _ => "click beside water to throw the line, and again when a fish bites",
            };
        if (kind == data.Trade?.Coin)
            yield return "traders give you their goods for it, and pay with it for yours";
        if (kind == data.Cannon?.Ball)
            yield return "load a cannon with it";
        if (kind == data.Ballista?.Aims.Ball)
            yield return "load a harpoon ballista with it, to tie ships together";
        if (kind.Blast != null)
            yield return "click to set it down and light it. It breaks what is built, and hurts everyone close by";
        if (kind.Worn == WornOn.Arm)
            yield return "run, hold it up with the right mouse button and jump to slide downhill on it";
        if (data.Farming?.Of(kind) != null || data.Forest?.Seeds.Any(s => s.Item == kind) == true)
            yield return "right-click the ground with it in hand to plant it";
        if (kind.BurnSeconds > 0)
            yield return $"burns for {(kind.BurnSeconds < 90 ? $"{kind.BurnSeconds} seconds" : $"{kind.BurnSeconds / 60f:0.#} minutes")} in a campfire";
        var makes = data.Recipes.Where(r => r.Needs.Any(n => n.Kind == kind) && r.KnownTo(session.Known)).Select(r => r.Makes.Name.ToLowerInvariant()).Distinct().ToList();
        if (makes.Count > 0)
            yield return $"used to make: {(makes.Count > 4 ? $"{string.Join(", ", makes.Take(3))} and {makes.Count - 3} other things" : makes.Count == 1 ? makes[0] : $"{string.Join(", ", makes.SkipLast(1))} and {makes[^1]}")}";
    }

    private string Use(in ItemStack stack)
    {
        if (stack.Empty)
            return "";
        var kind = session.Data.KindOf(stack);
        return kind.Vessel is { } vessel ? $"take it in hand and press E at a campfire to cook. Holds {vessel.Most} ingredients{(vessel.Sips > 0 ? " and water" : ". Quick, but things burn easily in it")}"
            : kind.Fruit ? session.Powers.Gift.Made ? "teaches you something else than you can do now, which you would lose for good" : "teaches whoever eats it something that nobody else in the world can do, for good. Nobody can tell beforehand what"
            : kind.Grants is { } power ? session.Gains(power) ? $"{Doing(power)} {Gain(session.Powers[power] + 1) - Gain(session.Powers[power]):0.#}% more, for good" : "you have taken in all that can help you"
            : kind.Holds > 0 ? stack.Wear >= kind.Holds ? "empty. Press E beside water to fill it" : $"water for {kind.Holds - stack.Wear} {(kind.Holds - stack.Wear == 1 ? "drink" : "drinks")}"
            : kind is { Find: { Made: true } find, Weapon: { } f } ? $"{(find.Rare ? $"{find.Sort}. " : "")}Does {f.Damage}, or {f.Damage / f.Seconds:0} a second, and reaches {f.Reach:0.0} m{(f.TwoHanded ? " with both hands" : "")}. {find.Of.Says}. {(find.Shape.Crush >= 1.2f ? "Its shape makes it hard to block. " : "")}Never wears out"
            : kind.Family == FindSort.Luck && stack.Find.Made && session.Data.Luck is { } luck ? LuckField.About(stack, luck)
            : kind.Find is { Made: true } made ? About(kind, made)
            : kind.Weapon is { } w ? $"does {w.Damage}, reaches {w.Reach:0.#} m{(w.TwoHanded ? ", takes both hands" : "")}. Click to slash, Q to thrust, V to strike from above, right-click to guard"
            : kind.Bow is { Gun: true } g ? $"does {g.Damage} up to {g.Range:0} meters away, and less beyond. Hold to aim, let go to fire, right-click to lower it"
            : kind.Snow ? "click to throw it. It hurts nobody, and away from the snow it melts"
            : kind.Spell is { } spell ? $"click to {MagicField.Describe(spell)}. Costs {spell.Cost}% of your breath{(kind.Uses > 0 ? $", and breaks after {Math.Max(1, kind.Uses - stack.Wear)} more" : "")}"
            : kind.Rocket ? "click to light it under the open sky. Everyone far around sees it, and it hurts nobody"
            : kind.Grapple > 0 ? $"click to throw its hook at anything solid up to {kind.Grapple} m away, and hold to be pulled there"
            : kind.Loads is { } load ? $"takes one {load.Powder.Name.ToLowerInvariant()} and one {load.Ball.Name.ToLowerInvariant()} to load. Click with it in hand"
            : kind.Bow is { } b ? $"does {b.Damage} and what the arrow does. Hold to draw it, let go to shoot, right-click to lower it"
            : kind.Arrow is { } arrow ? $"does {arrow.Damage} more than the bow alone{(arrow.Poison > 0 ? $", and {arrow.Poison} by poison" : "")}"
            : kind.Worn == WornOn.Arm ? "right-click to guard behind it" + (stack.Traits != Trait.None ? $". Lasts {kind.Uses} blows and weighs {kind.Grams / 1000f:0.#} kg" : "") : kind.Armor > 0f ? $"takes away {kind.Armor * 100f:0}% of every blow{(kind.Warmth > 0.5f ? " and keeps the cold away" : kind.Warmth > 0f ? " and a little of the cold" : "")}"
            : kind.Glide > 0f ? $"glides {kind.Glide:0.#} m for each one it sinks, and lasts {kind.Uses} flights"
            : kind.Warmth > 0f ? "keeps the cold away" : kind.Shade > 0f ? "keeps the heat away"
            : session.Data.FoodOf(stack) is { Edible: true } food ? FireView.Describe(food) : "";
    }

    /// <summary>What there is to know about something found that is neither a weapon to strike with nor a fruit.</summary>
    internal static string About(ItemKind kind, in Find find)
    {
        string sort = find.Rare && find.Family != FindSort.Metal ? $"{find.Sort}. " : "";
        return sort + (kind switch
        {
            { Part: { } part } => Fits(find.Family, part) + ". It never breaks: shot off, it drops whole",
            { Bow: { } b } => $"Does {b.Damage} and what the arrow does, draws in {b.Seconds:0.0} s and shoots {b.Speed:0} m a second. Never wears out",
            { Charm: { } charm } => $"{charm.Tells}. You can wear up to {Pack.CharmSlots}",
            { Engine: { } engine } => $"{(engine.Does == Shared.Sim.EngineDoes.Kick ? "Click" : "Hold the click")} to {MagicField.Describe(engine)}, {(engine.Does == Shared.Sim.EngineDoes.Kick ? $"{engine.Lasts / Shared.Sim.EngineKind.KickTakes} times" : $"for {engine.Lasts / (float)Shared.SimConfig.TickRate:0.0} seconds")}. Fills up again on the ground, and makes you land softer",
            { Orb: { } orb } => $"Click to throw it. Does up to {orb.Damage:0}{(orb.Bounces > 1 ? $", bounces up to {orb.Bounces} times" : orb.Bounces == 0 ? ", sticks to what it hits" : "")}{(orb.Weight < 0.6f ? ", floats far" : "")}{(orb.Lands is { } does ? $". Where it comes to rest it {Lands(does)}" : "")}. Pick it up again afterwards",
            { Spell: { } spell } => $"Click to {MagicField.Describe(spell)}{Way(kind.Way)}. Costs {spell.Cost}% of your breath, and rests for {spell.Rest:0.#} s. Never wears out",
            { Worn: WornOn.Arm } => $"Right-click to guard behind it, which takes {100f - 100f * kind.Steady:0}% less breath than with a plain one. Takes away {100f * kind.Armor:0.#}% of every blow even while you don't, and weighs {kind.Grams / 1000f:0.#} kg. Never wears out",
            { Find.Clothes: true } => $"{Wearing(kind)}. {find.Of.Says}. Never wears out. Drag something that dyes onto it, such as berries, to change its color",
            _ => $"forge it at a workbench into a blade, spear, club, bow or shield as rare as itself. {find.Of.Says}",
        });
    }

    /// <summary>What is better about a part of a ship, and where it goes.</summary>
    private static string Fits(FindSort sort, PartKind part) => sort switch
    {
        FindSort.Figurehead => $"Hangs on the tip of a bow. It {part.Tells}{(part.Wakes ? $", once every {part.Rest:0} seconds. Whoever is at the helm wakes it" : "")}",
        FindSort.ShipCannon => $"A ship's cannon whose balls do {100f * part.Harm - 100f:0}% more and fly {(part.Flies >= 1f ? $"{100f * part.Flies - 100f:0}% faster" : $"{100f - 100f * part.Flies:0}% slower")}. Loading takes {(part.Loads <= 1f ? $"{100f - 100f * part.Loads:0}% less" : $"{100f * part.Loads - 100f:0}% more")} time",
        FindSort.Helm => $"A helm with which a ship turns {100f * part.Turns - 100f:0}% faster",
        FindSort.Sail => $"A sail for a mast, which pulls {100f * part.Push - 100f:0}% harder",
        _ => $"An engine for ships, which pushes {100f * part.Push - 100f:0}% harder with the same fuel",
    };

    /// <summary>What clothes are good for, in numbers that can be compared.</summary>
    private static string Wearing(ItemKind hat)
    {
        var good = new List<string>();
        if (hat.Armor >= 0.005f)
            good.Add($"takes away {100f * hat.Armor:0}% of every blow");
        if (hat.Shade >= 0.05f)
            good.Add($"keeps {hat.Shade:0.0} of the heat away");
        if (hat.Warmth >= 0.05f)
            good.Add($"keeps {hat.Warmth:0.0} of the cold away");
        if (hat.Hides >= 0.05f)
            good.Add($"lets you come {100f * hat.Hides:0}% closer to animals");
        string all = good.Count == 1 ? good[0] : $"{string.Join(", ", good.SkipLast(1))} and {good[^1]}";
        return $"{char.ToUpperInvariant(all[0])}{all[1..]}, and weighs {hat.Grams / 1000f:0.0#} kg";
    }

    private static string Lands(Shared.Sim.SpellKind spell) => spell.Does switch
    {
        Shared.Sim.Spell.Bolt => "sets the grass on fire", Shared.Sim.Spell.Ward => $"raises a dome for {spell.Seconds:0} seconds", Shared.Sim.Spell.Pull => "drags everyone around closer", Shared.Sim.Spell.Quake => "throws everyone around back", _ => $"gives {spell.Strength:0} health to everyone close by",
    };

    private static string Way(Way way) => way switch
    {
        Shared.Items.Way.Quick => ", again and again", Shared.Items.Way.Mighty => ", harder than others", Shared.Items.Way.Lasting => ", which stays longer", Shared.Items.Way.Windy => ". It throws everyone around back as well",
        Shared.Items.Way.Soothing => ". It heals you a little as well", Shared.Items.Way.Blazing => ". It sets the grass on fire as well", Shared.Items.Way.Echoing => ". A moment later it does so once more", Shared.Items.Way.Splitting => ", three at once",
        Shared.Items.Way.Wide => ", further than others", _ => "",
    };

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

    public PackView() : this(null!, null!, null!, null!, null!) { }

    /// <summary>Whether it was opened to look into a chest.</summary>
    public bool ForChest { get; private set; }

    public override void _Ready()
    {
        Visible = false;
        var center = _center;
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
        _below.AddThemeConstantOverride("separation", 14);
        _below.AddChild(clan);
        _below.AddChild(people);
        left.AddChild(_below);
        _aside.AddThemeConstantOverride("separation", 14);
        _aside.AddChild(_doll);
        AddChild(_aside);
        MoveChild(_aside, 0);
        both.AddChild(left);
        both.AddChild(craft);
        craft.Tells = kind => About(new ItemStack(kind.Index, 1));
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
        var top = new HBoxContainer();
        var title = new Label { Text = "Pack", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        Skin.Head(title, 19);
        title.RemoveThemeStyleboxOverride("normal");
        top.AddChild(title);
        top.AddChild(_guards);
        top.AddChild(_weightText);
        top.AddThemeConstantOverride("separation", 24);
        _weight.CustomMinimumSize = new Vector2(0, 6);
        Skin.Chip(_held, Colors.White);
        _held.AddChild(_heldPicture);
        _things.AddThemeConstantOverride("separation", 10);
        _hint.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _powers.AddThemeColorOverride("font_color", RelicColor);
        _powers.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _guards.AddThemeColorOverride("font_color", Skin.Bright with { A = 0.75f });
        _wornGrid.AddThemeConstantOverride("h_separation", Gap);
        _wornGrid.AddThemeConstantOverride("v_separation", Gap);
        var slots = new HBoxContainer();
        slots.AddThemeConstantOverride("separation", 20);
        slots.AddChild(_wornGrid);
        slots.AddChild(_grid);
        foreach (var child in new Control[] { slots, _hint, _powers })
            _things.AddChild(child);
        foreach (var child in new Control[] { top, _weight, _things })
            box.AddChild(child);
        AddChild(_held);
        AddChild(_card);
        GetViewport().SizeChanged += Room;
        for (int i = 0; i < session.Pack.Worn.Count; i++)
            _worn.Add(NewSlot());
        foreach (var (slot, _) in _worn.Select((s, i) => (s, Array.IndexOf(Order, PlaceOf(i).ToString()))).OrderBy(s => s.Item2 < 0 ? Order.Length : s.Item2))
            _wornGrid.AddChild(slot.Panel);
        Room();
        session.PackChanged += Refresh;
        session.PowersChanged += Refresh;
        session.ChestChanged += Refresh;
        Refresh();
    }

    /// <summary>What is worn in one of the slots for that. There are several for charms, and only the first has a name of its own.</summary>
    private static WornOn PlaceOf(int slot) => Enum.IsDefined((WornOn)(slot + 1)) ? (WornOn)(slot + 1) : WornOn.Charm;

    /// <summary>What it says in an empty slot.</summary>
    private static string NameOf(WornOn place) => place switch
    {
        WornOn.Body => "Chest", WornOn.Legs => "Pants", WornOn.Feet => "Boots", WornOn.Hands => "Gloves", WornOn.Back => "Cape", WornOn.Arm => "Shield", _ => $"{place}",
    };

    /// <summary>Puts the person beside the windows with their clan below them. If there is no room, there is no person, and the clan is below the pack.</summary>
    private void Room()
    {
        var screen = GetViewport().GetVisibleRect().Size;
        const int across = Columns + 2;
        // Enough for the person comes before large slots, and space around everything before both.
        float edge = screen.X * 0.05f;
        _size = Math.Clamp((int)((screen.X - 2f * edge - Windows - 360f) / across), 56, 64);
        foreach (var slot in _slots.Concat(_worn).Concat(_chestSlots))
            Shape(slot, _size);
        float windows = Windows + _size * across, wide = Math.Clamp(screen.X - 2f * edge - windows, 320f, 420f);
        bool whole = screen.X - windows >= 344f && screen.Y >= 760f;
        var into = whole ? (Container)_aside : _below;
        if (clan.GetParent() != into)
        {
            clan.GetParent().RemoveChild(clan);
            into.AddChild(clan);
            into.MoveChild(clan, whole ? 1 : 0);
        }
        clan.Fit(whole);
        _aside.Visible = whole;
        float side = whole ? (screen.X - windows - wide) / 2f : 0f;
        (_center.OffsetLeft, _center.OffsetRight) = whole ? (side + wide, -side) : (0f, 0f);
        // Between the hearts and the line at the very bottom
        if (whole)
            (_aside.Position, _aside.Size) = (new Vector2(side, 112f), new Vector2(wide, screen.Y - 112f - MathF.Max(40f, screen.Y * 0.06f)));
    }

    /// <summary>The person in this window, who has to be dressed like the one in the world, or null while nobody sees them.</summary>
    public CharacterView? Person => _doll.Person;

    public override void _ExitTree()
    {
        GetViewport().SizeChanged -= Room;
        session.PackChanged -= Refresh;
        session.PowersChanged -= Refresh;
        session.ChestChanged -= Refresh;
    }

    public void Toggle()
    {
        Visible = !Visible;
        if (!Visible)
            craft.Close();
        _letThrough = false;
        ForChest = Visible && session.Chest != null;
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
        _turns = false;
        _held.Visible = _card.Visible = false;
    }

    private void Refresh()
    {
        // There is only room for one of them beside the pack.
        _chestWindow.Visible = session.Chest != null;
        _chestTitle.Text = session.FindPiece(session.ChestId)?.Piece.Shape == PieceShape.Engine ? "In the engine" : "In the chest";
        craft.Visible = session.Chest == null;
        if (!Visible)
            return;
        var pack = session.Pack;
        Fill(_slots, _grid, pack.Slots);
        Fill(_worn, null, pack.Worn);
        for (int i = 0; i < _worn.Count; i++)
            if (pack.Worn[i].Empty)
                _worn[i].Name.Text = NameOf(PlaceOf(i));
        if (session.Chest is { } chest)
            Fill(_chestSlots, _chestGrid, chest.Slots);
        _weight.MaxValue = pack.MaxGrams;
        _weight.Value = pack.Grams;
        _weightFill.ModulateColor = pack.Grams > pack.ComfortGrams ? Skin.Bad : Skin.Good;
        float stops = MathF.Min(0.8f, pack.Worn.Sum(s => s.Empty ? 0f : session.Data.KindOf(s).Armor));
        _guards.Text = stops >= 0.005f ? $"Blows hurt {100f * stops:0}% less{(stops >= 0.8f ? ", the most there is" : "")}" : "";
        _guards.Visible = stops >= 0.005f;
        _weightText.Text = $"{pack.Grams / 1000f:0.0} of {pack.MaxGrams / 1000f:0} kg" +
            (pack.Slow > 0 ? $", {pack.Slow}% slower" : $", slows you above {pack.ComfortGrams / 1000f:0} kg");
        var powers = Enum.GetValues<Power>().Where(p => session.Powers[p] > 0).Select(p => $"{p.ToString().ToLowerInvariant()} +{Gain(session.Powers[p]):0.#}%").ToList();
        var gift = session.Powers.Gift;
        _powers.Visible = powers.Count > 0 || gift.Made;
        _powers.Text = (powers.Count > 0 ? $"From essences: {string.Join(", ", powers)}" : "") + (powers.Count > 0 && gift.Made ? "\n" : "")
            + (gift.Made && session.Data.Gifts is { } rules ? Controls.Say($"{gift.Name}: {gift.Tells(rules)}{(gift.Automatic ? "" : ". Press G")}") : "");
        // What was being dragged may be gone, or something else may have taken its place.
        var source = _fromChest ? session.Chest : pack;
        if (_from >= 0 && (source == null || _from >= source.All.Count || source.All[_from] is var now && (now.Empty || !now.Same(_dragged))))
            Release();
        // The same goes for what the mouse points at.
        if (_card.Visible)
        {
            var (inChest, over) = SlotAt(_card.GetGlobalMousePosition());
            Tell(inChest, over);
        }
    }

    private void Fill(List<Slot> slots, GridContainer? grid, IReadOnlyList<ItemStack> stacks)
    {
        while (slots.Count < stacks.Count)
        {
            slots.Add(NewSlot());
            grid?.AddChild(slots[^1].Panel);
        }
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
            slot.Name.Modulate = ColorOf(stack);
            slot.Picture.Show(kind, session.Data.ColorOf(stack));
            // The names of relics are longer.
            slot.Name.AddThemeFontSizeOverride("font_size", Plain(stack) ? 12 : 11);
            slot.Name.AddThemeConstantOverride("line_spacing", Plain(stack) ? -1 : -3);
            slot.Name.Text = session.Data.NameOf(stack);
            // Its picture is enough in the grid. The name is shown below when someone points at it.
            slot.Name.Visible = Art.Arts.Icon(kind) == null;
            slot.Count.Text = Amount(kind, stack);
        }
    }

    private static void Shape(Slot slot, int size)
    {
        slot.Panel.CustomMinimumSize = new Vector2(size, size);
        (slot.Picture.Position, slot.Picture.Size) = (new Vector2(8, 6), new Vector2(size - 16, size - 16));
        (slot.Name.Position, slot.Name.Size) = (new Vector2(3, size - 35), new Vector2(size - 6, 33));
        (slot.Count.Position, slot.Count.Size) = (new Vector2(4, size - 26), new Vector2(size - 11, 20));
    }

    private Slot NewSlot()
    {
        var panel = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", Skin.Slot(false));
        var picture = new ItemPicture();
        var name = new Label
        {
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        name.AddThemeFontSizeOverride("font_size", 12);
        var count = new Label { HorizontalAlignment = HorizontalAlignment.Right };
        count.AddThemeFontSizeOverride("font_size", 14);
        Skin.Float(count);
        foreach (var child in new Control[] { picture, name, count })
            panel.AddChild(child);
        var slot = new Slot(panel, picture, name, count);
        Shape(slot, _size);
        return slot;
    }

    /// <summary>The slot at a place on the screen, in the window or in the bar below it, which shows the same top row.</summary>
    private (bool Chest, int Slot) SlotAt(Vector2 at) => _chestWindow.IsVisibleInTree() && _chestWindow.GetGlobalRect().HasPoint(at)
        ? (true, _chestSlots.FindIndex(s => s.Panel.Visible && s.Panel.GetGlobalRect().HasPoint(at))) : (false, PackSlotAt(at));

    /// <summary>For testing: the middle of a slot on the screen.</summary>
    public Vector2 CenterOf(int slot) => (slot < _slots.Count ? _slots[slot] : _worn[slot - _slots.Count]).Panel.GetGlobalRect().GetCenter();

    /// <summary>Lets go of something from one slot of the pack over another. A dye colors clothes, and all else changes places.</summary>
    public void Drag(int from, int to, int count, bool right)
    {
        if (session.Dyes(from, to, trim: right))
            session.Dye(from, to, trim: right);
        else if (!(session.Pack.All[to].Find.Dyeable && session.Data.Items[session.Pack.All[from].Item].Dyes >= 0))
            session.MoveItem(from, to, count);
    }

    /// <summary>For testing: the middle of the slot for what is worn somewhere.</summary>
    public Vector2 WornAt(WornOn place) => _worn[(int)place - 1].Panel.GetGlobalRect().GetCenter();

    /// <summary>Counts like <see cref="Pack.All"/>.</summary>
    private int PackSlotAt(Vector2 at) => _slots.FindIndex(s => s.Panel.Visible && s.Panel.GetGlobalRect().HasPoint(at)) is >= 0 and var slot ? slot
        : _worn.FindIndex(s => s.Panel.GetGlobalRect().HasPoint(at)) is >= 0 and var worn ? session.Pack.Slots.Count + worn
        : _window.GetGlobalRect().HasPoint(at) ? -1 : quickBar.SlotAt(at);

    /// <summary>Parts of the window with buttons of their own.</summary>
    private bool HasButtons(Vector2 at) => (craft.IsVisibleInTree() && craft.GetGlobalRect().HasPoint(at)) || (people.IsVisibleInTree() && people.GetGlobalRect().HasPoint(at)) || (clan.IsVisibleInTree() && clan.GetGlobalRect().HasPoint(at));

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

    /// <summary>Lights the slot under the mouse and says what is in it.</summary>
    private void Tell(bool chest, int over)
    {
        var panel = over < 0 ? null : chest ? _chestSlots[over].Panel : over < _slots.Count ? _slots[over].Panel : _worn[over - session.Pack.Slots.Count].Panel;
        Light(panel);
        if (_from >= 0 && !_fromChest && !chest && over >= 0 && over != _from && over < session.Pack.All.Count && session.Pack.All[over] is { Find.Dyeable: true } cloth
            && session.Pack.All[_from] is { Empty: false } dye && session.Data.Items[dye.Item].Dyes is >= 0 and var color)
        {
            bool trims = Input.IsMouseButtonPressed(MouseButton.Right);
            string paint = Shared.Items.Find.PaintNames[color], name = session.Data.NameOf(dye).ToLowerInvariant();
            _card.Show(session.Data.NameOf(cloth), ColorOf(cloth), session.Dyes(_from, over, trims) ? $"Let go to dye its {(trims ? "ribbon and ornaments" : "cloth")} {paint} with one {name}." + (trims ? "" : " Drag with the right button for its ribbon.")
                : cloth.Find.Hard && !trims ? "Metal takes no dye. Drag with the right button for its bands and ornaments." : $"That is {paint} already.", panel!.GetGlobalRect());
            return;
        }
        var holds = chest ? session.Chest : session.Pack;
        if (panel == null || _from >= 0 || holds == null || over >= holds.All.Count || holds.All[over] is not { Empty: false } seen)
        {
            _card.Visible = false;
            return;
        }
        string text = "";
        if (About(seen) is { Length: > 0 } about)
            text = $"{char.ToUpperInvariant(about[0])}{Controls.Say(about)[1..]}." + (chest ? " Shift-click to take it." : over >= session.Pack.Slots.Count && session.Pack.Slots.All(s => !s.Empty) ? " " + NoRoom : Use(over, really: false) is { Length: > 0 } use ? $" Right-click to {use}." : "");
        _card.Show(session.Data.NameOf(seen), ColorOf(seen), text, panel.GetGlobalRect());
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible)
            return;
        if (e is InputEventMouseMotion motion)
        {
            if (_turns)
            {
                _doll.Turn(motion.Relative.X);
                return;
            }
            _held.Position = motion.Position + new Vector2(34, 6);
            var (chest, over) = SlotAt(motion.Position);
            Tell(chest, over);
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
            _turns = _from < 0 && _doll.Has(button.Position);
            if (_turns)
                return;
            var (inChest, slot) = SlotAt(button.Position);
            if (_from >= 0 || slot < 0 || (inChest ? session.Chest : session.Pack)?.All[slot] is not { Empty: false } stack)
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
            _heldPicture.Show(session.Data.KindOf(stack), session.Data.ColorOf(stack));
            _held.ResetSize();
            _held.Position = button.Position + new Vector2(34, 6);
            _held.Visible = true;
            _card.Visible = false;
        }
        else if (_turns)
            _turns = false;
        else if (_from >= 0)
        {
            var (toChest, to) = SlotAt(button.Position);
            int count = Math.Min(_count, (_fromChest ? session.Chest! : session.Pack).All[_from].Count);
            if (to == _from && !_fromChest && !toChest && button.ButtonIndex == MouseButton.Right)
                Use(to, really: true);
            else if (_doll.Has(button.Position))
            {
                // Whoever gives them something to wear need not look for its slot.
                if (!_fromChest && _from < session.Pack.Slots.Count && session.Data.KindOf(session.Pack.All[_from]).Worn != WornOn.None)
                    session.Wear(_from);
            }
            else if (to >= 0 && (_fromChest || toChest))
                session.MoveInChest(_fromChest, _from, toChest, to, count);
            else if (to >= 0)
                Drag(_from, to, count, right: button.ButtonIndex == MouseButton.Right);
            else if (!_fromChest && !toChest && !_window.GetGlobalRect().HasPoint(button.Position) && !_doll.GetGlobalRect().HasPoint(button.Position) && !HasButtons(button.Position) && !quickBar.GetGlobalRect().HasPoint(button.Position))
                session.DropItem(_from, count);
            Release();
        }
    }
}
