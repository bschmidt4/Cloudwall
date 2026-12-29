using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>Everything smaller than a house: wells, stalls, mills, fences, and what lies around between them.</summary>
public static class Goods
{
    public static void Barrel(Mason m, float x, float z, Style style)
    {
        m = m.Show(Kit.Barrel, style, x, 0f, z, fine: true);
        m.Drum(x, 0f, z, 0.62f, 0.85f, Stuff.Planks, style.Wood, fine: true);
        foreach (float y in (ReadOnlySpan<float>)[0.15f, 0.6f])
            m.Drum(x, y, z, 0.66f, 0.07f, Stuff.Iron, solid: false, fine: true);
    }

    public static void Crates(Mason m, Style style, bool stacked)
    {
        void One(float x, float y, float z, float size, float yaw) =>
            m.Show(Kit.Crate, style, x, y, z, yaw, new Vector3(size / 0.7f), fine: true).Box(x, y, z, size, size, size, Stuff.Planks, style.Wood, yaw, fine: true);
        One(-0.38f, 0f, 0f, 0.7f, 0f);
        One(0.38f, 0f, 0.02f, 0.6f, 0f);
        if (stacked)
            One(-0.3f, 0.7f, 0f, 0.5f, 0.4f);
    }

    public static void Well(Mason m, Style style)
    {
        m = m.Show(Kit.Well, style, tall: 2.5f);
        const int sides = 8;
        for (int i = 0; i < sides; i++)
        {
            float a = i * MathF.Tau / sides;
            m.Box(MathF.Sin(a) * 0.95f, -0.3f, MathF.Cos(a) * 0.95f, 0.88f, 1.15f, 0.28f, Stuff.Stone, style.Rock, a);
        }
        m.Drum(0f, 0f, 0f, 1.7f, 0.55f, Stuff.Water);
        for (int s = -1; s <= 1; s += 2)
        {
            m.Box(s * 1.05f, 0f, 0f, 0.16f, 2.5f, 0.16f, Stuff.Timber, style.Wood);
            m.Slope(new Vector3(0f, 2.62f, s * 0.5f), 2.7f, 0.1f, 1.25f, s * 0.6f, style.Roof, style.RoofTint, solid: false);
        }
        m.Box(0f, 1.9f, 0f, 2.1f, 0.14f, 0.14f, Stuff.Timber, style.Wood, solid: false);
        m.Box(0f, 1.05f, 0f, 0.05f, 0.9f, 0.05f, Stuff.Canvas, solid: false, fine: true);
        m.Drum(0f, 0.85f, 0f, 0.34f, 0.32f, Stuff.Planks, style.Wood, solid: false, fine: true);
    }

    public static void Fountain(Mason m, Style style)
    {
        m = m.Show(Kit.Fountain, style, tall: 2.5f);
        const int sides = 8;
        for (int i = 0; i < sides; i++)
        {
            float a = i * MathF.Tau / sides;
            m.Box(MathF.Sin(a) * 2.2f, -0.3f, MathF.Cos(a) * 2.2f, 1.95f, 0.95f, 0.35f, Stuff.Carved, style.Rock, a);
        }
        m.Drum(0f, 0f, 0f, 4.2f, 0.45f, Stuff.Water, solid: false);
        m.Drum(0f, 0f, 0f, 0.8f, 2f, Stuff.Carved, style.Rock);
        m.Drum(0f, 1.6f, 0f, 2f, 0.25f, Stuff.Carved, style.Rock);
        m.Drum(0f, 1.8f, 0f, 1.7f, 0.1f, Stuff.Water, solid: false);
        m.Drum(0f, 1.9f, 0f, 0.5f, 1f, Stuff.Carved, style.Rock, cone: true);
    }

