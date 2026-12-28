using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>Homes of cloth, for those who don't stay.</summary>
public static class Tent
{
    /// <summary>How high the walls of round ones are.</summary>
    private const float High = 2.25f, Thick = 0.12f;

    /// <summary>A round one with eight sides that people can walk into, with someone's things in it.</summary>
    /// <param name="reach">How far each side is from the middle. At least 2.6.</param>
    /// <param name="chest">Whether a chest could stand at the back.</param>
    public static void Round(Mason m, float reach, Style style, bool chest)
    {
        const int sides = 8;
        float half = reach * MathF.Tan(MathF.PI / sides);
        for (int side = 0; side < sides; side++)
        {
            float a = side * MathF.Tau / sides;
            var wall = m.Within(MathF.Sin(a) * (reach - Thick / 2f), 0f, MathF.Cos(a) * (reach - Thick / 2f), a);
            wall.Wall(half * 2f, -0.2f, High + 0.2f, Thick, Stuff.Canvas, side % 2 == 0 ? style.Accent : new Vector3(1.02f), side == 0 ? [new Mason.Gap(0f, MathF.Min(1.4f, half * 2f - 0.4f), 0f, 2.25f)] : []);
            for (int s = -1; s <= 1 && side == 0; s += 2)
                // Its door is held open.
                wall.Brace(new Vector3(s * MathF.Min(0.85f, half), 1.2f, 0.1f), 2.1f, 0.32f, 0.06f, MathF.PI / 2f, Stuff.Canvas, style.Accent * 0.85f);
            m.Box(MathF.Sin(a + MathF.PI / sides) * reach * 1.07f, -0.3f, MathF.Cos(a + MathF.PI / sides) * reach * 1.07f, 0.14f, High + 0.3f, 0.14f, Stuff.Timber, style.Wood, a, solid: false);
        }
        float broad = (reach + 0.12f) / 4f, rise = reach * 0.85f;
        m.Show(Kit.TentTop, style, 0f, High - 0.05f, 0f, size: new Vector3(broad, rise / 4f, broad)).Drum(0f, High, 0f, reach * 2f, rise, Stuff.Canvas, style.Accent, cone: true);
        // What is inside
        m.Show(Kit.Rug, style, 0f, 0.01f, 0f, size: new Vector3(reach * 0.5f, 1f, reach * 0.55f), fine: true).Box(0f, 0f, 0f, 1f, 0.03f, 1f, Stuff.Canvas, style.Accent, solid: false, fine: true);
        float back = reach - 1.25f;
        m.Within(-back, 0f, -0.1f).Show(Kit.Bed, style, fine: true).Box(0f, 0f, 0f, 1f, 0.5f, 2f, Stuff.Planks, style.Wood, fine: true);
        if (reach > 3.1f)
        {
            Goods.Barrel(m, back + 0.1f, 0.5f, style);
            Goods.Barrel(m, back + 0.1f, -0.35f, style);
        }
        if (reach > 4f)
            m.Within(back - 0.7f, 0f, -back + 0.9f, -0.8f).Show(Kit.Table, style, fine: true).Box(0f, 0f, 0f, 1.5f, 0.8f, 0.8f, Stuff.Planks, style.Wood, fine: true);
        if (chest)
            m.Yard.Nooks.Add(new ChestSpot(m.Place(new Vector3(0f, 0f, -reach + 0.75f)), m.Facing));
    }

    /// <summary>Two sheets over a pole, open at the front, for whoever has little to carry.</summary>
    public static void Small(Mason m, Style style)
    {
        const float tall = 2.35f, half = 1.45f, deep = 3.2f;
        float angle = MathF.Atan2(tall, half), length = MathF.Sqrt(tall * tall + half * half) + 0.25f;
        var on = m.Within(0f, 0f, 0f, MathF.PI / 2f);
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < 4; i++)
                on.Slope(new Vector3(((i + 0.5f) / 4f - 0.5f) * deep, tall / 2f - 0.05f, s * half / 2f), deep / 4f, 0.07f, length, s * angle, Stuff.Canvas, i % 2 == 0 ? style.Accent : new Vector3(1.02f));
        m.Gable(0f, 0f, -deep / 2f + 0.1f, half * 2f, tall, 0.06f, Stuff.Canvas, new Vector3(0.95f));
        for (int s = -1; s <= 1; s += 2)
            m.Box(0f, -0.2f, s * (deep / 2f - 0.05f), 0.09f, tall + 0.45f, 0.09f, Stuff.Timber, style.Wood, solid: false);
        m.Show(Kit.Rug, style, 0f, 0.01f, -0.2f, MathF.PI / 2f, new Vector3(0.9f, 1f, 0.7f), fine: true).Box(0f, 0f, -0.2f, 1.1f, 0.03f, 2.3f, Stuff.Canvas, style.Accent, solid: false, fine: true);
    }
}
