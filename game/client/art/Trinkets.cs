using System;
using System.Collections.Generic;
using Cloudwall.Shared.Items;
using Godot;
using static Cloudwall.Game.Client.Art.Handmade;

namespace Cloudwall.Game.Client.Art;

/// <summary>What decides by luck: dice, coins, cards, music boxes and jars. All lie flat around the origin, as <see cref="Lying"/> has them.</summary>
public static class Trinkets
{
    private static readonly Dictionary<Find, Mesh> Toys = [];

    private static Material Body(in Find f) => Blades.Metal(f.Of.Color, f.Of.Glow * 0.45f);
    private static Material Trim(in Find f) => Blades.Metal(f.TrimColor, 0f);
    private static Material Cloth(in Find f) => Arts.Stuff("canvas", Blades.ColorOf(f.WrapColor), 0.3f);
    private static Material Wood => Arts.Stuff("planks", new Color(1.05f, 0.8f, 0.62f), 0.5f);

    /// <summary>What a fate is painted in on a card.</summary>
    public static Color ColorOf(Fate fate) => Luck.ToneOf(fate) switch
    {
        Tone.Best => new(1f, 0.8f, 0.2f), Tone.Good => ((int)fate % 3) switch { 0 => new(0.25f, 0.75f, 0.4f), 1 => new(0.2f, 0.62f, 0.85f), _ => new(0.35f, 0.8f, 0.75f) }, Tone.Odd => new(0.62f, 0.45f, 0.85f),
        Tone.Bad => new(0.9f, 0.45f, 0.2f), _ => new(0.72f, 0.14f, 0.18f),
    };

    /// <summary>In a word, to be written on something.</summary>
    public static string Short(Fate fate) => fate switch
    {
        Fate.Feast => "feast", Fate.Mend => "health", Fate.Shelter => "shelter", Fate.Treasure => "treasure", Fate.Steed => "horse", Fate.Hares => "rabbits", Fate.Swarm => "scorpions", Fate.Bolt => "lightning", Fate.Rock => "fire rock",
        Fate.Frozen => "ice", Fate.Halved => "half", Fate.Haste => "speed", Fate.Burst => "blast", Fate.Hurled => "throw", Fate.Together => "pull",
        _ => fate.ToString().ToLowerInvariant(),
    };

    public static Mesh Build(in Find f) => f.Form switch
    {
        BladeForm.Dice => Pair(f), BladeForm.TwoFates => Coin(f), BladeForm.Deck => Deck(f), BladeForm.MusicBox => Box(f, open: false), _ => Jar(f),
    };

    /// <summary>What falls out of the hand: one of a pair of dice, or the coin or jar itself.</summary>
    public static Mesh Toy(in Find f)
    {
        if (f.Form != BladeForm.Dice)
            return Blades.Of(f);
        if (Toys.TryGetValue(f, out var known))
            return known;
        if (Toys.Count > 100)
            Toys.Clear();
        var kit = new Kit();
        Die(kit, f, Transform3D.Identity);
        return Toys[f] = kit.Done();
    }

    // --- Dice -------------------------------------------------------------------------------------

    /// <summary>Half as long as one side.</summary>
    private const float Half = Side / 2f, Side = 0.13f;

    /// <summary>Where the dots of each number are, in quarters of a side.</summary>
    private static readonly Vector2[][] Dots =
    [
        [new(0, 0)], [new(-1, -1), new(1, 1)], [new(-1, -1), new(0, 0), new(1, 1)], [new(-1, -1), new(1, -1), new(-1, 1), new(1, 1)],
        [new(-1, -1), new(1, -1), new(-1, 1), new(1, 1), new(0, 0)], [new(-1, -1), new(-1, 0), new(-1, 1), new(1, -1), new(1, 0), new(1, 1)],
    ];

