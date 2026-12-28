using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Server;
using Cloudwall.Server;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The airships that the player thought up. They lie on their own computer, beside the settings.</summary>
public static class Designs
{
    private const string Section = "designs";
    private static ConfigFile? _file;

    /// <summary>Empty for automated checks without a file of their own, for which they are gone afterwards.</summary>
    private static string Path => Settings.File == "" ? "" : Settings.File.GetBaseDir().PathJoin("designs.cfg");

    private static ConfigFile File
    {
        get
        {
            if (_file != null)
                return _file;
            _file = new ConfigFile();
            if (Path != "" && _file.Load(Path) is not (Error.Ok or Error.FileNotFound) and var error)
                GD.PrintErr($"The designs could not be read: {error}");
            return _file;
        }
    }

    /// <summary>Everyone can start with these.</summary>
    public static IEnumerable<ShipDesign> Ready(GameData data)
    {
        IEnumerable<(string, IReadOnlyList<(PieceKind Kind, Place At)>?)> all = [("Small airship", TestShip.Small(data)), ("Raider", PirateShip.Plan(data)), .. PirateFleet.Names.Select(n => (char.ToUpperInvariant(n[0]) + n[1..], (IReadOnlyList<(PieceKind Kind, Place At)>?)PirateFleet.PiecesOf(n, data)))];
        foreach (var (name, plan) in all)
            if (plan != null && plan.All(p => p.Kind != null) && ShipDesign.Of(name, plan, data.Hulls) is { } design)
                yield return design;
    }

    public static IEnumerable<ShipDesign> Own(GameData data) => !File.HasSection(Section) ? []
        : File.GetSectionKeys(Section).Order().Select(n => ShipDesign.Read(n, File.GetValue(Section, n, "").AsString(), data)).OfType<ShipDesign>();

    public static void Keep(ShipDesign design)
    {
        File.SetValue(Section, design.Name, design.Write());
        Save();
    }

    public static void Forget(string name)
    {
        if (!File.HasSectionKey(Section, name))
            return;
        File.EraseSectionKey(Section, name);
        Save();
    }

    private static void Save()
    {
        if (Path != "" && File.Save(Path) is not Error.Ok and var error)
            GD.PrintErr($"The designs could not be saved: {error}");
    }
}

/// <summary>Where players choose what to build an airship of, see what their ship is like so far, and keep whole ships as designs.</summary>
public partial class BuildMenu(ClientSession session, BuildView build) : PanelContainer
{
    private static readonly Color Enough = new(1f, 1f, 1f, 0.75f), Short = new(1f, 0.6f, 0.4f), Good = new(0.55f, 1f, 0.6f);
    /// <summary>How close to a ship of theirs someone has to be for it to be the one that is meant.</summary>
    private const float Near = 30f;

