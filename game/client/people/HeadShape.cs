using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>
/// How a guise moves every point of a head. It works on points in the space of the plain head, whatever is there: skin, hair and beards all go along.
/// In that space the head is about one high, looks along +Z, and is the same on both sides. The numbers here were measured on it.
/// </summary>
public static class HeadShape
{
    /// <summary>The middle of the left eye. The right one is on the other side of 0.</summary>
    public static readonly Vector3 Eye = new(0.104f, 0.085f, 0.24f);
    /// <summary>The middle of what hair grows on</summary>
    public static readonly Vector3 Skull = new(0f, 0.15f, -0.04f);

    public static float Step(float from, float to, float v)
    {
        float t = Math.Clamp((v - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>1 at a place, and fading over about the size of an egg around it.</summary>
    private static float Near(Vector3 p, float x, float y, float z, float rx, float ry, float rz)
    {
        float a = (p.X - x) / rx, b = (p.Y - y) / ry, c = (p.Z - z) / rz;
        return MathF.Exp(-(a * a + b * b + c * c));
    }

    /// <summary>1 on the neck and 0 on the head.</summary>
    public static float OnNeck(Vector3 p) => MathF.Max(Step(-0.30f, -0.40f, p.Y), Step(-0.12f, -0.33f, p.Y) * Step(0.14f, 0.03f, p.Z));

    /// <summary>Where a point of the plain head gets to.</summary>
    public static Vector3 Move(Vector3 at, Guise g) => Move(at, g.Shares);

    /// <summary>The same, for shapes that are not a guise yet.</summary>
    public static Vector3 Move(Vector3 at, Shares g)
    {
        float side = at.X < 0f ? -1f : 1f;
        // Everything is reckoned on one side.
        var p = new Vector3(MathF.Abs(at.X), at.Y, at.Z);
        var d = Vector3.Zero;
        float head = 1f - OnNeck(p), front = Step(0.0f, 0.16f, p.Z), fat = g[Shape.Fat];

        // The head as a whole
        d.X += p.X * 0.15f * g[Shape.HeadWidth] * head;
        d.Y += (p.Y + 0.05f) * (p.Y > -0.05f ? 0.13f : 0.04f) * g[Shape.HeadHeight] * head;
        d.Z += (p.Z + 0.04f) * 0.13f * g[Shape.HeadDepth] * head * Step(0.30f, 0.10f, p.Z - 0.12f * Step(0.0f, 0.2f, p.Y));
        float w = Near(p, 0f, 0.30f, 0.24f, 0.24f, 0.13f, 0.2f);
        d.Z += w * 0.05f * g[Shape.Forehead];
        // Leaning back, or bulging out over the brows
        d.Z -= Step(0.12f, 0.42f, p.Y) * Step(-0.10f, 0.18f, p.Z) * 0.075f * g[Shape.ForeheadSlope];
        d += new Vector3(0.9f, 0f, 0.35f) * Near(p, 0.215f, 0.14f, 0.12f, 0.06f, 0.075f, 0.10f) * 0.032f * g[Shape.Temples];
        // All from the eyes down to the chin
        d.Y -= Step(0.04f, -0.26f, p.Y) * Step(-0.06f, 0.14f, p.Z) * 0.075f * g[Shape.FaceLength];

        // Brows
        w = Near(p, 0.09f, 0.15f, 0.25f, 0.10f, 0.045f, 0.12f);
        d.Y += w * 0.028f * g[Shape.BrowHeight];
        w = Near(p, 0.075f, 0.14f, 0.27f, 0.10f, 0.035f, 0.1f);
        d.Z += w * 0.032f * g[Shape.BrowRidge];
        d.Y -= w * 0.007f * g[Shape.BrowRidge];

        // Eyes. What is close around them goes along as it is, and the rest gives way.
        var eye = p - Eye;
        float away = MathF.Sqrt(eye.X * eye.X + eye.Y * eye.Y * 2.2f);
        w = Step(0.115f, 0.05f, away) * front;
        float size = 0.28f * g[Shape.EyeSize], open = g[Shape.EyeOpen] * (g[Shape.EyeOpen] < 0f ? 0.45f : 0.55f);
        d.X += w * eye.X * (size + 0.26f * g[Shape.EyeWidth]);
        d.Y += w * eye.Y * (size + open * Step(0.075f, 0.03f, MathF.Abs(eye.Y)));
        float tilt = 0.42f * g[Shape.EyeTilt];
        d.X += w * -eye.Y * tilt;
        d.Y += w * eye.X * tilt;
        w = Step(0.15f, 0.06f, away) * front;
        d.X += w * 0.022f * g[Shape.EyeSpacing] * Step(0.02f, 0.05f, p.X);
        d.Y += w * 0.026f * g[Shape.EyeHeight];
        d.Z -= w * 0.028f * g[Shape.EyeDepth];

        d += new Vector3(-0.007f, -0.013f, 0f) * Near(p, 0.060f, 0.076f, 0.25f, 0.024f, 0.022f, 0.06f) * g[Shape.InnerCorners];
        d.Z += Near(p, 0.105f, 0.036f, 0.25f, 0.046f, 0.019f, 0.07f) * 0.016f * g[Shape.EyeBags];

        // The nose, more and more from its bridge to its tip
        float down = Step(0.11f, -0.03f, p.Y) * Step(-0.105f, -0.066f, p.Y), slim = Step(0.10f, 0.035f, p.X) * Step(0.2f, 0.25f, p.Z);
        d.X += p.X * 0.42f * g[Shape.NoseWidth] * down * slim;
        d.Y -= 0.034f * g[Shape.NoseLength] * down * slim;
        d.Z += 0.055f * g[Shape.NoseOut] * down * MathF.Exp(-p.X * p.X / 0.0022f) * front;
        d.Z += Near(p, 0f, 0.045f, 0.30f, 0.034f, 0.05f, 0.12f) * 0.032f * g[Shape.NoseBridge];
        d.Z += Near(p, 0f, 0.108f, 0.29f, 0.042f, 0.036f, 0.10f) * 0.030f * g[Shape.NoseRoot];
        d.Y += Near(p, 0f, -0.035f, 0.34f, 0.045f, 0.036f, 0.07f) * 0.026f * g[Shape.NoseTip];
        d.X += Near(p, 0.046f, -0.042f, 0.29f, 0.024f, 0.028f, 0.06f) * 0.016f * g[Shape.Nostrils];
        w = Step(-0.02f, 0.02f, p.Y) * Step(0.125f, 0.085f, p.Y) * Step(0.085f, 0.03f, p.X) * Step(0.2f, 0.25f, p.Z);
        d.X += p.X * 0.6f * g[Shape.BridgeWidth] * w;
        // Bent out like that of an eagle, or in
        d.Z += Near(p, 0f, 0.012f, 0.32f, 0.032f, 0.030f, 0.12f) * 0.030f * g[Shape.BridgeHump];
        d += (p - new Vector3(0f, -0.04f, 0.30f)) * Near(p, 0f, -0.04f, 0.33f, 0.042f, 0.034f, 0.06f) * 0.5f * g[Shape.TipSize];

        // The mouth
        w = Step(0.16f, 0.09f, p.X) * Step(0.085f, 0.045f, MathF.Abs(p.Y + 0.14f)) * front;
        d.X += w * p.X * 0.32f * g[Shape.MouthWidth];
        d.Y += w * 0.022f * g[Shape.MouthHeight];
        d.Z += w * 0.028f * g[Shape.MouthOut] * Step(0.13f, 0.03f, p.X);
        float lip = Step(0.095f, 0.03f, p.X) * front;
        w = lip * MathF.Exp(-MathF.Pow((p.Y + 0.122f) / 0.013f, 2f));
        d += new Vector3(0f, 0.010f, 0.014f) * w * g[Shape.UpperLip];
        w = lip * MathF.Exp(-MathF.Pow((p.Y + 0.158f) / 0.016f, 2f));
        d += new Vector3(0f, -0.010f, 0.016f) * w * g[Shape.LowerLip];
        d.Y += Near(p, 0.085f, -0.138f, 0.26f, 0.032f, 0.03f, 0.1f) * 0.020f * g[Shape.MouthCorners];

        d.Y += (Near(p, 0.026f, -0.111f, 0.305f, 0.017f, 0.012f, 0.06f) * 0.009f - Near(p, 0f, -0.112f, 0.31f, 0.013f, 0.012f, 0.06f) * 0.007f) * g[Shape.CupidBow];

        // Cheeks, jaw and chin
        w = Near(p, 0.165f, 0.02f, 0.17f, 0.065f, 0.055f, 0.11f);
        d += new Vector3(0.6f, 0f, 0.75f) * w * 0.036f * g[Shape.CheekBones];
        w = Near(p, 0.155f, -0.09f, 0.16f, 0.075f, 0.085f, 0.12f);
        d += new Vector3(0.85f, 0f, 0.4f) * w * (0.042f * g[Shape.CheekFullness] + (fat > 0f ? 0.055f : 0.03f) * fat);
        w = Near(p, 0.19f, -0.17f, 0.05f, 0.11f, 0.10f, 0.17f) * head;
        d.X += w * (0.048f * g[Shape.JawWidth] + (fat > 0f ? 0.045f : 0.015f) * fat);
        d.Y += w * 0.036f * g[Shape.JawHeight];
        float chin = Step(-0.175f, -0.265f, p.Y) * Step(0.04f, 0.18f, p.Z);
        d.Y -= chin * 0.045f * g[Shape.ChinLength];
        d.Z += chin * 0.045f * g[Shape.ChinOut];
        d.X += Near(p, 0.075f, -0.245f, 0.24f, 0.06f, 0.055f, 0.1f) * 0.034f * g[Shape.ChinWidth];
        d -= new Vector3(0.75f, 0f, 0.6f) * Near(p, 0.155f, -0.065f, 0.18f, 0.05f, 0.055f, 0.09f) * 0.034f * g[Shape.CheekHollow];
        d += new Vector3(0.55f, -0.75f, -0.35f) * Near(p, 0.20f, -0.185f, 0.0f, 0.06f, 0.055f, 0.08f) * 0.036f * g[Shape.JawAngle];
        d.Z += (Near(p, 0.030f, -0.24f, 0.28f, 0.018f, 0.035f, 0.07f) * 0.4f - Near(p, 0f, -0.24f, 0.29f, 0.013f, 0.038f, 0.07f)) * 0.018f * g[Shape.ChinCleft];
        d += new Vector3(0f, -0.045f, 0.02f) * Near(p, 0f, -0.30f, 0.14f, 0.13f, 0.045f, 0.10f) * g[Shape.UnderChin];
        // A second one
        if (fat > 0f)
            d += new Vector3(0f, -0.055f, 0.03f) * Near(p, 0f, -0.30f, 0.14f, 0.13f, 0.045f, 0.10f) * fat;

        // Ears
        w = Step(0.222f, 0.25f, p.X) * Step(0.17f, 0.12f, MathF.Abs(p.Y - 0.02f)) * Step(0.04f, 0.0f, p.Z);
        d += (p - new Vector3(0.232f, 0.02f, -0.06f)) * w * 0.38f * g[Shape.EarSize];
        d.X += w * 0.045f * g[Shape.EarOut] * Step(0.0f, -0.12f, p.Z);

        // To a point like those of elves, or rounder
        float tip = MathF.Max(0f, (p.Y - 0.045f) / 0.075f);
        if (g[Shape.EarPoint] > 0f)
        {
            // Up in the middle, and everything beside it drawn towards that
            float beside = (p.Z + 0.075f) / 0.038f, high = MathF.Min(tip, 1.3f);
            d += w * g[Shape.EarPoint] * new Vector3(0.020f * high, 0.105f * high * high * MathF.Exp(-beside * beside), -(p.Z + 0.075f) * 0.55f * MathF.Min(1f, high) - 0.045f * high * high);
        }
        else
            d.Y += w * tip * tip * 0.020f * g[Shape.EarPoint];
        d.Y -= w * Step(-0.015f, -0.075f, p.Y) * 0.034f * g[Shape.EarLobe];
        d += new Vector3(0f, p.Z + 0.06f, 0.02f - p.Y) * w * 0.45f * g[Shape.EarTilt];
        d.Y += w * 0.045f * g[Shape.EarHeight];

        var moved = p + d;
        moved.X = moved.X * side;
        // What isn't the same on both sides
        moved.Y += Near(p, 0.085f, -0.138f, 0.26f, 0.042f, 0.034f, 0.1f) * 0.019f * g[Shape.Smirk] * side;
        moved.X += Near(p, 0f, 0.0f, 0.32f, 0.05f, 0.045f, 0.09f) * 0.028f * g[Shape.Crooked];
        // Whatever someone pulled by hand
        foreach (var pull in g.Pulls)
        {
            var (from, reach) = Spots[(int)pull.Spot];
            float its = pull.Right ? -1f : 1f;
            var off = (at - new Vector3(from.X * its, from.Y, from.Z)) / (reach * Wide);
            if (off.LengthSquared() < 9f)
                moved += new Vector3(pull.X * its, pull.Y, pull.Z) * MathF.Exp(-off.LengthSquared()) * Furthest(pull.Spot) * head;
        }
        // Larger or smaller around the top of the neck
        return moved + (moved - new Vector3(0f, -0.25f, -0.06f)) * 0.09f * g[Shape.HeadSize] * head;
    }

    /// <summary>Where each <see cref="Spot"/> is, on the left side if there are two, and how much around it goes along.</summary>
    public static readonly (Vector3 At, float Reach)[] Spots =
    [
        (new(0f, 0.47f, -0.08f), 0.15f), (new(0f, 0.27f, 0.25f), 0.085f), (new(0f, 0.14f, 0.285f), 0.040f), (new(0f, 0.05f, 0.31f), 0.034f), (new(0f, -0.03f, 0.345f), 0.034f), (new(0f, -0.068f, 0.315f), 0.024f),
        (new(0f, -0.118f, 0.31f), 0.024f), (new(0f, -0.160f, 0.30f), 0.024f), (new(0f, -0.195f, 0.285f), 0.028f), (new(0f, -0.25f, 0.275f), 0.048f), (new(0f, -0.31f, 0.14f), 0.07f), (new(0f, 0.20f, -0.34f), 0.15f),
        // On both sides
        (new(0.15f, 0.40f, -0.03f), 0.11f), (new(0.24f, 0.22f, -0.02f), 0.095f), (new(0.14f, 0.25f, 0.21f), 0.07f), (new(0.205f, 0.13f, 0.14f), 0.05f), (new(0.045f, 0.14f, 0.28f), 0.028f), (new(0.10f, 0.155f, 0.265f), 0.032f),
        (new(0.155f, 0.145f, 0.215f), 0.034f), (new(0.060f, 0.075f, 0.25f), 0.020f), (new(0.104f, 0.107f, 0.25f), 0.021f), (new(0.150f, 0.087f, 0.215f), 0.022f), (new(0.104f, 0.062f, 0.245f), 0.021f), (new(0.11f, 0.025f, 0.235f), 0.032f),
        (new(0.032f, 0.03f, 0.29f), 0.024f), (new(0.046f, -0.042f, 0.285f), 0.024f), (new(0.175f, 0.02f, 0.16f), 0.05f), (new(0.11f, -0.04f, 0.24f), 0.042f), (new(0.165f, -0.09f, 0.15f), 0.052f), (new(0.125f, -0.135f, 0.225f), 0.034f),
        (new(0.083f, -0.139f, 0.265f), 0.023f), (new(0.030f, -0.112f, 0.305f), 0.018f), (new(0.205f, -0.17f, 0.04f), 0.07f), (new(0.15f, -0.235f, 0.15f), 0.05f), (new(0.075f, -0.245f, 0.24f), 0.038f),
        (new(0.262f, 0.10f, -0.08f), 0.045f), (new(0.275f, 0.03f, -0.12f), 0.042f), (new(0.243f, -0.055f, -0.05f), 0.034f),
    ];

    private const float Wide = 1.15f;
    /// <summary>How far a place can be pulled each way. Any further and the skin would fold over itself.</summary>
    public static float Furthest(Spot place) => Spots[(int)place].Reach * 1.2f;

    // --- Where hair grows ------------------------------------------------------------------------

    /// <summary>How low hair grows at each angle around the head, from the front at 0 to the back at 180 degrees.</summary>
    private static readonly (float Angle, float Y)[] Line =
        [(0f, 0.325f), (22f, 0.325f), (40f, 0.265f), (55f, 0.19f), (66f, 0.12f), (72f, 0.035f), (82f, 0.03f), (88f, 0.12f), (100f, 0.145f), (112f, 0.12f), (120f, -0.02f), (135f, -0.13f), (155f, -0.18f), (180f, -0.185f)];

    /// <summary>How far inside of where hair grows a point of the head is. Below 0 outside.</summary>
    /// <param name="back">How far the hairline draws back from the forehead, or below 0 how far down it comes.</param>
    public static float Scalp(Vector3 p, float back = 0f)
    {
        float angle = Mathf.RadToDeg(MathF.Atan2(MathF.Abs(p.X), p.Z - Skull.Z));
        int i = 1;
        while (i < Line.Length - 1 && Line[i].Angle < angle)
            i++;
        var (a, b) = (Line[i - 1], Line[i]);
        float line = Mathf.Lerp(a.Y, b.Y, Step(a.Angle, b.Angle, angle));
        // Most at the temples, as it does with the years
        line += back > 0f ? back * (0.055f * Step(75f, 40f, angle) + 0.060f * MathF.Exp(-MathF.Pow((angle - 34f) / 15f, 2f))) : back * 0.045f * Step(70f, 45f, angle);
        return p.Y - line;
    }

    public static bool IsEar(Vector3 p) => p.Y is > -0.09f and < 0.13f && p.Z is > -0.175f and < 0.0f && MathF.Abs(p.X) > 0.232f + 0.024f * Step(-0.05f, 0.06f, p.Y);

    /// <summary>The same for a beard with everything that belongs to one.</summary>
    public static float Beard(Vector3 p)
    {
        float x = MathF.Abs(p.X);
        if (p.Z < -0.05f || IsEar(p))
            return -1f;
        // From below the nose over the cheeks up to the ears
        float top = x < 0.07f ? -0.072f : x < 0.11f ? Mathf.Lerp(-0.072f, -0.105f, (x - 0.07f) / 0.04f) : x < 0.19f ? Mathf.Lerp(-0.105f, -0.03f, (x - 0.11f) / 0.08f) : Mathf.Lerp(-0.03f, 0.08f, Math.Clamp((x - 0.19f) / 0.04f, 0f, 1f));
        float inside = MathF.Min(top - p.Y, p.Y + 0.318f);
        // Not on the lips
        float lips = MathF.Sqrt(MathF.Pow(x / 0.088f, 2f) + MathF.Pow((p.Y + 0.139f) / 0.037f, 2f)) - 1f;
        return MathF.Min(inside, lips * 0.04f + (p.Z < 0.15f ? 1f : 0f));
    }
}
