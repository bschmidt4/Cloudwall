using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// What lists, buttons and bars look like: calm dark glass over a dimmed world, thin pale frames, carved letters for heads, and a glow around whatever is
/// chosen. The model for it is Breath of the Wild, but all of it is drawn here when the game starts.
/// </summary>
public static class Skin
{
    /// <summary>The colors of everything. Bright is for writing, Hot for what glows, Sun for words that matter, Ink for writing on something light.</summary>
    public static readonly Color Bright = new(0.98f, 0.96f, 0.89f), Hot = new(0.42f, 0.87f, 1f), Ink = new(0.05f, 0.05f, 0.045f), Sun = new(1f, 0.88f, 0.52f), Bad = new(1f, 0.27f, 0.20f), Good = new(0.45f, 0.93f, 0.30f);
    /// <summary>Glass for windows, and for small signs over the world.</summary>
    private static readonly Color Deep = new(0.035f, 0.034f, 0.03f, 0.80f), Sign = new(0.02f, 0.02f, 0.018f, 0.62f), Line = Bright with { A = 0.26f };

    private static Font? _title;
    /// <summary>For the name of the game, the heads of windows, and the names of places and things.</summary>
    public static Font Title => _title ??= new FontVariation { BaseFont = GD.Load<FontFile>("res://assets/fonts/marcellus-Marcellus-Regular.ttf"), SpacingGlyph = 1 };
    public static Font Text { get; private set; } = ThemeDB.FallbackFont;

    private static ShaderMaterial? _glass;
    private static readonly HashSet<Control> Windows = [];

    /// <summary>Whether any window is open, behind which the world is dimmed.</summary>
    public static bool Reading => Windows.Count > 0;

    /// <summary>A flat shape with slightly round corners.</summary>
    public static StyleBoxFlat Box(Color fill, float round, float padX = 0f, float padY = 0f, float frame = 0f, Color edge = default, float glow = 0f)
    {
        var box = new StyleBoxFlat { BgColor = fill, BorderColor = edge, AntiAliasingSize = 1f, CornerDetail = 10 };
        box.SetCornerRadiusAll((int)round);
        box.SetBorderWidthAll((int)frame);
        if (glow > 0f)
            (box.ShadowSize, box.ShadowColor) = ((int)glow, Hot with { A = 0.40f });
        (box.ContentMarginLeft, box.ContentMarginRight, box.ContentMarginTop, box.ContentMarginBottom) = (padX, padX, padY, padY);
        return box;
    }

    public static StyleBoxFlat Bar(Color fill) => Box(fill, 2f);

    public static ShaderMaterial Blur => _glass ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/glass.gdshader") };

    /// <summary>Makes glass of whatever draws a box as its background, and lets it fade in when it opens.</summary>
    /// <param name="window">Whether the world is dimmed behind it. Instruments are no windows.</param>
    public static void Glass(Control on, float padding = 18f, bool window = true)
    {
        on.Material = Blur;
        on.AddThemeStyleboxOverride("panel", Box(Deep, 6f, padding, padding, 1f, Line));
        void Look()
        {
            if (!on.IsVisibleInTree())
            {
                Windows.Remove(on);
                return;
            }
            if (window)
                Windows.Add(on);
            on.Modulate = on.Modulate with { A = 0f };
            on.CreateTween().TweenProperty(on, "modulate:a", 1f, 0.16f);
        }
        on.VisibilityChanged += Look;
        on.TreeExiting += () => Windows.Remove(on);
    }

    private static readonly StyleBoxFlat Empty = Box(new Color(0f, 0f, 0f, 0.38f), 4f, 0f, 0f, 1f, Line), Taken = Box(new Color(0f, 0f, 0f, 0.38f), 4f, 0f, 0f, 2f, Bright, 9f);
    private static readonly StyleBoxFlat Tile = Box(Sign with { A = 0.50f }, 4f, 0f, 0f, 1f, Bright with { A = 0.34f }), Held = Box(Sign with { A = 0.66f }, 4f, 0f, 0f, 2f, Bright, 10f);

    /// <summary>Where one thing lies in a window.</summary>
    public static StyleBox Slot(bool chosen) => chosen ? Taken : Empty;

    /// <summary>Where one thing lies over the world.</summary>
    public static void Slot(Panel panel, bool chosen) => panel.AddThemeStyleboxOverride("panel", chosen ? Held : Tile);

    /// <summary>The background of a sign over the world. It is no glass, as there are many that change all the time.</summary>
    public static StyleBoxFlat Plate(Color? fill = null, float round = 8f) => Box(fill ?? Sign, round);