    public static void Statue(Mason m, Style style)
    {
        m = m.Show(Kit.Statue, style, tall: 4f);
        m.Box(0f, -0.4f, 0f, 2.4f, 0.65f, 2.4f, Stuff.Carved, style.Rock);
        m.Box(0f, 0.25f, 0f, 1.5f, 1.2f, 1.5f, Stuff.Carved, style.Rock);
        m.Box(0f, 1.45f, 0f, 1.75f, 0.18f, 1.75f, Stuff.Carved, style.Rock * 1.1f);
        // Smooth, unlike what they stand on: someone in a long robe who holds a light up high
        var stone = Vector3.Lerp(style.Rock, new Vector3(1f), 0.35f);
        const float foot = 1.63f;
        m.Box(0f, foot, 0f, 0.8f, 2.5f, 0.6f, Stuff.Plaster, drawn: false);
        m.Drum(0f, foot, 0f, 1.25f, 2.7f, Stuff.Plaster, stone, solid: false, fine: true, cone: true);
        m.Drum(0f, foot + 1.25f, 0f, 0.62f, 0.75f, Stuff.Plaster, stone, solid: false, fine: true);
        m.Drum(0f, foot + 1.9f, 0f, 0.86f, 0.22f, Stuff.Plaster, stone, solid: false, fine: true);
        m.Drum(0f, foot + 2.1f, 0f, 0.2f, 0.18f, Stuff.Plaster, stone, solid: false, fine: true);
        m.Drum(0f, foot + 2.24f, 0f, 0.42f, 0.46f, Stuff.Plaster, stone, solid: false, fine: true);
        m.Drum(0f, foot + 2.62f, 0f, 0.52f, 0.3f, Stuff.Plaster, style.Accent, solid: false, fine: true, cone: true);
        m.Brace(new Vector3(-0.5f, foot + 1.6f, 0f), 0.85f, 0.19f, 0.2f, 1.25f, Stuff.Plaster, stone);
        m.Brace(new Vector3(0.6f, foot + 2.3f, 0f), 0.95f, 0.19f, 0.2f, 1.05f, Stuff.Plaster, stone);
        if (!m.Decays)
            m.Box(0.86f, foot + 2.68f, 0f, 0.3f, 0.36f, 0.3f, Stuff.Glow, solid: false);
    }

    /// <summary>
    /// A market stall. Whoever sells there stands behind it, at -Z. Only one end of its counter is always full. The rest is for what they really
    /// have, see <see cref="Items.ShopShape"/>.
    /// </summary>
    /// <param name="sells">Whether someone may sell there. Otherwise the counter is full from one end to the other.</param>
    public static void Stall(Mason m, Style style, bool sells = false)
    {
        const float wide = 3f, deep = 2f;
        var site = m;
        m = site.Show(Kit.Stall, style);
        foreach (var (x, z, tall) in (ReadOnlySpan<(float, float, float)>)[(-1f, -1f, 2.75f), (1f, -1f, 2.75f), (-1f, 1f, 2.2f), (1f, 1f, 2.2f)])
            m.Box(x * (wide / 2f - 0.1f), -0.2f, z * (deep / 2f - 0.1f), 0.12f, tall + 0.2f, 0.12f, Stuff.Timber, style.Wood);
        m.Box(0f, 0f, 0.55f, wide - 0.2f, 0.95f, 0.75f, Stuff.Planks, style.Wood);
        const int stripes = 6;
        for (int i = 0; i < stripes; i++)
            m.Slope(new Vector3(((i + 0.5f) / stripes - 0.5f) * (wide + 0.3f), 2.52f, 0.1f), (wide + 0.3f) / stripes, 0.06f, deep + 0.7f, 0.27f, Stuff.Canvas, i % 2 == 0 ? style.Accent : new Vector3(1.05f), solid: false);
        m.Slope(new Vector3(0f, 2.5f, 0.1f), wide + 0.3f, 0.08f, deep + 0.7f, 0.27f, Stuff.Canvas, drawn: false);
        int kind = m.Its.Dice.Next(4);
        for (int i = 0; i < (sells ? 1 : 4); i++)
        {
            float x = -1.05f + i * 0.7f;
            var tray = site.Show(((kind + i) % 4) switch { 0 => Kit.Fruit, 1 => Kit.Jars, 2 => Kit.Bolts, _ => Kit.Greens }, style, x, 0.95f, 0.55f, fine: true);
            tray.Box(x, 0.95f, 0.55f, 0.55f, 0.16f, 0.5f, Stuff.Planks, style.Wood * 0.8f, solid: false, fine: true);
            for (int k = 0; k < 4; k++)
                if (new Vector2(x + (k % 2 - 0.5f) * 0.22f, 0.55f + (k / 2 - 0.5f) * 0.22f) is var at)
                    switch ((kind + i) % 4)
                    {
                        case 0: tray.Drum(at.X, 1.08f, at.Y, 0.18f, 0.16f, Stuff.Plaster, Style.Hue(k * 0.03f, 0.8f, 0.95f), solid: false, fine: true); break;
                        case 1: tray.Drum(at.X, 1.1f, at.Y, 0.15f, 0.28f, Stuff.Tiles, solid: false, fine: true); break;
                        case 2: tray.Box(at.X, 1.1f, at.Y, 0.2f, 0.12f, 0.2f, Stuff.Canvas, Style.Hue(0.15f * (k + i), 0.6f, 1f), solid: false, fine: true); break;
                        default: tray.Drum(at.X, 1.08f, at.Y, 0.17f, 0.15f, Stuff.Plaster, Style.Hue(0.25f + k * 0.03f, 0.75f, 0.8f), solid: false, fine: true); break;
                    }
        }
    }

