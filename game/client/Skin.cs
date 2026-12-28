using System;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What lists, buttons and bars look like: dark blue glass in chrome frames, as menus had it around the year 2000. All of it is drawn when the game starts.</summary>
public static class Skin
{
    public static readonly Color Bright = new(0.72f, 0.88f, 1f), Hot = new(1f, 0.62f, 0.12f);

    private static FontFile? _title;
    /// <summary>For the name of the game and the heads of windows.</summary>
    public static Font Title => _title ??= GD.Load<FontFile>("res://assets/fonts/audiowide-Audiowide-Regular.ttf");

    /// <summary>A box with round corners whose sides are kept when it is stretched.</summary>
    /// <param name="fill">From its top at 0 to its bottom at 1.</param>
    /// <param name="edge">The same for its frame.</param>
    private static StyleBoxTexture Box(int size, float radius, float frame, Func<float, Color> fill, Func<float, Color> edge, float padX = 6f, float padY = 4f)
    {
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        float half = size / 2f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = MathF.Max(MathF.Abs(x + 0.5f - half) - (half - radius), 0f), dy = MathF.Max(MathF.Abs(y + 0.5f - half) - (half - radius), 0f);
                float inside = radius - MathF.Sqrt(dx * dx + dy * dy);
                if (dx == 0f || dy == 0f)
                    inside = MathF.Min(half - MathF.Abs(x + 0.5f - half), half - MathF.Abs(y + 0.5f - half));
                float down = (y + 0.5f) / size;
                Color c = edge(down).Lerp(fill(down), Math.Clamp(inside - frame + 0.5f, 0f, 1f));
                c.A *= Math.Clamp(inside + 0.5f, 0f, 1f);
                image.SetPixel(x, y, c);
            }
        float keep = MathF.Ceiling(MathF.Max(radius, frame + 1f));
        var box = new StyleBoxTexture { Texture = ImageTexture.CreateFromImage(image) };
        box.SetTextureMarginAll(keep);
        (box.ContentMarginLeft, box.ContentMarginRight, box.ContentMarginTop, box.ContentMarginBottom) = (padX, padX, padY, padY);
        return box;
    }

    private static Color Mix(Color top, Color bottom, float down) => top.Lerp(bottom, down);

    /// <summary>Polished metal: light above, a dark line at its middle, and light again below.</summary>
    private static Color Chrome(float down) => down < 0.5f ? Mix(new Color(0.95f, 0.98f, 1f), new Color(0.50f, 0.60f, 0.76f), down * 2f) : Mix(new Color(0.26f, 0.34f, 0.50f), new Color(0.78f, 0.88f, 1f), down * 2f - 1f);

    /// <summary>Glass with a light spot on its upper half</summary>
    private static Func<float, Color> Glass(Color color, float gloss, float alpha = 1f) => down =>
    {
        var c = Mix(color.Lightened(0.15f), color.Darkened(0.45f), down);
        return (down < 0.48f ? c.Lerp(Colors.White, gloss * (1f - down * 1.2f)) : c.Lerp(color.Lightened(0.3f), MathF.Max(0f, down - 0.75f) * 1.6f)) with { A = alpha };
    };

    public static StyleBoxTexture Window(float padding = 16f)
    {
        var box = Box(64, 12f, 2.5f, d => Mix(new Color(0.10f, 0.17f, 0.34f, 0.93f), new Color(0.025f, 0.045f, 0.11f, 0.95f), MathF.Min(1f, d * 1.4f)), Chrome, padding, padding);
        return box;
    }

    /// <summary>Where one thing lies.</summary>
    public static StyleBoxTexture Slot(bool chosen) => chosen
        ? Box(48, 8f, 3f, d => Mix(new Color(0.42f, 0.26f, 0.08f, 0.85f), new Color(0.16f, 0.10f, 0.05f, 0.85f), d), d => Mix(new Color(1f, 0.88f, 0.45f), new Color(0.95f, 0.45f, 0.05f), d))
        : Box(48, 8f, 1.5f, d => Mix(new Color(0.03f, 0.05f, 0.11f, 0.78f), new Color(0.13f, 0.21f, 0.38f, 0.72f), d), d => Mix(new Color(0.24f, 0.32f, 0.48f), new Color(0.62f, 0.74f, 0.92f), d));

    /// <summary>The full part of a bar. Set its color with ModulateColor.</summary>
    public static StyleBoxTexture Fill() => Box(24, 5f, 1f, d => d < 0.45f ? new Color(1f, 1f, 1f).Lerp(new Color(0.88f, 0.88f, 0.88f), d * 2f) : new Color(0.62f, 0.62f, 0.62f).Lerp(new Color(0.85f, 0.85f, 0.85f), d), _ => new Color(0.45f, 0.45f, 0.45f), 0f, 0f);

    /// <summary>Changes how everything looks that has no look of its own.</summary>
    public static void Use()
    {
        var text = new FontVariation { BaseFont = GD.Load<FontFile>("res://assets/fonts/exo2-Exo2.ttf"), VariationOpentype = new Godot.Collections.Dictionary { { TextServerManager.GetPrimaryInterface().NameToTag("weight"), 600 } } };
        var theme = ThemeDB.GetDefaultTheme();
        theme.DefaultFont = text;
        theme.DefaultFontSize = 16;
        ThemeDB.FallbackFont = text;

        var blue = new Color(0.16f, 0.42f, 0.88f);
        foreach (string kind in new[] { "Button", "OptionButton", "CheckBox" })
        {
            theme.SetStylebox("normal", kind, Box(40, 10f, 1.5f, Glass(blue, 0.45f), Chrome, 14f, 6f));
            theme.SetStylebox("hover", kind, Box(40, 10f, 1.5f, Glass(new Color(0.25f, 0.62f, 1f), 0.55f), Chrome, 14f, 6f));
            theme.SetStylebox("pressed", kind, Box(40, 10f, 2f, Glass(Hot, 0.4f), Chrome, 14f, 6f));
            theme.SetStylebox("hover_pressed", kind, Box(40, 10f, 2f, Glass(Hot.Lightened(0.15f), 0.45f), Chrome, 14f, 6f));
            theme.SetStylebox("disabled", kind, Box(40, 10f, 1.5f, Glass(new Color(0.24f, 0.28f, 0.36f), 0.12f, 0.8f), _ => new Color(0.36f, 0.42f, 0.52f), 14f, 6f));
            theme.SetStylebox("focus", kind, new StyleBoxEmpty());
            theme.SetColor("font_color", kind, Colors.White);
            theme.SetColor("font_hover_color", kind, Colors.White);
            theme.SetColor("font_pressed_color", kind, Colors.White);
            theme.SetColor("font_outline_color", kind, new Color(0.02f, 0.06f, 0.2f, 0.8f));
            theme.SetConstant("outline_size", kind, 4);
        }
        theme.SetStylebox("normal", "LineEdit", Box(40, 8f, 1.5f, d => Mix(new Color(0.02f, 0.04f, 0.10f, 0.92f), new Color(0.10f, 0.17f, 0.32f, 0.92f), d), d => Mix(new Color(0.22f, 0.30f, 0.46f), new Color(0.66f, 0.78f, 0.95f), d), 12f, 6f));
        theme.SetStylebox("focus", "LineEdit", Box(40, 8f, 2f, _ => new Color(0f, 0f, 0f, 0f), d => Mix(new Color(1f, 0.85f, 0.4f), Hot, d), 12f, 6f));
        theme.SetColor("font_placeholder_color", "LineEdit", new Color(0.72f, 0.88f, 1f, 0.5f));
        theme.SetStylebox("background", "ProgressBar", Box(24, 5f, 1f, d => Mix(new Color(0.01f, 0.02f, 0.05f, 0.85f), new Color(0.10f, 0.15f, 0.26f, 0.8f), d), d => Mix(new Color(0.22f, 0.30f, 0.44f), new Color(0.70f, 0.80f, 0.94f), d), 0f, 0f));
        var fill = Fill();
        fill.ModulateColor = new Color(0.35f, 0.75f, 1f);
        theme.SetStylebox("fill", "ProgressBar", fill);
        foreach (string bar in new[] { "VScrollBar", "HScrollBar" })
        {
            theme.SetStylebox("scroll", bar, Box(16, 5f, 1f, _ => new Color(0.02f, 0.04f, 0.1f, 0.7f), _ => new Color(0.3f, 0.4f, 0.56f, 0.8f), 5f, 5f));
            theme.SetStylebox("grabber", bar, Box(16, 5f, 1f, Glass(blue, 0.4f), Chrome, 5f, 5f));
            theme.SetStylebox("grabber_highlight", bar, Box(16, 5f, 1f, Glass(new Color(0.25f, 0.62f, 1f), 0.5f), Chrome, 5f, 5f));
            theme.SetStylebox("grabber_pressed", bar, Box(16, 5f, 1f, Glass(Hot, 0.4f), Chrome, 5f, 5f));
        }
        theme.SetStylebox("panel", "PanelContainer", Window());
        // Readable in front of anything
        theme.SetColor("font_outline_color", "Label", new Color(0.02f, 0.04f, 0.12f, 0.75f));
        theme.SetConstant("outline_size", "Label", 5);
    }

    /// <summary>Makes a label the head of a window.</summary>
    public static void Head(Label label, int size)
    {
        label.AddThemeFontOverride("font", Title);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", Bright);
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
        _shown = kind.Find;
        var icon = kind.Find.Made ? Art.FindPictures.Of(kind.Find, Arrived) ?? Art.Arts.Icon(kind) : Art.Arts.Icon(kind);

        void Arrived(Texture2D picture)
        {
            // Something else may be in its place by now.
            if (IsInstanceValid(this) && _shown == kind.Find)
                (Texture, Modulate) = (picture, Colors.White);
        }
        Texture = icon ?? White;
        // Relics and dishes have colors of their own, and shimmer in them.
        Modulate = icon == null ? new Color(color << 8 | 0xFF) : color == kind.Color ? Colors.White : Colors.White.Lerp(new Color(color << 8 | 0xFF), 0.45f);
    }
}