    /// <summary>One die. Which number is on which side is as <see cref="Luck.FaceOf"/> has it.</summary>
    private static void Die(Kit kit, in Find f, Transform3D at)
    {
        var body = f.Bend < 128 ? Body(f) : Blades.Metal(f.WrapColor, f.Of.Glow * 0.3f);
        // Dark ones have light dots.
        var c = Blades.ColorOf(f.Bend < 128 ? f.Of.Color : f.WrapColor);
        var dot = Blades.Metal(c.Luminance > 0.45f ? 0x1c1a22u : 0xfff4d8u, c.Luminance > 0.45f ? 0f : 0.35f);
        // Its edges are cut off a little, so it is three flat boxes in one.
        const float cut = Side - 0.022f;
        kit.Add(Handmade.Box(Side, cut, cut), body, at).Add(Handmade.Box(cut, Side, cut), body, at).Add(Handmade.Box(cut, cut, Side), body, at);
        foreach (var (number, up) in new[] { (1, Vector3.Up), (6, Vector3.Down), (2, Vector3.Right), (5, Vector3.Left), (3, Vector3.Back), (4, Vector3.Forward) })
        {
            Vector3 across = Mathf.Abs(up.Y) > 0.5f ? Vector3.Right : Vector3.Up, other = up.Cross(across);
            foreach (var spot in Dots[number - 1])
                kit.Add(Rod(number == 1 ? 0.019f : 0.0135f, 0.004f, sides: 8), dot, at * new Transform3D(new Basis(across, up, across.Cross(up)), up * Half + (across * spot.X + other * spot.Y) * Side * 0.26f));
        }
    }