    public static void Haystack(Mason m)
    {
        m = m.Show(Kit.Haystack, null);
        m.Drum(0f, 0f, 0f, 2.4f, 1.1f, Stuff.Straw);
        m.Drum(0f, 1.1f, 0f, 2.6f, 1.2f, Stuff.Straw, cone: true);
    }

    public static void Lamp(Mason m, Style style)
    {
        m = m.Show(Kit.Lamp, style);
        m.Box(0f, -0.3f, 0f, 0.16f, 3.1f, 0.16f, Stuff.Timber, style.Wood);
        m.Box(0f, 2.65f, 0.3f, 0.1f, 0.1f, 0.6f, Stuff.Timber, style.Wood, solid: false);
        m.Box(0f, 2.2f, 0.5f, 0.26f, 0.36f, 0.26f, Stuff.Glow, solid: false);
        m.Drum(0f, 2.56f, 0.5f, 0.46f, 0.18f, Stuff.Iron, solid: false, cone: true);
    }

    /// <summary>Flowers in a low frame.</summary>
    public static void Flowers(Mason m, float wide, float deep, Style style, float hue)
    {
        m.Box(0f, -0.2f, 0f, wide, 0.42f, deep, Stuff.Carved, style.Rock);
        m.Box(0f, 0.2f, 0f, wide - 0.24f, 0.06f, deep - 0.24f, Stuff.Soil, solid: false);
        int across = Math.Max(1, (int)((wide - 0.3f) / 0.55f)), along = Math.Max(1, (int)((deep - 0.3f) / 0.55f));
        for (int i = 0; i < across; i++)
            for (int k = 0; k < along; k++)
            {
                float x = ((i + 0.5f) / across - 0.5f) * (wide - 0.35f) + m.Its.Dice.Between(-0.1f, 0.1f), z = ((k + 0.5f) / along - 0.5f) * (deep - 0.35f) + m.Its.Dice.Between(-0.1f, 0.1f), tall = m.Its.Dice.Between(0.22f, 0.45f);
                var color = Style.Hue(hue + m.Its.Dice.Between(-0.06f, 0.06f), 0.75f, 1.2f);
                var plant = m.Show((int)(hue * 9f) % 2 == 0 ? Kit.Tulip : Kit.Daisy, style with { Accent = color }, x, 0.22f, z, (i * 5 + k * 3) * 0.7f, new Vector3(0.42f, tall * 1.25f, 0.42f), fine: true);
                plant.Drum(x, 0.22f, z, 0.36f, tall * 0.7f, Stuff.Canvas, new Vector3(0.22f, 0.72f, 0.2f), solid: false, fine: true, cone: true);
                plant.Drum(x, 0.18f + tall, z, 0.26f, 0.12f, Stuff.Canvas, color, solid: false, fine: true);
            }
    }

    /// <summary>A pole with a long flag.</summary>
    public static void Pole(Mason m, Style style)
    {
        var pole = m.Show(Kit.Pole, style);
        pole.Box(0f, -0.4f, 0f, 0.5f, 0.75f, 0.5f, Stuff.Carved, style.Rock);
        pole.Box(0f, 0.35f, 0f, 0.13f, 4.6f, 0.13f, Stuff.Timber, style.Wood);
        Banner(m, 0f, 4.7f, 0.12f, 2.8f, style);
    }