    /// <summary>The full part of a bar. Set its color with ModulateColor.</summary>
    public static StyleBoxTexture Fill()
    {
        // A white pill
        const int size = 16;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                image.SetPixel(x, y, new Color(1f, 1f, 1f, Math.Clamp(size / 2f + 0.5f - new Vector2(x + 0.5f - size / 2f, y + 0.5f - size / 2f).Length(), 0f, 1f)));
        var box = new StyleBoxTexture { Texture = ImageTexture.CreateFromImage(image) };
        box.SetTextureMarginAll(4f);
        (box.TextureMarginLeft, box.TextureMarginRight) = (5f, 5f);
        box.SetContentMarginAll(0f);
        return box;
    }

    // --- Small pictures ---------------------------------------------------------------------------

    private static readonly Dictionary<string, string> Shapes = new()
    {
        ["heart"] = "<path fill='#fff' d='M12 21C5 15.500 2 12 2 8a5.300 5.300 0 0 1 10-2.500A5.300 5.300 0 0 1 22 8c0 4-3 7.500-10 13z'/>",
        ["food"] = "<path fill='#fff' d='M20.500 3.500c-3.500-3.300-9-2-11.200 1.500-1.500 2.500-1.300 5 .2 7l-3.700 3.700a2.600 2.600 0 1 0-1 4.200 2.600 2.600 0 1 0 4.200-1l3.700-3.700c2 1.300 4.600 1.200 6.800-.5 3.500-2.700 4.500-8 1-11.200z'/>",
        ["water"] = "<path fill='#fff' d='M12 2c4 5.500 7 9 7 13a7 7 0 0 1-14 0c0-4 3-7.500 7-13z'/>",
        ["cold"] = "<path stroke='#fff' stroke-width='2.400' stroke-linecap='round' fill='none' d='M12 2v20M3.300 7l17.400 10M3.300 17L20.700 7M9 3.500l3 3 3-3M9 20.500l3-3 3 3'/>",
        ["heat"] = "<circle cx='12' cy='12' r='5.500' fill='#fff'/><path stroke='#fff' stroke-width='2.400' stroke-linecap='round' d='M12 1.500v2.500M12 20v2.500M1.500 12H4M20 12h2.500M4.600 4.600l1.700 1.700M17.700 17.700l1.700 1.700M4.600 19.400l1.700-1.700M17.700 6.300l1.700-1.700'/>",
        ["stamina"] = "<path fill='#fff' d='M14 1.500L4.500 13.500h6L9 22.500l10.500-13h-6.300z'/>",
        ["breath"] = "<path stroke='#fff' stroke-width='2.600' stroke-linecap='round' fill='none' d='M2 9h12a3.500 3.500 0 1 0-3.300-4.700M2 14h17a3.300 3.300 0 1 1-3.200 4.300M2 19h8'/>",
        ["down"] = "<path stroke='#fff' stroke-width='3' stroke-linecap='round' stroke-linejoin='round' fill='none' d='M6 9l6 6 6-6'/>",
        ["ball"] = "<circle cx='12' cy='12' r='10' fill='#fff'/>",
        ["star"] = "<path fill='#fff' d='M12 1.800l3.100 6.600 7.200.900-5.300 5 1.400 7.100L12 17.900l-6.400 3.500L7 14.300l-5.300-5 7.200-.900z'/>",
    };

    private static readonly Dictionary<(string, int), Texture2D> Icons = [];

    /// <summary>A small white picture of a kind above.</summary>
    public static Texture2D Icon(string name, int size)
    {
        if (!Icons.TryGetValue((name, size), out var icon))
            Icons[(name, size)] = icon = Svg($"<svg xmlns='http://www.w3.org/2000/svg' width='24' height='24' viewBox='0 0 24 24'>{Shapes[name]}</svg>", size / 24f);
        return icon;
    }

    /// <summary>A picture out of shapes on a field of 24 by 24, this large.</summary>
    public static Texture2D Drawn(string shapes, int size) => Svg($"<svg xmlns='http://www.w3.org/2000/svg' width='24' height='24' viewBox='0 0 24 24'>{shapes}</svg>", size / 24f);

    private static ImageTexture Svg(string text, float scale)
    {
        var image = new Image();
        if (image.LoadSvgFromString(text, scale) != Error.Ok)
            GD.PrintErr("A small picture could not be drawn");
        return ImageTexture.CreateFromImage(image);
    }