    private static Mesh Pair(in Find f)
    {
        var kit = new Kit();
        // One shows a 6 and the other a 1, or whatever else they were laid down with.
        Die(kit, f, new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f * (f.Guard % 4)) * new Basis(Vector3.Forward, 0f), new Vector3(-0.075f, 0, 0.02f)));
        Die(kit, f, new Transform3D(new Basis(Vector3.Forward, Mathf.Pi / 2f * (1 + f.Grip % 3)), new Vector3(0.075f, 0, -0.02f)));
        return kit.Done();
    }

    private static Basis Turned(Vector3 way)
    {
        var up = way.Normalized();
        var aside = up.Cross(Vector3.Back).Normalized();
        return new Basis(aside, up, aside.Cross(up));
    }

    // --- The coin ---------------------------------------------------------------------------------

    /// <summary>The sun is on the side that is up, and the moon below.</summary>
    private static Mesh Coin(in Find f)
    {
        var kit = new Kit();
        Material body = Body(f), sun = Blades.Metal(0xFFC830, 0.5f), moon = Blades.Metal(0x9CC8FF, 0.4f);
        const float r = 0.082f, thick = 0.026f;
        kit.Add(Rod(r, thick, sides: 24), body).Add(new TorusMesh { InnerRadius = r - 0.008f, OuterRadius = r + 0.003f, Rings = 24, RingSegments = 6 }, Trim(f), scale: new Vector3(1f, 2.4f, 1f));
        kit.Add(Rod(0.028f, 0.008f, sides: 14), sun, new Vector3(0, thick / 2f, 0));
        int rays = 8 + f.Guard;
        for (int i = 0; i < rays; i++)
        {
            float turn = i * Mathf.Tau / rays;
            kit.Add(Rod(0.0085f, 0.026f, 0.001f, 4), sun, new Transform3D(Turned(new Vector3(Mathf.Sin(turn), 0, Mathf.Cos(turn))), new Vector3(Mathf.Sin(turn) * 0.047f, thick / 2f, Mathf.Cos(turn) * 0.047f)));
        }
        // A crescent out of small pieces, thick in the middle
        for (int i = -7; i <= 7; i++)
        {
            float turn = i * 0.23f, wide = 0.016f * Mathf.Cos(i / 7.6f * Mathf.Pi / 2f) + 0.002f;
            kit.Add(Rod(wide, 0.008f, sides: 8), moon, new Vector3(Mathf.Cos(turn) * 0.036f - 0.008f, -thick / 2f, Mathf.Sin(turn) * 0.044f));
        }
        return kit.Done();
    }

    // --- Cards ------------------------------------------------------------------------------------

    private static Mesh Deck(in Find f)
    {
        var kit = new Kit();
        var white = Arts.Stuff("canvas", new Color(1.35f, 1.3f, 1.2f), 0.4f);
        for (int i = 0; i < 8; i++)
            kit.Add(Handmade.Box(0.145f, 0.007f, 0.215f), i % 7 == 0 ? Cloth(f) : white, new Vector3(0.004f * Mathf.Sin(i * 2.3f), -0.028f + i * 0.008f, 0.004f * Mathf.Cos(i * 1.7f)), new Vector3(0, 3f * Mathf.Sin(i * 1.9f), 0));
        Back(kit, f, new Transform3D(Basis.Identity, new Vector3(0, 0.0325f, 0)), 0.145f, 0.215f);
        return kit.Done();
    }

    /// <summary>The pattern on the back of the cards, which is different for each deck.</summary>
    private static void Back(Kit kit, in Find f, Transform3D at, float wide, float high)
    {
        Material trim = Trim(f), body = Body(f);
        foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
            kit.Add(Handmade.Box(wide * 0.05f, 0.003f, high * 0.88f), trim, at * new Transform3D(Basis.Identity, new Vector3(side * wide * 0.4f, 0, 0))).Add(Handmade.Box(wide * 0.85f, 0.003f, high * 0.034f), trim, at * new Transform3D(Basis.Identity, new Vector3(0, 0, side * high * 0.43f)));
        int points = 3 + f.Guard;
        for (int i = 0; i < points; i++)
            kit.Add(Handmade.Box(wide * 0.1f, 0.004f, high * (0.3f + 0.3f * f.Width / 255f)), body, at * new Transform3D(new Basis(Vector3.Up, i * Mathf.Pi / points), Vector3.Zero));
        kit.Add(Rod(wide * 0.13f, 0.006f, sides: 3 + f.Pommel), trim, at);
    }

    /// <summary>One card, upright. Its back faces -Z, and its front +Z is for whoever draws on it.</summary>
    public static Mesh Card(in Find f, Fate fate, float high)
    {
        float wide = high * 0.68f;
        var kit = new Kit();
        kit.Add(Handmade.Box(wide, high, high * 0.012f), Cloth(f)).Add(Handmade.Box(wide * 0.94f, high * 0.955f, high * 0.014f), Arts.Shining("canvas", new Color(1.3f, 1.26f, 1.16f), 0.25f, 0.4f), new Vector3(0, 0, high * 0.002f));
        Back(kit, f, new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2f), new Vector3(0, 0, -high * 0.008f)), wide, high);
        // What it is about, as a jewel in its color with points around it
        var paint = Blades.Metal(ColorOf(fate).ToRgba32() >> 8, 0.45f);
        int points = Luck.ToneOf(fate) switch { Tone.Best => 8, Tone.Good => 5, Tone.Odd => 6, Tone.Bad => 4, _ => 3 };
        for (int i = 0; i < points; i++)
        {
            var turn = new Basis(Vector3.Back, i * Mathf.Tau / points);
            kit.Add(Rod(high * 0.055f, high * 0.2f, 0.002f, 4), paint, new Transform3D(turn * Basis.FromScale(new Vector3(1f, 1f, 0.2f)), turn * new Vector3(0, high * 0.1f, high * 0.012f) + new Vector3(0, high * 0.08f, 0)));
        }
        return kit.Done();
    }

    // --- Music boxes and jars -----------------------------------------------------------------------

    /// <param name="open">With its lid up, so that one sees the drum that plucks the tune.</param>
    public static Mesh Box(in Find f, bool open)
    {
        var kit = new Kit();
        Material body = Body(f), trim = Trim(f);
        const float x = 0.25f, y = 0.12f, z = 0.19f;
        kit.Add(Handmade.Box(x, y, z), Wood, new Vector3(0, -0.03f, 0));
        foreach (float a in (ReadOnlySpan<float>)[-1f, 1f])
            foreach (float b in (ReadOnlySpan<float>)[-1f, 1f])
                kit.Add(Handmade.Box(0.03f, y * 1.04f, 0.03f), trim, new Vector3(a * (x / 2f - 0.012f), -0.03f, b * (z / 2f - 0.012f)));
        var lid = open ? new Transform3D(new Basis(Vector3.Right, -1.9f), new Vector3(0, 0.035f, -z / 2f)) : new Transform3D(Basis.Identity, new Vector3(0, 0.035f, -z / 2f));
        kit.Add(Handmade.Box(x * 1.04f, 0.035f, z * 1.04f), Cloth(f), lid * new Transform3D(Basis.Identity, new Vector3(0, 0.018f, z / 2f))).Add(Rod(0.03f, 0.01f, sides: 3 + f.Pommel), trim, lid * new Transform3D(Basis.Identity, new Vector3(0, 0.038f, z / 2f)));
        kit.Add(Rod(0.008f, 0.03f, sides: 6), body, new Vector3(x / 2f + 0.012f, -0.02f, 0), new Vector3(0, 0, 90)).Add(Handmade.Box(0.008f, 0.07f, 0.014f), body, new Vector3(x / 2f + 0.026f, 0.005f, 0)).Add(Ball(0.012f), trim, new Vector3(x / 2f + 0.03f, 0.038f, 0));
        if (open)
        {
            kit.Add(Handmade.Box(x * 0.9f, 0.01f, z * 0.85f), Blades.Metal(0x3b2a20, 0f), new Vector3(0, 0.032f, 0)).Add(Rod(0.035f, x * 0.62f, sides: 12), body, new Vector3(0, 0.05f, 0.02f), new Vector3(0, 0, 90));
            for (int i = 0; i < 12; i++)
                kit.Add(Handmade.Box(0.008f, 0.005f, 0.06f), trim, new Vector3(-0.075f + i * 0.0135f, 0.065f, -0.045f));
        }
        return kit.Done();
    }

    private static Mesh Jar(in Find f)
    {
        var kit = new Kit();
        // Painted glass: nobody can see what is in it, only that something shines.
        var glass = Blades.Metal(f.WrapColor, 0.5f);
        float fat = 0.092f + 0.02f * f.Width / 255f;
        kit.Add(new SphereMesh { Radius = fat, Height = 0.19f, RadialSegments = 14, Rings = 8 }, glass, new Vector3(0, -0.045f, 0)).Add(Rod(fat * 0.7f, 0.02f, sides: 12), glass, new Vector3(0, -0.138f, 0))
            .Add(Rod(fat * 0.62f, 0.07f, fat * 0.48f, 12), glass, new Vector3(0, 0.06f, 0)).Add(new TorusMesh { InnerRadius = fat * 0.42f, OuterRadius = fat * 0.66f, Rings = 14, RingSegments = 6 }, Body(f), new Vector3(0, 0.092f, 0));
        kit.Add(Rod(fat * 0.44f, 0.05f, fat * 0.5f, 10), Arts.Stuff("bark-palm", new Color(0.95f, 0.75f, 0.55f), 0.2f), new Vector3(0, 0.118f, 0));
        // Someone wanted it to stay shut.
        foreach (float turn in (ReadOnlySpan<float>)[0f, 90f])
            kit.Add(new TorusMesh { InnerRadius = 0.985f, OuterRadius = 1.045f, Rings = 24, RingSegments = 4 }, Trim(f), new Vector3(0, -0.045f, 0), new Vector3(90, turn, 0), new Vector3(fat, 0.09f, 0.096f));
        kit.Add(Handmade.Box(0.07f, 0.05f, 0.008f), Arts.Stuff("canvas", new Color(1.35f, 1.25f, 1f), 0.3f), new Vector3(0, -0.04f, fat + 0.002f), new Vector3(0, 0, 6));
        return kit.Done();
    }
}