    /// <summary>Flags on a string between two poles, with a lantern on each.</summary>
    public static void Garland(Mason m, float length, Style style)
    {
        for (int s = -1; s <= 1; s += 2)
        {
            var post = m.Show(Kit.Lampost, style, s * length / 2f);
            post.Box(s * length / 2f, -0.4f, 0f, 0.16f, 4.2f, 0.16f, Stuff.Timber, style.Wood);
            post.Box(s * length / 2f, 3.75f, 0f, 0.36f, 0.42f, 0.36f, Stuff.Glow, solid: false);
        }
        int count = Math.Max(3, (int)(length / 0.7f));
        for (int i = 0; i < count; i++)
        {
            float t = (i + 0.5f) / count * 2f - 1f;
            var piece = m.Show(Kit.Pennant, style with { Accent = Style.Hue(i * 0.17f, 0.8f, 1.2f) }, t * length / 2f, 3.3f + 0.65f * t * t, 0f, size: new Vector3(length / count / 0.7f, 1f, 1f), fine: true, roll: MathF.Atan(2.6f * t / length));
            piece.Box(t * length / 2f, 2.9f + 0.65f * t * t, 0f, 0.34f, 0.4f, 0.03f, Stuff.Canvas, Style.Hue(i * 0.17f, 0.8f, 1.2f), solid: false, fine: true);
            piece.Box(t * length / 2f, 3.3f + 0.65f * t * t, 0f, length / count, 0.035f, 0.035f, Stuff.Canvas, solid: false, fine: true);
        }
    }

    /// <summary>A heap of gold.</summary>
    public static void Gold(Mason m, float wide)
    {
        var gold = new Vector3(1.8f, 1.25f, 0.25f);
        m.Show(Kit.Gold, null, size: new Vector3(wide)).Drum(0f, 0f, 0f, wide, wide * 0.42f, Stuff.Canvas, gold, solid: false, cone: true);
        for (int i = 0; i < 6; i++)
            if (m.Its.Dice.Between(0f, MathF.Tau) is var a && m.Its.Dice.Between(0.35f, 0.65f) * wide is var far)
                m.Show(Kit.Coins, null, MathF.Sin(a) * far, 0f, MathF.Cos(a) * far, a, fine: true).Drum(MathF.Sin(a) * far, 0f, MathF.Cos(a) * far, 0.2f, 0.05f + 0.05f * m.Its.Dice.Next(4), Stuff.Canvas, gold, solid: false, fine: true);
    }

    /// <summary>Pointed poles that keep horses away.</summary>
    public static void Barricade(Mason m, Style style)
    {
        var wood = style.Wood;
        m = m.Show(Kit.Barricade, style);
        m.Box(0f, 0.55f, 0f, 3f, 0.18f, 0.18f, Stuff.Timber, wood);
        for (int i = 0; i < 6; i++)
            for (int s = -1; s <= 1; s += 2)
                m.Slope(new Vector3((i - 2.5f) * 0.5f, 0.6f, s * 0.12f), 0.12f, 0.12f, 1.7f, s * 0.8f, Stuff.Timber, wood, solid: false);
    }

    public static void Flag(Mason m, float x, float y, float z, Style style)
    {
        if (m.Decays)
            return;
        m = m.Show(Kit.Flag, style, x, y, z);
        m.Box(x, y - 0.3f, z, 0.08f, 2.1f, 0.08f, Stuff.Timber, style.Wood, solid: false);
        m.Box(x + 0.6f, y + 1f, z, 1.15f, 0.7f, 0.05f, Stuff.Canvas, style.Accent, solid: false);
    }

    public static void Banner(Mason m, float x, float y, float z, float tall, Style style)
    {
        if (m.Decays)
            return;
        m = m.Show(Kit.Banner, style, x, y, z, size: new Vector3(1f, tall / 2.6f, 1f));
        m.Box(x, y - tall, z, 0.9f, tall, 0.05f, Stuff.Canvas, style.Accent, solid: false);
        m.Box(x, y - tall * 0.65f, z + 0.03f, 0.4f, tall * 0.3f, 0.03f, Stuff.Canvas, new Vector3(1.1f), 0f, solid: false);
        m.Box(x, y, z, 1.1f, 0.08f, 0.1f, Stuff.Timber, solid: false);
    }

    public static void Woodpile(Mason m, Style style)
    {
        m = m.Show(Kit.Woodpile, style, fine: true);
        for (int row = 0; row < 3; row++)
            m.Box(0f, row * 0.32f, 0f, 2f - row * 0.35f, 0.3f, 0.8f, Stuff.Timber, style.Wood * (0.9f + 0.1f * row), fine: true);
    }

    public static void Cart(Mason m, Style style)
    {
        m = m.Show(Kit.Cart, style);
        m.Box(0f, 0.65f, 0f, 1.4f, 0.12f, 2.3f, Stuff.Planks, style.Wood);
        for (int s = -1; s <= 1; s += 2)
        {
            m.Box(s * 0.68f, 0.77f, 0f, 0.07f, 0.45f, 2.3f, Stuff.Planks, style.Wood);
            m.Box(s * 0.8f, 0f, -0.2f, 0.1f, 1.1f, 1.1f, Stuff.Timber, style.Wood * 0.8f);
            m.Box(s * 0.45f, 0.62f, 1.9f, 0.09f, 0.09f, 1.6f, Stuff.Timber, style.Wood, solid: false);
        }
        m.Box(0f, 0.77f, -0.3f, 1.2f, 0.5f, 1.5f, Stuff.Straw, solid: false);
    }