    private static ImageTexture Switch(bool on, bool may) =>
        Svg($"<svg xmlns='http://www.w3.org/2000/svg' width='24' height='24' viewBox='0 0 24 24'><rect x='3' y='3' width='18' height='18' rx='2' fill='#000' fill-opacity='0.500' stroke='#faf5e3' stroke-opacity='{(may ? "0.800" : "0.300")}' stroke-width='1.500'/>{(on ? $"<path d='M6.500 12.500l4 4 7.500-9' stroke='#6bdeff' stroke-opacity='{(may ? "1" : "0.400")}' stroke-width='3' stroke-linecap='round' stroke-linejoin='round' fill='none'/>" : "")}</svg>", 1f);

    // --- The look of everything -------------------------------------------------------------------

    private static void Dress(Theme theme, string kind, StyleBox normal, StyleBox hover, StyleBox pressed, StyleBox disabled, Color text, Color onHover, Color onPressed)
    {
        theme.SetStylebox("normal", kind, normal);
        theme.SetStylebox("hover", kind, hover);
        theme.SetStylebox("pressed", kind, pressed);
        theme.SetStylebox("hover_pressed", kind, pressed);
        theme.SetStylebox("disabled", kind, disabled);
        theme.SetStylebox("focus", kind, new StyleBoxEmpty());
        foreach (string what in new[] { "font", "icon" })
        {
            theme.SetColor(what + (what == "icon" ? "_normal_color" : "_color"), kind, text);
            theme.SetColor(what + "_focus_color", kind, text);
            theme.SetColor(what + "_hover_color", kind, onHover);
            theme.SetColor(what + "_pressed_color", kind, onPressed);
            theme.SetColor(what + "_hover_pressed_color", kind, onPressed);
            theme.SetColor(what + "_disabled_color", kind, Bright with { A = 0.32f });
        }
        theme.SetConstant("outline_size", kind, 0);
    }

