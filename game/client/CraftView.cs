using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>What is shown together while crafting. Everything that can be made is in exactly one of those from Tools to Ships.</summary>
public enum Shelf { Favorites, Ready, Tools, Weapons, Armor, Camp, Building, Ships, Repair }

/// <summary>What this player likes to make and made last. It lies on their own computer, in the file with the settings.</summary>
public static class Craftbook
{
    public const int Remembers = 8;
    private const string Section = "crafting";

    /// <summary>Ids of items. The last one made comes first.</summary>
    public static List<string> Favorites { get; private set; } = [];
    public static List<string> Recent { get; private set; } = [];

    public static void Load()
    {
        var from = Settings.Open();
        List<string> Read(string name) => from.GetValue(Section, name, Array.Empty<string>()) is { VariantType: Variant.Type.PackedStringArray } list ? [.. list.AsStringArray().Distinct()] : [];
        (Favorites, Recent) = (Read("favorites"), Read("recent"));
    }

    private static void Save()
    {
        if (Settings.File == "")
            return;
        var to = Settings.Open();
        to.SetValue(Section, "favorites", Favorites.ToArray());
        to.SetValue(Section, "recent", Recent.ToArray());
        if (to.Save(Settings.File) is not Error.Ok and var error)
            GD.PrintErr($"What you like to make could not be saved: {error}");
    }

    public static void Like(string id)
    {
        if (!Favorites.Remove(id))
            Favorites.Add(id);
        Save();
    }

    public static void Made(string id)
    {
        if (Recent.Count > 0 && Recent[0] == id)
            return;
        Recent.Remove(id);
        Recent.Insert(0, id);
        if (Recent.Count > Remembers)
            Recent.RemoveRange(Remembers, Recent.Count - Remembers);
        Save();
    }
}

/// <summary>
/// What the player can make and repair, beside the pack: pictures on shelves that are seen whole, and below them what the chosen one needs. Everything
/// keeps its place, whether it can be made or not, and so does the button that makes it.
/// </summary>
public partial class CraftView(ClientSession session) : PanelContainer
{
    private const int Wide = 442, High = 218, Gap = 6;
    private static readonly int[] Sizes = [50, 43, 38];
    private static readonly Color Enough = Skin.Bright with { A = 0.85f }, Short = new(1f, 0.45f, 0.36f), Dim = Colors.White with { A = 0.46f };

    /// <summary>What was chosen: something to make, or something in the pack to repair.</summary>
    private readonly record struct Pick(Recipe? Recipe, int Slot = -1);

    private sealed class Tile(Button box, ItemPicture picture, TextureRect star)
    {
        public readonly Button Box = box;
        public readonly ItemPicture Picture = picture;
        public readonly TextureRect Star = star;
        public bool? Chosen;

        public void Look(bool chosen, bool can, bool liked)
        {
            Star.Visible = liked;
            Picture.SelfModulate = can ? Colors.White : Dim;
            if (Chosen == chosen)
                return;
            Chosen = chosen;
            Box.AddThemeStyleboxOverride("normal", Skin.Slot(chosen));
        }
    }

    private sealed record Need(Control Box, ItemPicture Picture, Label Text);