    /// <summary>Posts and rails between two points.</summary>
    public static void Fence(Mason site, float x0, float z0, float x1, float z1, Style style)
    {
        var (m, length) = site.Along(x0, z0, x1, z1);
        int parts = Math.Max(1, (int)MathF.Round(length / 2.2f));
        for (int i = 0; i <= parts; i++)
            m.Show(Kit.Post, style, ((float)i / parts - 0.5f) * length).Box(((float)i / parts - 0.5f) * length, -0.3f, 0f, 0.13f, 1.4f, 0.13f, Stuff.Timber, style.Wood, solid: false);
        var rails = m;
        for (int i = 0; i < parts; i++)
            rails = m.Show(Kit.Rail, style, ((i + 0.5f) / parts - 0.5f) * length, size: new Vector3(length / parts / 2.2f, 1f, 1f));
        foreach (float y in (ReadOnlySpan<float>)[0.4f, 0.8f])
            rails.Box(0f, y, 0f, length, 0.12f, 0.07f, Stuff.Planks, style.Wood, solid: false);
        m.Box(0f, -0.3f, 0f, length, 1.35f, 0.12f, Stuff.Planks, drawn: false);
    }

    /// <summary>A fence around a place, with a way in at the front.</summary>
    public static void Pen(Mason m, float wide, float deep, Style style)
    {
        float w = wide / 2f, d = deep / 2f;
        Fence(m, -w, d, -1f, d, style);
        Fence(m, 1f, d, w, d, style);
        Fence(m, w, d, w, -d, style);
        Fence(m, w, -d, -w, -d, style);
        Fence(m, -w, -d, -w, d, style);
    }

    /// <summary>Rows of something that grows, in dark soil.</summary>
    public static void Field(Mason m, float wide, float deep, Style style, bool withered = false)
    {
        var tint = m.Its.Dice.Next(4) switch { 0 => new Vector3(1.05f, 1f, 0.8f), 1 => new Vector3(0.7f, 1.1f, 0.5f), 2 => new Vector3(1.15f, 0.85f, 0.4f), _ => new Vector3(0.85f, 1.05f, 0.6f) };
        if (withered)
            tint = new Vector3(0.75f, 0.5f, 0.3f);
        float tall = m.Its.Dice.Between(0.6f, 1.25f) * (withered ? 0.45f : 1f), w = wide / 2f - 0.8f, d = deep / 2f - 0.8f;
        m.Box(0f, -0.3f, 0f, wide - 0.6f, 0.36f, deep - 0.6f, Stuff.Soil, solid: false);
        for (float z = -d; z <= d; z += 1.1f)
        {
            m.Box(0f, 0.02f, z, w * 2f, 0.14f, 0.5f, Stuff.Soil, new Vector3(0.85f), solid: false);
            for (float x = -w + 0.75f; x <= w - 0.7f; x += 1.5f)
                m.Sheet(x, 0.12f, z, 1.55f, tall, tint);
        }
        for (float x = -w + 0.6f; x <= w; x += 2.4f)
            for (float z = -d; z <= d; z += 2.2f)
                m.Sheet(x, 0.12f, z, 1.4f, tall, tint, MathF.PI / 2f);
        if (m.Its.Dice.Next(2) == 0)
            Scarecrow(m, style);
    }

    private static void Scarecrow(Mason m, Style style)
    {
        m = m.Show(Kit.Scarecrow, style, z: 0.5f);
        m.Box(0f, 0f, 0.5f, 0.1f, 1.9f, 0.1f, Stuff.Timber, style.Wood);
        m.Box(0f, 1.35f, 0.5f, 1.5f, 0.1f, 0.1f, Stuff.Timber, style.Wood, solid: false);
        m.Box(0f, 0.85f, 0.5f, 0.55f, 0.65f, 0.3f, Stuff.Canvas, style.Accent, solid: false);
        m.Drum(0f, 1.6f, 0.5f, 0.36f, 0.36f, Stuff.Canvas, solid: false);
        m.Drum(0f, 1.9f, 0.5f, 0.75f, 0.35f, Stuff.Straw, solid: false, cone: true);
    }
}