    /// <summary>Changes how everything looks that has no look of its own.</summary>
    public static void Use()
    {
        var text = new FontVariation { BaseFont = GD.Load<FontFile>("res://assets/fonts/murecho-Murecho.ttf"), VariationOpentype = new Godot.Collections.Dictionary { { TextServerManager.GetPrimaryInterface().NameToTag("weight"), 500 } } };
        var theme = ThemeDB.GetDefaultTheme();
        theme.DefaultFont = Text = text;
        theme.DefaultFontSize = 16;
        ThemeDB.FallbackFont = text;

        Color pale = Bright, cloud = Bright, none = new(1f, 1f, 1f, 0f), dark = new(0f, 0f, 0f, 0.42f);
        var off = Box(dark with { A = 0.22f }, 4f, 16f, 7f, 1f, pale with { A = 0.12f });
        var chosenButton = Box(new Color(0.20f, 0.55f, 0.68f, 0.45f), 4f, 16f, 7f, 2f, Bright, 7f);
        foreach (string kind in new[] { "Button", "OptionButton" })
            Dress(theme, kind, Box(dark, 4f, 16f, 7f, 1f, Line), Box(dark, 4f, 16f, 7f, 2f, Bright, 7f), chosenButton, off, Bright, Colors.White, Colors.White);
        theme.SetIcon("arrow", "OptionButton", Icon("down", 18));
        theme.SetConstant("arrow_margin", "OptionButton", 12);
        theme.SetConstant("modulate_arrow", "OptionButton", 1);
        // What one is here for
        theme.SetTypeVariation("Main", "Button");
        Dress(theme, "Main", Box(new Color(0.20f, 0.55f, 0.68f, 0.34f), 4f, 20f, 8f, 1f, Hot with { A = 0.8f }), Box(new Color(0.20f, 0.55f, 0.68f, 0.55f), 4f, 20f, 8f, 2f, Bright, 10f), chosenButton, off, Colors.White, Colors.White, Colors.White);
        theme.SetFont("font", "Main", Title);
        // Buttons with a picture and several lines on them, which have to stay readable
        theme.SetTypeVariation("Card", "Button");
        Dress(theme, "Card", Box(dark, 4f, 0f, 0f, 1f, Line), Box(dark, 4f, 0f, 0f, 2f, Bright, 9f), chosenButton, off, Bright, Colors.White, Colors.White);
        var plain = Box(none, 8f, 4f, 5f);
        Dress(theme, "CheckBox", plain, Box(pale with { A = 0.12f }, 8f, 4f, 5f), plain, plain, Colors.White, Colors.White, Colors.White);
        theme.SetConstant("h_separation", "CheckBox", 10);
        foreach (string way in new[] { "", "_disabled" })
        {
            theme.SetIcon("checked" + way, "CheckBox", Switch(true, way == ""));
            theme.SetIcon("unchecked" + way, "CheckBox", Switch(false, way == ""));
        }

        StyleBoxFlat field = Box(new Color(0f, 0f, 0f, 0.55f), 4f, 14f, 7f, 1f, Line), chosen = Box(none, 4f, 14f, 7f, 2f, Bright);
        chosen.DrawCenter = false;
        foreach (string kind in new[] { "LineEdit", "TextEdit" })
        {
            theme.SetStylebox("normal", kind, field);
            theme.SetStylebox("read_only", kind, field);
            theme.SetStylebox("focus", kind, chosen);
            theme.SetColor("font_placeholder_color", kind, pale with { A = 0.55f });
            theme.SetColor("caret_color", kind, Hot);
            theme.SetColor("selection_color", kind, Hot with { A = 0.45f });
        }
        theme.SetStylebox("panel", "ItemList", Box(dark, 4f, 8f, 8f, 1f, Line));
        theme.SetStylebox("focus", "ItemList", new StyleBoxEmpty());
        foreach (string how in new[] { "selected", "selected_focus", "hovered_selected", "hovered_selected_focus" })
            theme.SetStylebox(how, "ItemList", Box(new Color(0.20f, 0.55f, 0.68f, 0.6f), 3f, 0f, 0f, 1f, Bright));
        theme.SetStylebox("hovered", "ItemList", Box(pale with { A = 0.12f }, 3f));
        theme.SetColor("font_selected_color", "ItemList", Colors.White);
        theme.SetColor("font_hovered_selected_color", "ItemList", Colors.White);
        theme.SetColor("font_color", "ItemList", cloud);

        theme.SetStylebox("tab_unselected", "TabContainer", Box(dark, 4f, 16f, 7f, 1f, Line));
        theme.SetStylebox("tab_hovered", "TabContainer", Box(dark, 4f, 16f, 7f, 2f, Bright));
        theme.SetStylebox("tab_selected", "TabContainer", Box(new Color(0.20f, 0.55f, 0.68f, 0.45f), 4f, 16f, 7f, 2f, Bright));
        theme.SetStylebox("tab_focus", "TabContainer", new StyleBoxEmpty());
        theme.SetStylebox("tabbar_background", "TabContainer", new StyleBoxEmpty());
        theme.SetStylebox("panel", "TabContainer", Box(none, 0f, 0f, 12f));
        theme.SetColor("font_selected_color", "TabContainer", Colors.White);
        theme.SetColor("font_unselected_color", "TabContainer", Bright);
        theme.SetColor("font_hovered_color", "TabContainer", Colors.White);
        theme.SetConstant("side_margin", "TabContainer", 0);

        // These open in windows of their own, through which nothing shines.
        var solid = new Color(0.07f, 0.068f, 0.06f);
        theme.SetStylebox("panel", "PopupMenu", Box(solid, 4f, 8f, 8f, 1f, pale with { A = 0.4f }));
        theme.SetStylebox("hover", "PopupMenu", Box(new Color(0.20f, 0.55f, 0.68f, 0.6f), 3f, 0f, 0f, 1f, Bright));
        theme.SetColor("font_hover_color", "PopupMenu", Colors.White);
        theme.SetColor("font_color", "PopupMenu", cloud);
        theme.SetConstant("v_separation", "PopupMenu", 10);
        theme.SetConstant("item_start_padding", "PopupMenu", 8);
        theme.SetConstant("item_end_padding", "PopupMenu", 12);
        theme.SetStylebox("panel", "TooltipPanel", Box(solid, 4f, 10f, 6f, 1f, pale with { A = 0.4f }));

        Texture2D ball = Icon("ball", 20);
        theme.SetIcon("grabber", "HSlider", ball);
        theme.SetIcon("grabber_highlight", "HSlider", Icon("ball", 24));
        theme.SetIcon("grabber_disabled", "HSlider", ball);
        StyleBoxFlat Track(Color color)
        {
            var box = new StyleBoxFlat { BgColor = color, ContentMarginTop = 3f, ContentMarginBottom = 3f };
            box.SetCornerRadiusAll(3);
            return box;
        }
        theme.SetStylebox("slider", "HSlider", Track(pale with { A = 0.22f }));
        theme.SetStylebox("grabber_area", "HSlider", Track(Hot));
        theme.SetStylebox("grabber_area_highlight", "HSlider", Track(Hot.Lightened(0.2f)));
        theme.SetStylebox("background", "ProgressBar", Track(pale with { A = 0.16f }));
        var fill = Fill();
        fill.ModulateColor = Hot;
        theme.SetStylebox("fill", "ProgressBar", fill);
        foreach (string bar in new[] { "VScrollBar", "HScrollBar" })
        {
            StyleBoxFlat Thumb(float alpha)
            {
                var box = new StyleBoxFlat { BgColor = pale with { A = alpha } };
                box.SetCornerRadiusAll(3);
                box.SetContentMarginAll(3f);
                return box;
            }
            theme.SetStylebox("scroll", bar, Thumb(0.08f));
            theme.SetStylebox("grabber", bar, Thumb(0.40f));
            theme.SetStylebox("grabber_highlight", bar, Thumb(0.80f));
            theme.SetStylebox("grabber_pressed", bar, Thumb(1f));
        }
        theme.SetStylebox("panel", "PanelContainer", Box(Deep, 6f, 18f, 18f, 1f, Line));
        theme.SetConstant("outline_size", "Label", 0);
        theme.SetColor("font_color", "Label", Bright);
    }

