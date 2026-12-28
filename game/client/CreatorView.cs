using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Game.Client.People;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// Where someone makes who they are: they pull their face and body into shape with the mouse, or use the sliders beside it. What comes out is theirs for good in
/// every world that they join with it, so this can only be opened before.
/// </summary>
public partial class CreatorView(TitleScene scene, Guise start) : Control
{
    public CreatorView() : this(null!, Guise.Plain(Figure.Man)) { }

    /// <summary>Someone is done here. Null if they want to stay as they were.</summary>
    public event Action<Guise?>? Done;

    /// <summary>What it looks like now.</summary>
    public Guise Guise { get; private set; } = start;

    private static readonly string[] Pages = ["Body", "Head", "Eyes", "Nose", "Mouth", "Jaw", "Skin", "Hair", "Beard", "Sculpt"];
    private readonly Dictionary<string, Control> _pages = [];
    private readonly Dictionary<string, Button> _tabs = [];
    /// <summary>Show what is chosen, after it was changed from elsewhere.</summary>
    private readonly List<Action> _show = [];
    private readonly List<Guise> _before = [];
    private readonly Label _part = new() { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
    private Button _undo = null!;
    private PanelContainer _window = null!;
    private bool _showing;

    private float _turn = 0.35f, _close = 0f;
    private Vector2 _mouse;
    private Task<Likeness.Draft>? _work;
    private Guise _shown = start;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _window = new PanelContainer { AnchorBottom = 1f, OffsetLeft = 24f, OffsetTop = 24f, OffsetBottom = -24f, CustomMinimumSize = new Vector2(500, 0) };
        _window.AddThemeStyleboxOverride("panel", Skin.Window(18f));
        AddChild(_window);
        var all = Column(10);
        _window.AddChild(all);
        var head = new Label { Text = "Your character" };
        Skin.Head(head, 24);
        all.AddChild(head);

        var figures = Line(10);
        var either = new ButtonGroup();
        foreach (var figure in new[] { Figure.Man, Figure.Woman })
        {
            var choice = new Button { Name = "Figure" + figure, Text = figure.ToString(), ToggleMode = true, ButtonGroup = either, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 40) };
            choice.Pressed += () => Set(Guise.As(figure));
            _show.Add(() => choice.SetPressedNoSignal(Guise.Figure == figure));
            figures.AddChild(choice);
        }
        all.AddChild(figures);
        var selfie = Press("Selfie", "Make me from my photos", TakeSelfie);
        all.AddChild(selfie);