    private readonly Label _title = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill }, _doing = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill }, _hint = new() { ClipText = true };
    private readonly ProgressBar _progress = new() { ShowPercentage = false, MaxValue = 1, CustomMinimumSize = new Vector2(0, 6) };
    private readonly Button _stop = new() { Text = "Stop", FocusMode = FocusModeEnum.None };
    private readonly LineEdit _find = new() { Name = "FindRecipe", PlaceholderText = "Name or material", ClearButtonEnabled = true, CustomMinimumSize = new Vector2(180, 0), MaxLength = 30 };
    private readonly HBoxContainer _again = new();
    private readonly Dictionary<Shelf, Button> _shelves = [];
    private readonly ScrollContainer _scroll = new() { CustomMinimumSize = new Vector2(Wide, High), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    private readonly GridContainer _grid = new() { Columns = 8 };
    private readonly List<Tile> _recipes = [], _recent = [];
    private readonly Dictionary<int, Tile> _repairs = [];

    // Below the shelves: what was chosen
    private readonly ItemPicture _picture = new() { CustomMinimumSize = new Vector2(64, 64), SizeFlagsVertical = SizeFlags.ShrinkBegin };
    private readonly Label _name = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true }, _tells = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, MaxLinesVisible = 2, CustomMinimumSize = new Vector2(0, 40), TextOverrunBehavior = TextServer.OverrunBehavior.TrimWordEllipsis };
    private readonly Label _where = new(), _many = new() { Text = "1", HorizontalAlignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(34, 0) };
    private readonly HBoxContainer _needs = new();
    private readonly List<Need> _needed = [];
    private readonly Button _like = new() { Name = "LikeRecipe", FocusMode = FocusModeEnum.None, Flat = true };
    private readonly Button _less = new() { Name = "Fewer", Text = "\u2212", FocusMode = FocusModeEnum.None }, _more = new() { Name = "More", Text = "+", FocusMode = FocusModeEnum.None };
    private readonly Button _most = new() { Name = "Most", Text = "All", FocusMode = FocusModeEnum.None }, _make = new() { Name = "Make", Text = "Make", ThemeTypeVariation = "Main", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(130, 0) };

    private Shelf _shelf = Shelf.Ready;
    private Pick _pick;
    private int _count = 1;
    /// <summary>What lies on the shelf now, in order.</summary>
    private List<Pick> _shown = [];
    private Pick? _over;
    /// <summary>What is being made. Its place stays free otherwise, so that nothing moves away from under the mouse.</summary>
    private Control _now = null!;
    private double _wait;
    private bool _atFire;

    public CraftView() : this(null!) { }

    /// <summary>What there is to know about something, as the pack tells it.</summary>
    public Func<ItemKind, string>? Tells { private get; set; }

    /// <summary>Whether there is a burning fire, which some things need.</summary>
    public bool AtFire { set => _atFire = value; }

    /// <summary>The bench the player stands at, or null.</summary>
    public RemoteObject? Bench { get; private set; }

    /// <summary>Where something is found. New things find their own place by what they are for.</summary>
    public static Shelf ShelfOf(GameData data, ItemKind kind)
    {
        // Chests and beds are pieces, but nobody looks for them among walls.
        if (data.Pieces.FirstOrDefault(p => p.Item == kind) is { } piece)
            return piece.Shape is PieceShape.Chest or PieceShape.Bed ? Shelf.Camp : piece.OnLand ? Shelf.Building : Shelf.Ships;
        return kind.Tool != ToolKind.None || kind.Glide > 0f || kind.Grapple > 0 || kind.Holds > 0 ? Shelf.Tools
            : kind.Worn != WornOn.None ? Shelf.Armor
            : data.Ballista is { } ropes && ropes.Aims.Ball == kind ? Shelf.Ships
            : kind.Weapon != null || kind.Bow != null || kind.Arrow != null || kind.Loads != null || kind.Spell != null || kind.Blast != null || kind.Rocket || kind.Stands == ObjectKind.Cannon || data.IsBall(kind)
                || data.Items.Any(i => i.Loads is { } load && (load.Powder == kind || load.Ball == kind)) ? Shelf.Weapons
            : Shelf.Camp;
    }

    public override void _Ready()
    {
        Name = "CraftView";
        Craftbook.Load();
        Skin.Glass(this);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 9);
        AddChild(box);

        var top = new HBoxContainer();
        Skin.Head(_title, 19);
        _title.RemoveThemeStyleboxOverride("normal");
        top.AddChild(_title);
        top.AddChild(_find);
        _find.TextChanged += _ => Turn(_shelf);
        _find.TextSubmitted += _ => _find.ReleaseFocus();
        _find.GuiInput += e =>
        {
            // Or it would only move the focus, instead of closing the window.
            if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Tab or Key.Escape })
                _find.ReleaseFocus();
        };

        var now = new HBoxContainer();
        now.AddChild(_doing);
        now.AddChild(_stop);
        _stop.AddThemeFontSizeOverride("font_size", 14);
        _stop.Pressed += session.StopMaking;
        _now = now;

        _again.AddThemeConstantOverride("separation", Gap);
        _again.CustomMinimumSize = new Vector2(0, 38);
        var made = Skin.Caption("Made last");
        made.CustomMinimumSize = new Vector2(78, 0);
        made.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _again.AddChild(made);
        for (int i = 0; i < Craftbook.Remembers; i++)
        {
            int which = i;
            var tile = NewTile(_again, () => new Pick(Remembered(which)));
            tile.Box.CustomMinimumSize = new Vector2(38, 38);
            _recent.Add(tile);
        }

        var shelves = new HFlowContainer();
        shelves.AddThemeConstantOverride("h_separation", Gap);
        shelves.AddThemeConstantOverride("v_separation", Gap);
        foreach (var shelf in Enum.GetValues<Shelf>())
        {
            var button = new Button { Name = "Shelf" + shelf, Text = shelf.ToString(), ToggleMode = true, FocusMode = FocusModeEnum.None };
            button.AddThemeFontSizeOverride("font_size", 14);
            button.Pressed += () =>
            {
                _find.Text = "";
                Turn(shelf);
            };
            shelves.AddChild(_shelves[shelf] = button);
        }

        _grid.AddThemeConstantOverride("h_separation", Gap);
        _grid.AddThemeConstantOverride("v_separation", Gap);
        _scroll.AddChild(_grid);
        _hint.AddThemeFontSizeOverride("font_size", 15);
        _hint.AddThemeColorOverride("font_color", Skin.Bright with { A = 0.75f });

        foreach (var child in new Control[] { top, now, _progress, _again, shelves, _scroll, _hint, new HSeparator(), Below() })
            box.AddChild(child);
    }

    /// <summary>The part about what was chosen. It is always as high, so that the button to make it stays where it is.</summary>
    private Control Below()
    {
        var all = new VBoxContainer { CustomMinimumSize = new Vector2(0, 156) };
        all.AddThemeConstantOverride("separation", 8);
        var both = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        both.AddThemeConstantOverride("separation", 14);
        both.AddChild(_picture);
        var words = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        words.AddThemeConstantOverride("separation", 2);
        var head = new HBoxContainer { CustomMinimumSize = new Vector2(0, 34) };
        _name.AddThemeFontOverride("font", Skin.Title);
        _name.AddThemeFontSizeOverride("font_size", 20);
        head.AddChild(_name);
        head.AddChild(_like);
        _like.Icon = Skin.Icon("star", 20);
        _like.TooltipText = "Keep it among your favorites";
        _like.Pressed += () => Like(_pick);
        _tells.AddThemeFontSizeOverride("font_size", 13);
        _tells.AddThemeConstantOverride("line_spacing", -2);
        _tells.AddThemeColorOverride("font_color", Skin.Bright with { A = 0.75f });
        _needs.AddThemeConstantOverride("separation", 16);
        _needs.CustomMinimumSize = new Vector2(0, 28);
        foreach (var child in new Control[] { head, _tells, _needs })
            words.AddChild(child);
        both.AddChild(words);
        var buttons = new HBoxContainer();
        _where.AddThemeColorOverride("font_color", Short);
        _where.AddThemeFontSizeOverride("font_size", 14);
        _where.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        foreach (var child in new Control[] { _where, _less, _many, _more, _most, _make })
            buttons.AddChild(child);
        _less.Pressed += () => Count(_count - 1);
        _more.Pressed += () => Count(_count + 1);
        _most.Pressed += () => Count(Crafting.MostAtOnce);
        _make.Pressed += Make;
        all.AddChild(both);
        all.AddChild(buttons);
        return all;
    }

    private Tile NewTile(Container into, Func<Pick> what)
    {
        // Without focus, or the space bar would press the last button again.
        var box = new Button { ThemeTypeVariation = "Card", FocusMode = FocusModeEnum.None };
        var picture = new ItemPicture();
        picture.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.KeepSize, 5);
        var star = new TextureRect { Texture = Skin.Icon("star", 14), Modulate = Skin.Sun, MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(3, 3), Visible = false };
        box.AddChild(picture);
        box.AddChild(star);
        box.Pressed += () => Choose(what());
        box.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
                Like(what());
            else if (e is InputEventMouseButton { Pressed: true, DoubleClick: true, ButtonIndex: MouseButton.Left } && what() == _pick)
                Make();
        };
        box.MouseEntered += () =>
        {
            _over = what();
            Point();
        };
        box.MouseExited += () =>
        {
            if (_over == what())
                _over = null;
            Point();
        };
        into.AddChild(box);
        return new Tile(box, picture, star);
    }

    // --- What the player does ---------------------------------------------------------------------

    private Recipe? Remembered(int which) => which < Craftbook.Recent.Count && session.Data.Find(Craftbook.Recent[which]) is { } kind && session.Data.RecipeFor(kind) is { } recipe && Known(recipe) ? recipe : null;

    private void Choose(Pick pick)
    {
        if (pick is { Recipe: null, Slot: < 0 })
            return;
        if (pick != _pick)
            _count = 1;
        _pick = pick;
        Refresh();
    }

    private void Like(Pick pick)
    {
        if (pick.Recipe is not { } recipe)
            return;
        Craftbook.Like(recipe.Makes.Id);
        Refresh();
    }

    private void Count(int count)
    {
        _count = Math.Clamp(count, 1, Math.Max(1, Most(_pick)));
        Refresh();
    }

    /// <summary>Goes to a shelf, or to what was looked for, and chooses the first thing there that can be made.</summary>
    private void Turn(Shelf shelf)
    {
        _shelf = shelf;
        _shown = [];
        _scroll.ScrollVertical = 0;
        Arrange();
        if (!_shown.Contains(_pick) && _shown.Count > 0)
            (_pick, _count) = (_shown.Where(Can).Append(_shown[0]).First(), 1);
        Refresh();
    }

    private void Make()
    {
        if (!Can(_pick) || !Free(_pick))
            return;
        if (_pick.Recipe is { } recipe)
        {
            session.Craft(recipe, Math.Min(_count, Most(_pick)));
            Craftbook.Made(recipe.Makes.Id);
        }
        else
            session.Repair(_pick.Slot);
        _count = 1;
        Refresh();
    }

    /// <summary>Forgets what was looked for, as the pack was closed.</summary>
    public void Close()
    {
        _find.ReleaseFocus();
        if (_find.Text == "")
            return;
        _find.Text = "";
        Turn(_shelf);
    }

    // --- What is so -------------------------------------------------------------------------------

    private bool Known(Recipe recipe) => session.God || recipe.KnownTo(session.Known);

    private bool Here(Recipe recipe) => session.God || (recipe.AtBench ? Bench != null : !recipe.AtFire || _atFire);

    private IReadOnlyList<(ItemKind Kind, int Count)> Needs(Pick pick) => pick.Recipe?.Needs ?? (pick.Slot >= 0 && pick.Slot < session.Pack.Slots.Count ? Crafting.RepairCost(session.Data, session.Pack.Slots[pick.Slot]) : []);

    /// <summary>Whether everything for it is here.</summary>
    private bool Can(Pick pick) => Needs(pick) is { Count: > 0 } needs && (pick.Recipe is { } recipe ? Here(recipe) : Bench != null || session.God) && (session.God || needs.All(n => Have(n.Kind) >= n.Count));

    /// <summary>Whether nothing else is being made. More of the same is fine.</summary>
    private bool Free(Pick pick) => session.Making is not { } making || pick.Recipe != null && making.Recipe == pick.Recipe;

    /// <summary>How many can be made at once. What stands there afterwards is made one by one.</summary>
    private int Most(Pick pick) => pick.Recipe is not { Makes.Stands: null } recipe ? 1 : session.God ? Crafting.MostAtOnce : Math.Clamp(recipe.Needs.Min(n => Have(n.Kind) / n.Count), 1, Crafting.MostAtOnce);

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

    // --- What is seen -----------------------------------------------------------------------------

    private static bool Says(ItemKind kind, string words) => kind.Name.Contains(words, StringComparison.OrdinalIgnoreCase);

    /// <summary>What belongs on the shelf now.</summary>
    private IEnumerable<Pick> Wanted()
    {
        var data = session.Data;
        var known = data.Recipes.Where(Known);
        if (_find.Text.Trim() is { Length: > 0 } words)
            // What is called that comes before what is made of it.
            return known.Where(r => Says(r.Makes, words)).Concat(known.Where(r => !Says(r.Makes, words) && r.Needs.Any(n => Says(n.Kind, words)))).Select(r => new Pick(r));
        return _shelf switch
        {
            Shelf.Repair => Enumerable.Range(0, session.Pack.Slots.Count).Select(i => new Pick(null, i)).Where(p => Needs(p).Count > 0),
            Shelf.Favorites => known.Where(r => Craftbook.Favorites.Contains(r.Makes.Id)).OrderBy(r => ShelfOf(data, r.Makes)).Select(r => new Pick(r)),
            Shelf.Ready => known.OrderBy(r => ShelfOf(data, r.Makes)).Select(r => new Pick(r)).Where(Can),
            _ => known.Where(r => ShelfOf(data, r.Makes) == _shelf).Select(r => new Pick(r)),
        };
    }

    private Tile TileOf(Pick pick)
    {
        if (pick.Recipe is { } recipe)
        {
            while (_recipes.Count <= recipe.Index)
            {
                var next = session.Data.Recipes[_recipes.Count];
                var tile = NewTile(_grid, () => new Pick(next));
                tile.Picture.Show(next.Makes, next.Makes.Color);
                tile.Box.Name = "Recipe_" + next.Makes.Id;
                tile.Box.Visible = false;
                _recipes.Add(tile);
            }
            return _recipes[recipe.Index];
        }
        if (!_repairs.TryGetValue(pick.Slot, out var worn))
            _repairs[pick.Slot] = worn = NewTile(_grid, () => pick);
        return worn;
    }

    /// <summary>Puts on the shelf what belongs there, as large as fits.</summary>
    private void Arrange()
    {
        List<Pick> wanted = [.. Wanted()];
        // Nothing moves away from under the mouse: what can't be made any more only gets dark, and what is new comes last.
        if (_shelf == Shelf.Ready && _find.Text == "" && _shown.Count > 0 && _scroll.GetGlobalRect().HasPoint(GetGlobalMousePosition()))
            wanted = [.. _shown, .. wanted.Except(_shown)];
        if (_shown.SequenceEqual(wanted) && _shown.Count > 0)
            return;
        foreach (var tile in _recipes.Concat(_repairs.Values))
            tile.Box.Visible = false;
        _shown = wanted;
        static int Columns(int size) => (Wide + Gap) / (size + Gap);
        int size = Sizes.FirstOrDefault(s => Columns(s) * ((High + Gap) / (s + Gap)) >= wanted.Count, Sizes[^1]);
        _grid.Columns = Columns(size);
        for (int i = 0; i < wanted.Count; i++)
        {
            var tile = TileOf(wanted[i]);
            tile.Box.CustomMinimumSize = new Vector2(size, size);
            tile.Box.Visible = true;
            _grid.MoveChild(tile.Box, i);
        }
    }

    private bool Liked(Pick pick) => pick.Recipe is { } recipe && Craftbook.Favorites.Contains(recipe.Makes.Id);

    private string NameOf(Pick pick) => pick.Recipe is { } recipe ? (recipe.Count > 1 ? $"{recipe.Count} " : "") + recipe.Makes.Name
        : pick.Slot >= 0 && session.Pack.Slots[pick.Slot] is { Empty: false } tool ? $"{session.Data.NameOf(tool)}, {PackView.Amount(session.Data.KindOf(tool), tool)} left" : "";

    /// <summary>Says what the mouse points at, or why a shelf is empty.</summary>
    private void Point() => _hint.Text = _over is { } over && NameOf(over) is { Length: > 0 } name ? name
        : _shown.Count > 0 ? session.Data.Recipes.Any(r => !Known(r)) ? "Pick up new materials to find out what else can be made" : ""
        : _find.Text != "" ? "You know nothing like that yet"
        : _shelf switch { Shelf.Favorites => "Right-click anything you can make to keep it here", Shelf.Repair => "Nothing in your pack is worn", Shelf.Ready => "There is nothing you can make right now", _ => "You know nothing of this kind yet" };

    private void Refresh()
    {
        _title.Text = session.God ? "Make anything" : Bench != null ? "At the workbench" : "Make by hand";
        var making = session.Making;
        _doing.Text = making != null ? Doing(0).Split(" 0%")[0] : "Not making anything";
        _stop.Disabled = making == null;
        _now.Modulate = _progress.Modulate = Colors.White with { A = making == null ? 0.45f : 1f };
        Arrange();
        // Something was repaired or thrown away, or nothing was chosen yet.
        if (Needs(_pick).Count == 0)
            (_pick, _count) = (_shown.Count > 0 ? _shown[0] : default, 1);
        foreach (var (shelf, button) in _shelves)
            button.SetPressedNoSignal(shelf == _shelf && _find.Text == "");
        foreach (var pick in _shown)
        {
            var tile = TileOf(pick);
            if (pick.Slot >= 0 && session.Pack.KindIn(pick.Slot) is { } worn)
                tile.Picture.Show(worn, session.Data.ColorOf(session.Pack.Slots[pick.Slot]));
            tile.Look(pick == _pick, Can(pick), Liked(pick));
        }
        for (int i = 0; i < _recent.Count; i++)
        {
            var recipe = Remembered(i);
            _recent[i].Box.Visible = recipe != null;
            if (recipe == null)
                continue;
            _recent[i].Picture.Show(recipe.Makes, recipe.Makes.Color);
            _recent[i].Look(false, Can(new Pick(recipe)), false);
        }
        Point();
        Describe();
    }

    private void Describe()
    {
        var needs = Needs(_pick);
        bool any = needs.Count > 0, can = Can(_pick);
        var kind = _pick.Recipe?.Makes ?? (any ? session.Pack.KindIn(_pick.Slot) : null);
        _picture.Visible = _like.Visible = kind != null;
        _like.Visible &= _pick.Recipe != null;
        _like.Modulate = Liked(_pick) ? Skin.Sun : Skin.Bright with { A = 0.35f };
        if (kind != null)
            _picture.Show(kind, _pick.Slot >= 0 ? session.Data.ColorOf(session.Pack.Slots[_pick.Slot]) : kind.Color);
        _name.Text = any ? NameOf(_pick) : "";
        _tells.Text = kind != null && Tells?.Invoke(kind) is { Length: > 0 } tells ? $"{char.ToUpperInvariant(tells[0])}{Controls.Say(tells)[1..]}" : "";
        while (_needed.Count < needs.Count)
        {
            var box = new HBoxContainer();
            var picture = new ItemPicture { CustomMinimumSize = new Vector2(28, 28) };
            var text = new Label();
            text.AddThemeFontSizeOverride("font_size", 14);
            box.AddChild(picture);
            box.AddChild(text);
            _needs.AddChild(box);
            _needed.Add(new Need(box, picture, text));
        }
        for (int i = 0; i < _needed.Count; i++)
        {
            var (box, picture, text) = _needed[i];
            box.Visible = i < needs.Count;
            if (!box.Visible)
                continue;
            var (what, count) = needs[i];
            picture.Show(what, what.Color);
            text.Text = $"{what.Name} {Have(what)}/{count * _count}";
            text.AddThemeColorOverride("font_color", session.God || Have(what) >= count * _count ? Enough : Short);
        }
        bool bench = any && !session.God && Bench == null && _pick.Recipe is not { AtBench: false }, fire = !session.God && _pick.Recipe is { AtFire: true } && !_atFire;
        _where.Text = bench ? "Only at a workbench" : fire ? "Only at a burning fire" : any && can && !Free(_pick) && (_pick.Recipe != null || session.Making?.Recipe != null) ? "Something else is being made" : "";
        int most = Most(_pick);
        _count = Math.Clamp(_count, 1, most);
        _many.Text = $"{_count}";
        _less.Disabled = _count <= 1;
        _more.Disabled = _most.Disabled = !can || _count >= most;
        _less.Visible = _more.Visible = _most.Visible = _many.Visible = _pick.Recipe is { Makes.Stands: null };
        _make.Text = _pick.Slot >= 0 ? "Repair" : "Make";
        _make.Disabled = !can || !Free(_pick);
    }

    // --- For the automated checks -----------------------------------------------------------------

    /// <summary>What can't be made right now, and the button of everything else.</summary>
    public (List<string> Barred, Action<Recipe> Press) Offers()
    {
        Refresh();
        return ([.. session.Data.Recipes.Where(r => !Known(r) || !Can(new Pick(r)) || !Free(new Pick(r))).Select(r => r.Makes.Name)], r =>
        {
            Choose(new Pick(r));
            _make.EmitSignal(BaseButton.SignalName.Pressed);
        });
    }

    /// <summary>Where something lies on the screen, or null if it isn't on the shelf that is open.</summary>
    public Vector2? PlaceOf(Recipe recipe) => _shown.Contains(new Pick(recipe)) ? TileOf(new Pick(recipe)).Box.GetGlobalRect().GetCenter() : null;

    /// <summary>What is on the shelf that is open, and whether all of it is seen without scrolling.</summary>
    public (List<Recipe> Things, bool Whole) Open => ([.. _shown.Where(p => p.Recipe != null).Select(p => p.Recipe!)], _grid.GetCombinedMinimumSize().Y <= High);

    /// <summary>Opens the shelf with what is worn, chooses what lies in a slot of the pack, and presses the button.</summary>
    public void Mend(int slot)
    {
        Turn(Shelf.Repair);
        Choose(new Pick(null, slot));
        _make.EmitSignal(BaseButton.SignalName.Pressed);
    }

    public Vector2 MakeButton => _make.GetGlobalRect().GetCenter();
}