    // --- Kinds of writing -------------------------------------------------------------------------

    /// <summary>Makes a label the head of a window, with a fine line under it.</summary>
    public static void Head(Label label, int size)
    {
        label.AddThemeFontOverride("font", Title);
        label.AddThemeFontSizeOverride("font_size", size + 4);
        label.AddThemeColorOverride("font_color", Bright);
        label.AddThemeStyleboxOverride("normal", new StyleBoxFlat { DrawCenter = false, BorderWidthBottom = 1, BorderColor = Line, ContentMarginBottom = 5f });
    }

    /// <summary>Makes a label readable right in front of the world.</summary>
    public static void Float(Label label)
    {
        label.AddThemeConstantOverride("outline_size", 5);
        label.AddThemeColorOverride("font_outline_color", Ink with { A = 0.55f });
    }

    /// <summary>The small name of a field or a group.</summary>
    public static Label Caption(string text)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", 14);
        label.AddThemeColorOverride("font_color", Bright with { A = 0.8f });
        return label;
    }

    public static StyleBoxFlat CapBox()
    {
        var box = new StyleBoxFlat { BgColor = Bright, ContentMarginLeft = 8f, ContentMarginRight = 8f };
        box.SetCornerRadiusAll(12);
        return box;
    }

    /// <summary>A key, round and pale like the button of a controller.</summary>
    public static Label Cap(string key, int size = 13)
    {
        var label = new Label { Text = key, HorizontalAlignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(24f, 0f), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        label.AddThemeStyleboxOverride("normal", CapBox());
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", Ink);
        return label;
    }

    /// <summary>A short word about how someone is doing, on a plate of its own.</summary>
    public static void Chip(Label label, Color text)
    {
        label.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        label.AddThemeStyleboxOverride("normal", Box(Sign, 4f, 10f, 2f));
        label.AddThemeFontSizeOverride("font_size", 15);
        label.AddThemeColorOverride("font_color", text);
    }
}

/// <summary>What an item looks like in a list, or a patch of its color if there is no picture of it.</summary>
public sealed partial class ItemPicture : TextureRect
{
    private static readonly Texture2D White = ImageTexture.CreateFromImage(Image.CreateFromData(1, 1, false, Image.Format.Rgb8, [255, 255, 255]));

    private Shared.Items.Find _shown;

    public ItemPicture()
    {
        ExpandMode = ExpandModeEnum.IgnoreSize;
        StretchMode = StretchModeEnum.KeepAspectCentered;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    /// <param name="color">As red, green and blue in one number.</param>
    public void Show(Shared.Items.ItemKind kind, uint color)
    {
        var now = _shown = kind.Find;
        Fetch(kind, color, (picture, tint) =>
        {
            // Something else may be in its place by now.
            if (IsInstanceValid(this) && _shown == now)
                (Texture, Modulate) = (picture, tint);
        });
    }

    /// <summary>Hands over the picture of an item and what to tint it with, at once, and again if a better one comes a moment later.</summary>
    public static void Fetch(Shared.Items.ItemKind kind, uint color, Action<Texture2D, Color> put)
    {
        var icon = kind.Find.Made ? Art.FindPictures.Of(kind.Find, later => put(later, Colors.White)) ?? Art.Arts.Icon(kind) : Art.Arts.Icon(kind);
        // Relics and dishes have colors of their own, and shimmer in them.
        put(icon ?? White, icon == null ? new Color(color << 8 | 0xFF) : color == kind.Color ? Colors.White : Colors.White.Lerp(new Color(color << 8 | 0xFF), 0.45f));
    }
}