    private readonly List<(PieceKind Kind, Label Cost)> _cards = [];
    private readonly Label _ship = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(0f, 128f) }, _told = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly VBoxContainer _designs = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly LineEdit _name = new() { Name = "DesignName", PlaceholderText = "Name of the design", MaxLength = ShipDesign.LongestName, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly Button _save = new() { Name = "SaveDesign", Text = "Save this ship", FocusMode = FocusModeEnum.None };
    private double _wait;

    public BuildMenu() : this(null!, null!) { }

    /// <summary>Something was chosen, or the player is done here.</summary>
    public event Action? Closed;

    private static Label Small(string text, int size = 13)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    private static Label Head(string text)
    {
        var label = new Label { Text = text };
        Skin.Head(label, 19);
        return label;
    }

    public override void _Ready()
    {
        Name = "BuildMenu";
        Visible = false;
        AddThemeStyleboxOverride("panel", Skin.Window(18f));
        (GrowHorizontal, GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
        SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        var both = new HBoxContainer();
        both.AddThemeConstantOverride("separation", 26);
        AddChild(both);

        var left = new VBoxContainer();
        left.AddThemeConstantOverride("separation", 10);
        both.AddChild(left);
        left.AddChild(Head("Build an airship"));
        var grid = new GridContainer { Columns = 8 };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 8);
        left.AddChild(grid);
        // What only ships have comes first, in the order in which one is built.
        foreach (var kind in session.Data.Pieces.Where(k => k.OnShips && session.Data.RecipeFor(k.Item) != null).OrderBy(k => k.OnLand))
            grid.AddChild(Card(kind));
        var hint = Small("Begin with a keel on open ground. Everything else holds on to it. Pillars make masts: sails hang on them, and balloons go on top. Each balloon lifts 300 kg.");
        (hint.HorizontalAlignment, hint.CustomMinimumSize) = (HorizontalAlignment.Left, new Vector2(900f, 0f));
        hint.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 0.65f));
        left.AddChild(hint);

        var right = new VBoxContainer { CustomMinimumSize = new Vector2(370f, 0f) };
        right.AddThemeConstantOverride("separation", 10);
        both.AddChild(right);
        right.AddChild(Head("Your ship"));
        right.AddChild(_ship);
        var keep = new HBoxContainer();
        keep.AddChild(_name);
        keep.AddChild(_save);
        right.AddChild(keep);
        _save.Pressed += Keep;
        _name.TextSubmitted += _ => Keep();
        _told.AddThemeColorOverride("font_color", Good);
        right.AddChild(_told);
        right.AddChild(Head("Designs"));
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0f, 210f), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _designs.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_designs);
        right.AddChild(scroll);
    }

    private Button Card(PieceKind kind)
    {
        // Without focus, or the space bar would press the last one again.
        var card = new Button { Name = "Piece_" + kind.Item.Id, CustomMinimumSize = new Vector2(116f, 128f), FocusMode = FocusModeEnum.None };
        card.Pressed += () =>
        {
            build.Choose(kind);
            Closed?.Invoke();
        };
        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        box.SetAnchorsPreset(LayoutPreset.FullRect);
        box.AddThemeConstantOverride("separation", 0);
        var picture = new ItemPicture { CustomMinimumSize = new Vector2(52f, 52f), SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        picture.Show(kind.Item, kind.Item.Color);
        box.AddChild(picture);
        box.AddChild(Small(kind.Item.Name, 14));
        box.AddChild(Small(kind.Lift > 0 ? $"{kind.Item.Grams / 1000} kg, lifts {kind.Lift}" : $"{kind.Item.Grams / 1000} kg", 12));
        var cost = Small("", 12);
        box.AddChild(cost);
        card.AddChild(box);
        _cards.Add((kind, cost));
        return card;
    }

    public void Open()
    {
        (_told.Text, _wait, Visible) = ("", 0.0, true);
        ShowDesigns();
        Refresh();
    }

    public void Close()
    {
        _name.ReleaseFocus();
        Visible = false;
    }

    public override void _Process(double delta)
    {
        if (!Visible || (_wait -= delta) > 0)
            return;
        _wait = 0.25;
        Refresh();
    }

    /// <summary>The ship they stand on, or else the nearest one of theirs.</summary>
    private Building? Ship => build.OwnShip(Near)?.Home;

    private void Refresh()
    {
        foreach (var (kind, cost) in _cards)
        {
            cost.Text = string.Join(", ", session.Data.RecipeFor(kind.Item)!.Needs.Select(n => $"{n.Count} {n.Kind.Name.ToLowerInvariant()}"));
            cost.AddThemeColorOverride("font_color", build.Lacks([kind]).Count == 0 ? Enough : Short);
        }
        var ship = Ship;
        _ship.Text = ship == null ? "None of your ships is near. Choose a keel to begin one, or build one of the designs below." : string.Join('\n', Describe(ship, session.Data));
        _save.Disabled = ship == null;
    }

    /// <summary>What a ship is like, and what it still needs to fly.</summary>
    public static IEnumerable<string> Describe(Building hull, GameData data)
    {
        var rules = data.Ships!;
        var shape = ShipShape.Of(hull);
        var (x0, x1, z0, z1) = hull.Span();
        yield return $"{hull.Pieces.Count} of {rules.Pieces} pieces, {(z1 - z0) * PieceForm.Grid:0} m long and {(x1 - x0) * PieceForm.Grid:0} m wide";
        yield return $"Weighs {shape.Grams / 1000} kg, and its balloons lift {shape.LiftGrams / 1000} kg";
        yield return Flies(shape, data);
        if (shape.Engines + shape.Sails > 0f)
            yield return string.Join(", ", new[] { shape.Engines > 0f ? $"{rules.Speed(shape.Engines, shape) * 3.6f:0} km/h with engines" : "", shape.Sails > 0f ? $"up to {rules.Speed(shape.Sails, shape) * 3.6f:0} km/h with sails" : "" }.Where(t => t != "")) is var speed
                ? char.ToUpperInvariant(speed[0]) + speed[1..] : "";
        if (!shape.Helm || shape.Engines + shape.Sails <= 0f)
            yield return "Still needs " + string.Join(" and ", new[] { shape.Helm ? "" : "a helm to steer it", shape.Engines + shape.Sails > 0f ? "" : "a sail or an engine" }.Where(t => t != ""));
    }

    public static string Flies(in ShipShape shape, GameData data)
    {
        if (data.Ships!.Rise(shape) > 0.05f)
            return $"It flies, and climbs {data.Ships.Rise(shape):0.0} m a second";
        int lift = Math.Max(1, data.Pieces.Max(p => p.Lift)), more = (int)(Math.Max(0L, shape.Grams - shape.LiftGrams) / (lift * 1000L)) + 1;
        return $"Too heavy to fly: {more} more balloon{(more > 1 ? "s" : "")}";
    }

    private void Keep()
    {
        string name = _name.Text.Trim();
        var ship = Ship;
        bool good = name != "" && ship != null && !Designs.Ready(session.Data).Any(d => d.Name == name);
        if (good && ShipDesign.Of(name, ship!, session.Data.Hulls) is { } design)
        {
            Designs.Keep(design);
            _name.Text = "";
            ShowDesigns();
        }
        else
            good = false;
        _told.Text = good ? $"\"{name}\" is saved." : name == "" ? "Give the design a name first." : ship == null ? "None of your ships is near." : "Choose another name.";
        _told.AddThemeColorOverride("font_color", good ? Good : Short);
        _name.ReleaseFocus();
    }

    private void ShowDesigns()
    {
        foreach (var old in _designs.GetChildren())
        {
            _designs.RemoveChild(old);
            old.QueueFree();
        }
        foreach (var (design, own) in Designs.Own(session.Data).Select(d => (d, true)).Concat(Designs.Ready(session.Data).Select(d => (d, false))))
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            text.AddThemeConstantOverride("separation", 0);
            text.AddChild(new Label { Text = design.Name });
            var takes = Small($"{design.Pieces.Count} pieces: " + string.Join(", ", ShipDesign.Needs(design.Pieces.Select(p => p.Kind), session.Data).Select(n => $"{n.Count} {n.Kind.Name.ToLowerInvariant()}")), 12);
            takes.HorizontalAlignment = HorizontalAlignment.Left;
            takes.AddThemeColorOverride("font_color", Enough);
            text.AddChild(takes);
            row.AddChild(text);
            var make = new Button { Name = "Design_" + design.Name.ValidateNodeName(), Text = "Build", FocusMode = FocusModeEnum.None, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            make.Pressed += () =>
            {
                build.Choose(design);
                Closed?.Invoke();
            };
            row.AddChild(make);
            if (own)
            {
                var away = new Button { Text = "X", TooltipText = "Forget this design", FocusMode = FocusModeEnum.None, SizeFlagsVertical = SizeFlags.ShrinkCenter };
                away.Pressed += () =>
                {
                    // Not by one careless click
                    if (away.Text == "X")
                    {
                        away.Text = "Sure?";
                        return;
                    }
                    Designs.Forget(design.Name);
                    ShowDesigns();
                };
                row.AddChild(away);
            }
            _designs.AddChild(row);
        }
    }
}