        var tabs = new GridContainer { Columns = 5 };
        tabs.AddThemeConstantOverride("h_separation", 6);
        tabs.AddThemeConstantOverride("v_separation", 6);
        all.AddChild(tabs);
        var one = new ButtonGroup();
        foreach (string page in Pages)
        {
            var tab = _tabs[page] = new Button { Name = "Tab" + page, Text = page, ToggleMode = true, ButtonGroup = one, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(86, 36) };
            tab.Pressed += () => Open(page);
            tabs.AddChild(tab);
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill, Visible = false };
            var rows = Column(7);
            rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            scroll.AddChild(rows);
            all.AddChild(scroll);
            _pages[page] = scroll;
        }
        Fill();

        var small = new Label { Text = "Pull any part of the face or body with the mouse. Pull beside it to turn around, and use the wheel to come closer. A right-click on a slider puts it back to the middle.", AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1f, 1f, 1f, 0.7f) };
        small.AddThemeFontSizeOverride("font_size", 13);
        all.AddChild(small);
        var last = new Label { Text = "In every world you join, you stay who you were when you first came. This can't be changed there.", AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1f, 0.85f, 0.4f) };
        last.AddThemeFontSizeOverride("font_size", 14);
        all.AddChild(last);

        var tools = Line(8);
        _undo = Press("Undo", "Undo", Undo);
        tools.AddChild(_undo);
        tools.AddChild(Press("Random", "Somebody", () => Set(Guise.Any(Guise.Figure, Random.Shared))));
        tools.AddChild(Press("Plain", "Start over", () => Set(Guise.Plain(Guise.Figure))));
        all.AddChild(tools);
        var end = Line(8);
        end.AddChild(Press("CreatorBack", "Back", () => Done?.Invoke(null)));
        var done = Press("CreatorDone", "This is me", () => Done?.Invoke(Guise));
        done.AddThemeFontOverride("font", Skin.Title);
        done.SizeFlagsStretchRatio = 2f;
        end.AddChild(done);
        all.AddChild(end);

        _part.AddThemeFontSizeOverride("font_size", 18);
        AddChild(_part);
        scene.Show(Guise);
        Open("Body");
        ShowAll();
    }

    /// <summary>Someone gives photos of themselves instead, and goes on from what comes out.</summary>
    private void TakeSelfie()
    {
        if (_selfie != null)
            return;
        _selfie = new Selfie.SelfieView(Guise) { AnchorBottom = 1f, OffsetLeft = 24f, OffsetTop = 24f, OffsetBottom = -24f, CustomMinimumSize = new Vector2(500, 0) };
        _selfie.Done += made =>
        {
            _selfie?.QueueFree();
            _selfie = null;
            _window.Visible = true;
            if (made == null)
                return;
            Set(made);
            Open("Head");
            _turn = 0.35f;
        };
        _window.Visible = false;
        Open("Head");
        AddChild(_selfie);
    }

    private Selfie.SelfieView? _selfie;

    // --- Changing ------------------------------------------------------------------------------

    /// <param name="step">Whether this can be undone by itself, instead of along with what went before.</param>
    private void Set(Guise guise, bool step = true)
    {
        if (guise.Equals(Guise))
            return;
        if (step)
            Remember();
        Guise = guise;
        ShowAll();
    }

    private void Remember()
    {
        if (_before.Count > 0 && _before[^1].Equals(Guise))
            return;
        _before.Add(Guise);
        if (_before.Count > 200)
            _before.RemoveAt(0);
    }

    private void Undo()
    {
        while (_before.Count > 0)
        {
            var was = _before[^1];
            _before.RemoveAt(_before.Count - 1);
            if (was.Equals(Guise))
                continue;
            Guise = was;
            break;
        }
        ShowAll();
    }

    private void ShowAll()
    {
        _showing = true;
        foreach (var show in _show)
            show();
        _undo.Disabled = _before.Count == 0;
        _showing = false;
    }

    private void Open(string page)
    {
        foreach (var (name, its) in _pages)
        {
            its.Visible = name == page;
            _tabs[name].SetPressedNoSignal(name == page);
        }
        _free = page == "Sculpt";
        _over = null;
        _close = page == "Body" ? 0f : 1f;
        if (page != "Body" && MathF.Abs(Mathf.Wrap(_turn, -Mathf.Pi, Mathf.Pi)) > 1.3f)
            _turn = 0.35f;
    }

    // --- What there is to choose ---------------------------------------------------------------

    private static VBoxContainer Column(int apart)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", apart);
        return column;
    }

    private static HBoxContainer Line(int apart)
    {
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", apart);
        return line;
    }

    private static Button Press(string name, string text, Action does)
    {
        var button = new Button { Name = name, Text = text, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 42) };
        button.Pressed += does;
        return button;
    }

    private void Slide(string page, string name, string text, float least, Func<float> get, Func<float, Guise> with)
    {
        var row = Line(12);
        row.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(168, 0) });
        var slider = new HSlider { Name = name, MinValue = least, MaxValue = 1, Step = 0.01, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(0, 26), TicksOnBorders = false, TickCount = least < 0f ? 3 : 0 };
        slider.DragStarted += Remember;
        slider.ValueChanged += value =>
        {
            if (!_showing)
                Set(with((float)value), step: false);
        };
        slider.GuiInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                Set(with(0f));
        };
        _show.Add(() => slider.SetValueNoSignal(get()));
        row.AddChild(slider);
        _pages[page].GetChild(0).AddChild(row);
    }

    private void Slide(string page, params (Shape Shape, string Text)[] shapes)
    {
        foreach (var (shape, text) in shapes)
            Slide(page, shape.ToString(), text, -1f, () => Guise[shape], v => Guise.With(shape, v));
    }

    private void Slide(string page, params (Mark Mark, string Text)[] marks)
    {
        foreach (var (mark, text) in marks)
            Slide(page, mark.ToString(), text, 0f, () => Guise[mark], v => Guise.With(mark, v));
    }

    private GridContainer Choose<T>(string page, T[] all, Func<T> get, Func<T, Guise> with) where T : struct, Enum
    {
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        foreach (var one in all)
        {
            var choice = new Button { Name = typeof(T).Name + one, Text = Handle.Words(one.ToString()), ToggleMode = true, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(106, 34), ClipText = true };
            choice.AddThemeFontSizeOverride("font_size", 14);
            choice.Pressed += () =>
            {
                Set(with(one));
                ShowAll();
            };
            _show.Add(() => choice.SetPressedNoSignal(EqualityComparer<T>.Default.Equals(get(), one)));
            grid.AddChild(choice);
        }
        _pages[page].GetChild(0).AddChild(grid);
        return grid;
    }

    /// <summary>So many that only one sort of them is shown at a time.</summary>
    private static readonly (string Name, HairStyle[] Are)[] Hairs =
    [
        ("Shaved", [HairStyle.Bald, HairStyle.Shaved, HairStyle.Buzz, HairStyle.Fade, HairStyle.Undercut, HairStyle.SlickUndercut, HairStyle.Mohawk, HairStyle.LibertySpikes, HairStyle.WarriorBraid, HairStyle.TopKnot, HairStyle.Balding, HairStyle.CombOver, HairStyle.Tonsure]),
        ("Short", [HairStyle.Crop, HairStyle.Messy, HairStyle.SidePart, HairStyle.SweptBack, HairStyle.Quiff, HairStyle.Pompadour, HairStyle.FlatTop, HairStyle.FauxHawk, HairStyle.Spikes, HairStyle.Bowl, HairStyle.Pixie, HairStyle.Sweep, HairStyle.Curtains]),
        ("Long", [HairStyle.Bob, HairStyle.Shoulder, HairStyle.Long, HairStyle.LongBack, HairStyle.Hime, HairStyle.Shag, HairStyle.Mullet, HairStyle.Mane, HairStyle.Waves]),
        ("Curly", [HairStyle.Curls, HairStyle.Afro, HairStyle.Ringlets, HairStyle.LongCurls, HairStyle.Puffs, HairStyle.ShortDreads, HairStyle.Dreads, HairStyle.TiedDreads]),
        ("Tied", [HairStyle.Ponytail, HairStyle.HighTail, HairStyle.LowTail, HairStyle.SideTail, HairStyle.BubbleTail, HairStyle.HalfUp, HairStyle.Pigtails, HairStyle.Bun, HairStyle.LowBun, HairStyle.SpaceBuns]),
        ("Braided", [HairStyle.Braid, HairStyle.TwinBraids, HairStyle.CrownBraid, HairStyle.BoxBraids, HairStyle.Cornrows]),
    ];

    private void ChooseHair()
    {
        var sorts = new GridContainer { Columns = 6 };
        sorts.AddThemeConstantOverride("h_separation", 4);
        _pages["Hair"].GetChild(0).AddChild(sorts);
        var one = new ButtonGroup();
        var all = new List<(Button Sort, GridContainer Grid, HairStyle[] Are)>();
        foreach (var (name, are) in Hairs)
        {
            var sort = new Button { Name = "Hairs" + name, Text = name, ToggleMode = true, ButtonGroup = one, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(68, 34) };
            sort.AddThemeFontSizeOverride("font_size", 14);
            sorts.AddChild(sort);
            var grid = Choose("Hair", are, () => Guise.Hair, h => Guise.With(h));
            sort.Pressed += () => Sort(grid);
            all.Add((sort, grid, are));
        }
        void Sort(GridContainer shown)
        {
            foreach (var (sort, grid, _) in all)
            {
                grid.Visible = grid == shown;
                sort.SetPressedNoSignal(grid == shown);
            }
        }
        // The sort of what they have, whenever that has become another
        HairStyle? last = null;
        _show.Add(() =>
        {
            if (last != Guise.Hair)
                Sort(all.First(a => a.Are.Contains(Guise.Hair)).Grid);
            last = Guise.Hair;
        });
    }

    /// <summary>Whether what is pulled on one side of the head happens on the other side too.</summary>
    private bool _alike = true;
    /// <summary>Whether places of the head are pulled freely, instead of what changes shapes.</summary>
    private bool _free;
    /// <summary>What was pulled last, for the sliders.</summary>
    private (Handle Part, float Side) _chosen = (Handle.Free[(int)Spot.Cheekbone], 1f);

    private void FillSculpt()
    {
        var rows = _pages["Sculpt"].GetChild(0);
        rows.AddChild(new Label { Text = "Take hold of any place on the head and pull it wherever you want. Turn around to pull it forward or back. This comes on top of all the other pages.", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        var alike = new CheckButton { Name = "SculptAlike", Text = "Both sides alike", ButtonPressed = _alike, FocusMode = FocusModeEnum.None };
        alike.Toggled += on =>
        {
            _alike = on;
            ShowAll();
        };
        rows.AddChild(alike);
        var name = new Label { Name = "SculptPlace" };
        name.AddThemeFontSizeOverride("font_size", 20);
        _show.Add(() => name.Text = _chosen.Part.Name + (_chosen.Part.Spot < Guise.FirstPair || _alike ? "" : _chosen.Side < 0f ? ", right side" : ", left side"));
        rows.AddChild(name);
        Pulled Now() => Guise.At(_chosen.Part.Spot!.Value, _chosen.Side < 0f);
        Guise To(Func<Pulled, Pulled> change)
        {
            var spot = _chosen.Part.Spot!.Value;
            var to = change(Now());
            var made = Guise.With(to);
            return _alike && spot >= Guise.FirstPair ? made.With(to with { Right = !to.Right }) : made;
        }
        Slide("Sculpt", "SculptX", "Outwards", -1f, () => Now().X, v => To(p => p with { X = v }));
        Slide("Sculpt", "SculptY", "Up", -1f, () => Now().Y, v => To(p => p with { Y = v }));
        Slide("Sculpt", "SculptZ", "Forward", -1f, () => Now().Z, v => To(p => p with { Z = v }));
        var line = Line(8);
        line.AddChild(Press("SculptRest", "Put this place back", () => Set(To(p => p with { X = 0f, Y = 0f, Z = 0f }))));
        var smooth = Press("SculptSmooth", "Put all back", () => Set(Guise.Smooth()));
        _show.Add(() => smooth.Disabled = !Guise.Sculpted);
        line.AddChild(smooth);
        rows.AddChild(line);
        // The same on both sides from now on, however it was before
        var mirror = Line(8);
        foreach (bool right in new[] { false, true })
            mirror.AddChild(Press(right ? "SculptFromRight" : "SculptFromLeft", right ? "Right side to the left" : "Left side to the right", () => Set(Handle.Free.Where(h => h.Spot >= Guise.FirstPair).Aggregate(Guise, (g, h) => g.With(g.At(h.Spot!.Value, right) with { Right = !right })))));
        rows.AddChild(mirror);
    }

    /// <summary>Noses to begin with. What isn't named is as usual.</summary>
    private static readonly (string Name, (Shape Shape, float Much)[] Is)[] Noses =
    [
        ("Straight", []),
        ("Greek", [(Shape.NoseBridge, 0.9f), (Shape.BridgeHump, 0.25f), (Shape.NoseWidth, -0.25f), (Shape.BridgeWidth, 0.1f)]),
        ("Roman", [(Shape.BridgeHump, 0.85f), (Shape.NoseBridge, 0.5f), (Shape.NoseLength, 0.35f), (Shape.NoseTip, -0.35f), (Shape.NoseOut, 0.25f)]),
        ("Hawk", [(Shape.BridgeHump, 1f), (Shape.NoseTip, -0.9f), (Shape.NoseLength, 0.5f), (Shape.NoseOut, 0.45f), (Shape.NoseWidth, -0.35f), (Shape.BridgeWidth, -0.4f)]),
        ("Button", [(Shape.NoseLength, -0.55f), (Shape.NoseTip, 0.5f), (Shape.TipSize, 0.35f), (Shape.BridgeHump, -0.4f), (Shape.NoseBridge, -0.35f), (Shape.NoseWidth, -0.2f)]),
        ("Snub", [(Shape.NoseTip, 1f), (Shape.BridgeHump, -0.8f), (Shape.NoseLength, -0.35f), (Shape.NoseOut, 0.1f)]),
        ("Broad", [(Shape.NoseWidth, 0.8f), (Shape.Nostrils, 0.6f), (Shape.BridgeWidth, 0.6f), (Shape.TipSize, 0.4f), (Shape.NoseBridge, -0.3f)]),
        ("Flat", [(Shape.NoseBridge, -0.9f), (Shape.NoseOut, -0.5f), (Shape.NoseWidth, 0.45f), (Shape.BridgeWidth, 0.5f)]),
        ("Slim", [(Shape.NoseWidth, -0.75f), (Shape.BridgeWidth, -0.7f), (Shape.TipSize, -0.5f), (Shape.Nostrils, -0.5f), (Shape.NoseBridge, 0.3f)]),
        ("Bulbous", [(Shape.TipSize, 1f), (Shape.NoseWidth, 0.4f), (Shape.NoseOut, 0.25f), (Shape.Nostrils, 0.4f)]),
        ("Long", [(Shape.NoseLength, 0.9f), (Shape.NoseOut, 0.35f), (Shape.NoseBridge, 0.3f), (Shape.NoseTip, -0.2f)]),
        ("Broken", [(Shape.Crooked, 0.9f), (Shape.BridgeHump, 0.45f), (Shape.BridgeWidth, 0.45f), (Shape.NoseWidth, 0.2f)]),
    ];

    private static readonly (string Name, (Shape Shape, float Much)[] Is)[] Faces =
    [
        ("Oval", []),
        ("Round", [(Shape.HeadWidth, 0.35f), (Shape.FaceLength, -0.6f), (Shape.CheekFullness, 0.7f), (Shape.JawWidth, 0.1f), (Shape.JawAngle, -0.5f), (Shape.ChinLength, -0.4f)]),
        ("Square", [(Shape.JawWidth, 0.6f), (Shape.JawAngle, 0.8f), (Shape.ChinWidth, 0.7f), (Shape.Temples, 0.3f), (Shape.JawHeight, -0.3f)]),
        ("Heart", [(Shape.Temples, 0.6f), (Shape.CheekBones, 0.5f), (Shape.JawWidth, -0.6f), (Shape.ChinWidth, -0.6f), (Shape.ChinLength, 0.2f)]),
        ("Diamond", [(Shape.CheekBones, 0.9f), (Shape.Temples, -0.6f), (Shape.JawWidth, -0.5f), (Shape.ChinWidth, -0.5f), (Shape.CheekHollow, 0.5f)]),
        ("Pear", [(Shape.Temples, -0.6f), (Shape.JawWidth, 0.65f), (Shape.CheekFullness, 0.6f), (Shape.UnderChin, 0.4f)]),
        ("Long face", [(Shape.FaceLength, 0.8f), (Shape.HeadWidth, -0.35f), (Shape.ChinLength, 0.4f), (Shape.CheekFullness, -0.3f)]),
        ("Gaunt", [(Shape.CheekHollow, 1f), (Shape.CheekBones, 0.6f), (Shape.Temples, -0.8f), (Shape.CheekFullness, -0.6f), (Shape.HeadWidth, -0.2f)]),
    ];

    private static readonly (string Name, (Shape Shape, float Much)[] Is)[] Eyes =
    [
        ("Usual", []),
        ("Almond", [(Shape.EyeWidth, 0.4f), (Shape.EyeTilt, 0.35f), (Shape.EyeOpen, -0.1f), (Shape.InnerCorners, 0.3f)]),
        ("Round", [(Shape.EyeWidth, -0.3f), (Shape.EyeOpen, 0.6f), (Shape.EyeSize, 0.2f)]),
        ("Hooded", [(Shape.Lids, 0.55f), (Shape.BrowHeight, -0.4f), (Shape.EyeOpen, -0.15f)]),
        ("Cat", [(Shape.EyeTilt, 0.85f), (Shape.EyeWidth, 0.45f), (Shape.InnerCorners, 0.8f), (Shape.BrowTilt, 0.4f)]),
        ("Drooping", [(Shape.EyeTilt, -0.7f), (Shape.BrowTilt, -0.6f), (Shape.EyeBags, 0.4f), (Shape.Lids, 0.2f)]),
        ("Narrow", [(Shape.EyeOpen, -0.75f), (Shape.EyeWidth, 0.35f), (Shape.Lids, 0.15f)]),
        ("Deep-set", [(Shape.EyeDepth, 0.85f), (Shape.BrowRidge, 0.5f), (Shape.BrowHeight, -0.3f)]),
        ("Wide apart", [(Shape.EyeSpacing, 0.75f), (Shape.NoseRoot, -0.3f)]),
        ("Close", [(Shape.EyeSpacing, -0.7f), (Shape.BrowSpacing, -0.3f)]),
        ("Tired", [(Shape.EyeBags, 1f), (Shape.Lids, 0.4f), (Shape.EyeOpen, -0.2f)]),
        ("Huge", [(Shape.EyeSize, 1f), (Shape.EyeOpen, 0.5f), (Shape.Pupils, 0.6f)]),
    ];

    private static readonly (string Name, (Shape Shape, float Much)[] Is)[] Mouths =
    [
        ("Usual", []),
        ("Full", [(Shape.UpperLip, 0.8f), (Shape.LowerLip, 0.9f), (Shape.MouthOut, 0.2f)]),
        ("Thin", [(Shape.UpperLip, -0.8f), (Shape.LowerLip, -0.7f)]),
        ("Bow", [(Shape.CupidBow, 1f), (Shape.UpperLip, 0.35f), (Shape.MouthWidth, -0.35f), (Shape.LowerLip, 0.2f)]),
        ("Wide", [(Shape.MouthWidth, 0.9f)]),
        ("Small", [(Shape.MouthWidth, -0.8f), (Shape.UpperLip, 0.15f)]),
        ("Smiling", [(Shape.MouthCorners, 0.8f), (Shape.MouthWidth, 0.25f)]),
        ("Grim", [(Shape.MouthCorners, -0.8f), (Shape.UpperLip, -0.3f)]),
        ("Crooked", [(Shape.Smirk, 0.9f), (Shape.MouthCorners, 0.2f)]),
        ("Pouting", [(Shape.LowerLip, 1f), (Shape.UpperLip, 0.5f), (Shape.MouthOut, 0.5f), (Shape.MouthCorners, -0.25f)]),
    ];

    private static readonly (string Name, (Shape Shape, float Much)[] Is)[] Ears =
    [
        ("Usual", []),
        ("Small", [(Shape.EarSize, -0.8f)]),
        ("Large", [(Shape.EarSize, 0.8f), (Shape.EarLobe, 0.4f)]),
        ("Jug", [(Shape.EarOut, 1f), (Shape.EarSize, 0.4f)]),
        ("Elf", [(Shape.EarPoint, 0.65f), (Shape.EarTilt, 0.15f), (Shape.EarLobe, -0.4f)]),
        ("Long elf", [(Shape.EarPoint, 1f), (Shape.EarSize, 0.35f), (Shape.EarOut, 0.35f), (Shape.EarLobe, -0.5f)]),
    ];

    private static readonly (string Name, (Shape Shape, float Much)[] Is)[] Chins =
    [
        ("Usual", []),
        ("Strong", [(Shape.JawWidth, 0.5f), (Shape.JawAngle, 0.8f), (Shape.ChinOut, 0.5f), (Shape.ChinWidth, 0.5f)]),
        ("Pointed", [(Shape.ChinWidth, -0.9f), (Shape.ChinLength, 0.45f), (Shape.JawWidth, -0.3f)]),
        ("Cleft", [(Shape.ChinCleft, 1f), (Shape.ChinWidth, 0.35f), (Shape.ChinOut, 0.2f)]),
        ("Receding", [(Shape.ChinOut, -0.8f), (Shape.ChinLength, -0.3f)]),
        ("Soft", [(Shape.JawAngle, -0.7f), (Shape.UnderChin, 0.5f), (Shape.JawWidth, -0.1f)]),
        ("Double", [(Shape.UnderChin, 1f), (Shape.CheekFullness, 0.4f)]),
        ("Lantern", [(Shape.ChinLength, 0.9f), (Shape.ChinOut, 0.7f), (Shape.JawHeight, -0.4f)]),
    ];

    /// <param name="of">All shapes that kinds of the same thing have a say in.</param>
    private static Guise As(Guise guise, Shape[] of, (Shape Shape, float Much)[] its)
    {
        // Man and woman have faces of their own, and a kind is meant for either.
        var plain = Guise.Plain(guise.Figure);
        foreach (var shape in of)
            guise = guise.With(shape, plain[shape]);
        return its.Aggregate(guise, (g, i) => g.With(i.Shape, plain[i.Shape] + i.Much));
    }

    /// <summary>Buttons that set several shapes at once.</summary>
    private void Kinds(string page, string title, (string Name, (Shape Shape, float Much)[] Is)[] kinds)
    {
        Shape[] of = [.. kinds.SelectMany(k => k.Is).Select(i => i.Shape).Distinct()];
        _pages[page].GetChild(0).AddChild(new Label { Text = title });
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        foreach (var (name, its) in kinds)
        {
            var choice = new Button { Name = title + name.Replace(" ", ""), Text = name, ToggleMode = true, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(106, 34), ClipText = true };
            choice.AddThemeFontSizeOverride("font_size", 14);
            choice.Pressed += () =>
            {
                Set(As(Guise, of, its));
                ShowAll();
            };
            _show.Add(() => choice.SetPressedNoSignal(As(Guise, of, its).Equals(Guise)));
            grid.AddChild(choice);
        }
        _pages[page].GetChild(0).AddChild(grid);
    }

    /// <summary>A row of colors, and a way to any other.</summary>
    private void Colors(string page, string name, string text, uint[] some, Func<uint> get, Func<uint, Guise> with)
    {
        var rows = _pages[page].GetChild(0);
        rows.AddChild(new Label { Text = text });
        var row = new HFlowContainer();
        row.AddThemeConstantOverride("h_separation", 5);
        row.AddThemeConstantOverride("v_separation", 5);
        for (int i = 0; i < some.Length; i++)
        {
            uint color = some[i];
            row.AddChild(Swatch($"{name}{i}", Likeness.Rgb(color), () => Set(with(color)), () => get() == color));
        }
        var any = new ColorPickerButton { Name = name + "Any", Text = "", TooltipText = "Any color", EditAlpha = false, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(70, 32) };
        any.PickerCreated += () => (any.GetPicker().PresetsVisible, any.GetPicker().SamplerVisible) = (false, false);
        any.Pressed += Remember;
        any.ColorChanged += c => Set(with(c.ToRgba32() >> 8), step: false);
        _show.Add(() => any.Color = Likeness.Rgb(get()));
        row.AddChild(any);
        rows.AddChild(row);
    }

    private Button Swatch(string name, Color color, Action does, Func<bool> chosen)
    {
        var button = new Button { Name = name, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(32, 32) };
        void Look()
        {
            foreach (string state in new[] { "normal", "hover", "pressed" })
            {
                var box = new StyleBoxFlat { BgColor = state == "hover" ? color.Lightened(0.12f) : color, BorderColor = chosen() ? Skin.Hot : new Color(0.7f, 0.82f, 0.97f, 0.6f) };
                box.SetCornerRadiusAll(6);
                box.SetBorderWidthAll(chosen() ? 3 : 1);
                button.AddThemeStyleboxOverride(state, box);
            }
        }
        button.Pressed += does;
        _show.Add(Look);
        return button;
    }

    private void Fill()
    {
        Slide("Body", (Shape.Height, "Height"), (Shape.Muscle, "Muscles"), (Shape.Fat, "Thin or fat"), (Shape.Shoulders, "Shoulders"), (Shape.Chest, "Chest"), (Shape.Waist, "Waist"), (Shape.Hips, "Hips"), (Shape.Arms, "Arms"),
            (Shape.Legs, "Legs"), (Shape.Neck, "Neck"));
        Kinds("Head", "Face", Faces);
        Slide("Head", (Shape.HeadSize, "Size"), (Shape.HeadWidth, "Width"), (Shape.HeadHeight, "Height of the skull"), (Shape.HeadDepth, "Depth"), (Shape.FaceLength, "Length of the face"), (Shape.Forehead, "Forehead"), (Shape.ForeheadSlope, "Slope of the forehead"), (Shape.Temples, "Temples"),
            (Shape.CheekBones, "Cheekbones"), (Shape.CheekFullness, "Cheeks"), (Shape.CheekHollow, "Hollow cheeks"));
        Kinds("Head", "Ears", Ears);
        Slide("Head", (Shape.EarSize, "Size of the ears"), (Shape.EarOut, "Ears stand out"), (Shape.EarPoint, "Pointed ears"), (Shape.EarLobe, "Lobes"), (Shape.EarTilt, "Tilt of the ears"), (Shape.EarHeight, "Height of the ears"));
        uint[] irises = [0x2E1C10, 0x5B3E26, 0x7A5A2E, 0x8A7A3A, 0x4F7A4A, 0x3E8E7E, 0x4A78A8, 0x7FA6C4, 0x6E7780, 0x7A5AA0, 0xB03A2E, 0xD9A520];
        Kinds("Eyes", "Eyes", Eyes);
        Colors("Eyes", "EyeColor", "Color of the eyes", irises, () => Guise.EyeColor, Guise0(g => g.WithEyeColor));
        Slide("Eyes", (Shape.EyeSize, "Size"), (Shape.EyeWidth, "Width"), (Shape.EyeOpen, "How far open"), (Shape.EyeSpacing, "Distance"), (Shape.EyeHeight, "Height"), (Shape.EyeTilt, "Tilt of the corners"), (Shape.InnerCorners, "Inner corners"), (Shape.EyeBags, "Bags under them"), (Shape.EyeDepth, "Depth"), (Shape.Lids, "Heavy lids"), (Shape.Pupils, "Size of the iris"),
            (Shape.BrowHeight, "Height of the brows"), (Shape.BrowRidge, "Ridge of the brows"), (Shape.BrowSpacing, "Distance of the brows"), (Shape.BrowTilt, "Tilt of the brows"), (Shape.BrowArch, "Arch of the brows"), (Shape.BrowThickness, "Thickness of the brows"));
        Slide("Eyes", (Mark.EyeShadow, "Dark around the eyes"));
        Colors("Eyes", "RightEyeColor", "Another color for the right eye", irises, () => Guise.RightEyeColor, Guise0(g => g.WithRightEyeColor));
        Kinds("Nose", "Nose", Noses);
        Slide("Nose", (Shape.NoseWidth, "Width"), (Shape.NoseLength, "Length"), (Shape.NoseOut, "How far out"), (Shape.NoseRoot, "Between the eyes"), (Shape.NoseBridge, "Height of the bridge"), (Shape.BridgeWidth, "Width of the bridge"), (Shape.BridgeHump, "Scooped or humped"),
            (Shape.NoseTip, "Tip up or down"), (Shape.TipSize, "Size of the tip"), (Shape.Nostrils, "Nostrils"), (Shape.Crooked, "Crooked"));
        Kinds("Mouth", "Mouth", Mouths);
        Slide("Mouth", (Shape.MouthWidth, "Width"), (Shape.MouthHeight, "Height"), (Shape.UpperLip, "Upper lip"), (Shape.LowerLip, "Lower lip"), (Shape.CupidBow, "Bow of the upper lip"), (Shape.MouthOut, "How far out"), (Shape.MouthCorners, "Corners"), (Shape.Smirk, "Crooked"));
        Slide("Mouth", (Mark.LipColor, "Color on the lips"));
        Colors("Mouth", "LipColor", "Which color", [0xB5534F, 0xC76A62, 0x8E2F35, 0xC0202E, 0xD85A7A, 0x7A2A4A, 0x5A2A20, 0x2A1A20], () => Guise.LipColor, Guise0(g => g.WithLipColor));
        Kinds("Jaw", "Chin", Chins);
        Slide("Jaw", (Shape.JawWidth, "Width of the jaw"), (Shape.JawHeight, "Height of the jaw"), (Shape.JawAngle, "Corners of the jaw"), (Shape.ChinLength, "Length of the chin"), (Shape.ChinWidth, "Width of the chin"), (Shape.ChinOut, "Chin forward"), (Shape.ChinCleft, "Cleft in the chin"), (Shape.UnderChin, "Below the chin"));

        var rows = _pages["Skin"].GetChild(0);
        rows.AddChild(new Label { Text = "Color of the skin" });
        var tones = new HFlowContainer();
        tones.AddThemeConstantOverride("h_separation", 5);
        for (int i = 0; i <= 10; i++)
        {
            int tone = i * 10;
            tones.AddChild(Swatch($"Skin{i}", Likeness.SkinColor(tone, 50), () => Set(Guise.WithSkin(tone, Guise.Warmth)), () => Math.Abs(Guise.Skin - tone) < 5));
        }
        rows.AddChild(tones);
        Slide("Skin", "SkinTone", "Light to dark", 0f, () => Guise.Skin / 100f, v => Guise.WithSkin((int)MathF.Round(v * 100f), Guise.Warmth));
        Slide("Skin", "Warmth", "Rosy to golden", 0f, () => Guise.Warmth / 100f, v => Guise.WithSkin(Guise.Skin, (int)MathF.Round(v * 100f)));
        Slide("Skin", (Mark.Age, "Age"), (Mark.Freckles, "Freckles"), (Mark.Blush, "Red cheeks"), (Mark.Dirt, "Dirt"));
        rows.AddChild(new Label { Text = "Scars" });
        Choose("Skin", Enum.GetValues<ScarStyle>(), () => Guise.Scar, s => Guise.With(s));

        uint[] hairs = [0x15110F, 0x2A1C16, 0x4A3020, 0x6B4426, 0x8A5A2B, 0xB98A4B, 0xD9B878, 0xEAD9B0, 0xA8542E, 0x8A2A18, 0x7E7E82, 0xDCDCE0, 0x2F5AA8, 0x2F8A6A, 0x8A3A9A, 0xE05A9A];
        ChooseHair();
        _pages["Hair"].GetChild(0).AddChild(new Label { Text = "Over the forehead" });
        Choose("Hair", Enum.GetValues<FringeStyle>(), () => Guise.Fringe, f => Guise.With(f));
        // The brows go along with the hair, and the beard too unless it has a color of its own.
        Colors("Hair", "HairColor", "Color", hairs, () => Guise.HairColor, c => Guise.BeardColor == Guise.HairColor ? Guise.WithHairColor(c).WithBeardColor(c) : Guise.WithHairColor(c));
        Slide("Hair", (Shape.HairLength, "Length"), (Shape.HairVolume, "Volume"), (Shape.HairWaves, "Waves"), (Shape.HairLine, "Hairline"), (Shape.HairPart, "Parting"));
        Colors("Hair", "TipColor", "Another color for the ends", hairs, () => Guise.TipColor, Guise0(g => g.WithTipColor));
        Choose("Beard", Enum.GetValues<BeardStyle>(), () => Guise.Beard, b => Guise.With(b));
        Colors("Beard", "BeardColor", "Color", hairs, () => Guise.BeardColor, c => Guise.WithBeardColor(c));
        Slide("Beard", (Shape.BeardLength, "Length"));
        Slide("Beard", (Mark.Stubble, "Stubble"));

        FillSculpt();

        // Of the guise as it is when it is used, not as it is now
        Func<uint, Guise> Guise0(Func<Guise, Func<uint, Guise>> with) => c => with(Guise)(c);
    }

    // --- Pulling -------------------------------------------------------------------------------

    private (Handle Part, float Side)? _over, _held;
    private bool _turns;
    /// <summary>How many meters one point of the screen is where the mouse is.</summary>
    private float _scale;

    /// <summary>What is below the mouse.</summary>
    private (Handle, float)? PartAt(Vector2 at)
    {
        if (scene.Person is not { Like: { } like } person)
            return null;
        var (from, way) = (scene.Camera.ProjectRayOrigin(at), scene.Camera.ProjectRayNormal(at));
        var puppet = person.Puppet;
        var body = BaseBody.Of(like.Guise.Figure);
        // From where the head is now to where it rests
        int head = puppet.Bone("mixamorig_Head");
        var rest = (puppet.GlobalTransform * puppet.PoseOf(head) * puppet.RestOf(head).AffineInverse() * body.Stand).AffineInverse();
        bool face = _close > 0.45f;
        if (like.Touch(rest * from, (rest.Basis * way).Normalized()) is { } plain)
            return (face ? Handle.Of(plain, _free) : Handle.Body[0], plain.X < 0f ? -1f : 1f);
        if (face)
            return null;
        (Handle, float)? best = null;
        float nearest = 1f;
        foreach (var part in Handle.Body.Skip(1))
            foreach (float side in new[] { 1f, -1f })
            {
                int bone = puppet.Bone("mixamorig_" + (side < 0f ? part.Bone.Replace("Left", "Right") : part.Bone));
                var there = puppet.GlobalTransform * (puppet.PoseOf(bone) * puppet.RestOf(bone).AffineInverse() * (body.Stand * new Vector3(part.At.X * side, part.At.Y, part.At.Z)));
                float far = (there - from).Cross(way).Length() / (part.Reach * 1.25f);
                if (far < nearest)
                    (best, nearest) = ((part, side), far);
            }
        return best;
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventMouse mouse)
            _mouse = mouse.Position;
        switch (input)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true }: _close = MathF.Min(1f, _close + 0.12f); break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true }: _close = MathF.Max(0f, _close - 0.12f); break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press:
                _held = PartAt(press.Position);
                _turns = _held == null;
                if (_held is { } taken)
                {
                    Remember();
                    if (taken.Part.Spot != null)
                    {
                        _chosen = taken;
                        ShowAll();
                    }
                }
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } press: _turns = press.Pressed; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left }:
                (_held, _turns) = (null, false);
                ShowAll();
                break;
            case InputEventMouseMotion moved when _turns: _turn += moved.Relative.X * 0.011f; break;
            case InputEventMouseMotion moved when _held is { } held: Pull(held.Part, held.Side, moved.Relative); break;
            case InputEventMouseMotion moved: _over = PartAt(moved.Position); break;
            default: return;
        }
        AcceptEvent();
    }

    private void Pull(Handle part, float side, Vector2 moved)
    {
        var camera = scene.Camera.GlobalBasis;
        var by = (camera.X * moved.X - camera.Y * moved.Y) * _scale;
        // As they see it themselves, who look along -Z in the game but along +Z in their own space
        var person = scene.Person!;
        by = person.GlobalBasis.Orthonormalized().Inverse() * by;
        by = new Vector3(-by.X, by.Y, -by.Z);
        // From in front pulling aside must not push anything forward, and the other way around.
        if (MathF.Abs(by.X) > MathF.Abs(by.Z) * 1.5f)
            by.Z = 0f;
        else if (MathF.Abs(by.Z) > MathF.Abs(by.X) * 1.5f)
            by.X = 0f;
        // A face changes by millimeters, so the mouse goes further than the skin does, or nobody could stop where they want to.
        if (part.Bone == "")
            by /= BaseBody.Of(Guise.Figure).Size * 2.5f;
        Set(part.Spot != null ? part.PullFree(Guise, by * 1.6f, side, _alike) : part.Pull(Guise, by, side), step: false);
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (input is InputEventKey { Pressed: true, Keycode: Key.Z, CtrlPressed: true } && _selfie == null)
        {
            Undo();
            GetViewport().SetInputAsHandled();
        }
        else if (input is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            if (_selfie != null)
                _selfie.Back();
            else
                Done?.Invoke(null);
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        var size = GetViewportRect().Size;
        float covered = (_window.Size.X + 24f) / size.X;
        scene.Studio = (_turn, _close, covered);
        _scale = 2f * TitleScene.Half(_close) / size.Y;

        // The looks are worked out beside this, and again as long as they change meanwhile.
        if (_work is { IsCompleted: true } done)
        {
            _work = null;
            if (scene.Person?.Like?.Guise.Figure == done.Result.For)
                scene.Person.Become(Likeness.Passing(done.Result));
        }
        if (_work == null && !_shown.Equals(Guise))
        {
            // Another figure is another skeleton.
            if (_shown.Figure != Guise.Figure)
                scene.Show(Guise);
            else
                _work = Likeness.Begin(Guise);
            _shown = Guise;
        }
        var lit = _held ?? _over;
        scene.Person?.Like?.Light(lit?.Part, lit?.Side ?? 1f);
        _part.Text = lit?.Part.Name ?? "";
        _part.Position = _mouse + new Vector2(18, -34);
        MouseDefaultCursorShape = _held != null ? CursorShape.Drag : _over != null ? CursorShape.PointingHand : CursorShape.Arrow;
    }

    public override void _ExitTree() => scene.Studio = null;
}
