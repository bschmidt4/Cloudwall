using System;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>A part of someone that can be taken hold of and pulled into shape.</summary>
/// <param name="Name">What it is called in the window.</param>
/// <param name="At">Where it is: on the plain head, or on the body at rest. On the left side if there are two.</param>
/// <param name="Reach">How large it is.</param>
/// <param name="X">What pulling it outwards changes, and how far that moves it at most.</param>
/// <param name="Y">The same for up.</param>
/// <param name="Z">And for forward.</param>
/// <param name="Spot">For places that can be pulled wherever someone wants, instead of changing shapes.</param>
/// <param name="Bone">For parts of the body: which bone it hangs on.</param>
public sealed record Handle(string Name, Vector3 At, float Reach, (Shape Shape, float Much)? X = null, (Shape Shape, float Much)? Y = null, (Shape Shape, float Much)? Z = null, string Bone = "", Spot? Spot = null)
{
    /// <summary>All places that can be pulled freely.</summary>
    public static readonly Handle[] Free = [.. HeadShape.Spots.Select((s, i) => new Handle(Words(((Spot)i).ToString()), s.At, s.Reach, Spot: (Spot)i))];

    /// <summary>"SweptBack" as "Swept back".</summary>
    public static string Words(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));

    /// <summary>In the space of the plain head.</summary>
    public static readonly Handle[] Head =
    [
        new("Top of the head", new(0f, 0.45f, -0.05f), 0.16f, X: (Shape.HeadWidth, 0.05f), Y: (Shape.HeadHeight, 0.065f), Z: (Shape.HeadDepth, 0.05f)),
        new("Side of the head", new(0.245f, 0.22f, 0.0f), 0.13f, X: (Shape.HeadWidth, 0.037f), Y: (Shape.HeadHeight, 0.035f)),
        new("Back of the head", new(0f, 0.2f, -0.34f), 0.2f, Y: (Shape.HeadHeight, 0.035f), Z: (Shape.HeadDepth, -0.039f)),
        new("Forehead", new(0f, 0.27f, 0.25f), 0.12f, Y: (Shape.HeadHeight, 0.045f), Z: (Shape.Forehead, 0.05f)),
        new("Brow", new(0.09f, 0.155f, 0.26f), 0.055f, X: (Shape.BrowSpacing, 0.016f), Y: (Shape.BrowHeight, 0.028f), Z: (Shape.BrowRidge, 0.032f)),
        new("Upper eyelid", new(0.104f, 0.106f, 0.245f), 0.02f, X: (Shape.EyeSpacing, 0.022f), Y: (Shape.EyeOpen, 0.012f), Z: (Shape.EyeDepth, -0.028f)),
        new("Eye", new(0.104f, 0.080f, 0.24f), 0.035f, X: (Shape.EyeSpacing, 0.022f), Y: (Shape.EyeHeight, 0.026f), Z: (Shape.EyeDepth, -0.028f)),
        new("Corner of the eye", new(0.156f, 0.085f, 0.21f), 0.022f, X: (Shape.EyeSize, 0.015f), Y: (Shape.EyeTilt, 0.016f)),
        new("Bridge of the nose", new(0f, 0.055f, 0.31f), 0.035f, Y: (Shape.NoseLength, -0.02f), Z: (Shape.NoseBridge, 0.032f)),
        new("Tip of the nose", new(0f, -0.03f, 0.34f), 0.035f, Y: (Shape.NoseTip, 0.024f), Z: (Shape.NoseOut, 0.055f)),
        new("Base of the nose", new(0f, -0.062f, 0.315f), 0.022f, Y: (Shape.NoseLength, -0.034f), Z: (Shape.NoseOut, 0.055f)),
        new("Side of the nose", new(0.048f, -0.042f, 0.28f), 0.026f, X: (Shape.NoseWidth, 0.02f), Y: (Shape.NoseLength, -0.034f), Z: (Shape.Nostrils, 0.016f)),
        new("Upper lip", new(0f, -0.116f, 0.31f), 0.026f, X: (Shape.MouthWidth, 0.03f), Y: (Shape.UpperLip, 0.012f), Z: (Shape.MouthOut, 0.028f)),
        new("Mouth", new(0.045f, -0.139f, 0.295f), 0.03f, X: (Shape.MouthWidth, 0.03f), Y: (Shape.MouthHeight, 0.022f), Z: (Shape.MouthOut, 0.028f)),
        new("Corner of the mouth", new(0.09f, -0.138f, 0.26f), 0.028f, X: (Shape.MouthWidth, 0.029f), Y: (Shape.MouthCorners, 0.018f)),
        new("Lower lip", new(0f, -0.162f, 0.30f), 0.026f, X: (Shape.MouthWidth, 0.03f), Y: (Shape.LowerLip, -0.012f), Z: (Shape.MouthOut, 0.028f)),
        new("Cheekbone", new(0.168f, 0.015f, 0.17f), 0.06f, X: (Shape.CheekBones, 0.024f), Z: (Shape.CheekBones, 0.028f)),
        new("Cheek", new(0.155f, -0.085f, 0.16f), 0.065f, X: (Shape.CheekFullness, 0.036f), Z: (Shape.CheekFullness, 0.03f)),
        new("Jaw", new(0.2f, -0.175f, 0.05f), 0.08f, X: (Shape.JawWidth, 0.048f), Y: (Shape.JawHeight, 0.036f)),
        new("Chin", new(0f, -0.245f, 0.275f), 0.055f, X: (Shape.ChinWidth, 0.03f), Y: (Shape.ChinLength, -0.045f), Z: (Shape.ChinOut, 0.045f)),
        new("Side of the chin", new(0.085f, -0.235f, 0.22f), 0.045f, X: (Shape.ChinWidth, 0.034f), Y: (Shape.ChinLength, -0.045f), Z: (Shape.ChinOut, 0.045f)),
        new("Ear", new(0.265f, 0.02f, -0.09f), 0.09f, X: (Shape.EarOut, 0.045f), Y: (Shape.EarSize, 0.035f)),
        new("Neck", new(0.14f, -0.33f, -0.02f), 0.09f, X: (Shape.Neck, 0.05f)),
    ];

    /// <summary>In meters, on the body at rest. How far they go is made larger than it is, as fingers and mice are no finer than that.</summary>
    public static readonly Handle[] Body =
    [
        new("Height", new(0f, 1.70f, 0.03f), 0.12f, X: (Shape.HeadSize, 0.08f), Y: (Shape.Height, 0.17f), Bone: "Head"),
        new("Neck", new(0.06f, 1.50f, -0.03f), 0.05f, X: (Shape.Neck, 0.06f), Bone: "Neck"),
        new("Shoulder", new(0.21f, 1.42f, -0.03f), 0.08f, X: (Shape.Shoulders, 0.08f), Y: (Shape.Muscle, 0.10f), Bone: "LeftArm"),
        new("Chest", new(0.08f, 1.29f, 0.09f), 0.09f, X: (Shape.Muscle, 0.12f), Y: (Shape.Chest, 0.10f), Z: (Shape.Chest, 0.09f), Bone: "Spine2"),
        new("Belly", new(0f, 1.09f, 0.09f), 0.10f, X: (Shape.Fat, 0.14f), Y: (Shape.Fat, -0.18f), Z: (Shape.Fat, 0.18f), Bone: "Spine1"),
        new("Waist", new(0.13f, 1.12f, 0.02f), 0.06f, X: (Shape.Waist, 0.08f), Bone: "Spine1"),
        new("Hips", new(0.16f, 0.97f, 0f), 0.09f, X: (Shape.Hips, 0.08f), Bone: "Hips"),
        new("Upper arm", new(0.28f, 1.28f, -0.06f), 0.08f, X: (Shape.Arms, 0.07f), Z: (Shape.Muscle, 0.10f), Bone: "LeftArm"),
        new("Lower arm", new(0.40f, 1.09f, -0.03f), 0.08f, X: (Shape.Arms, 0.07f), Bone: "LeftForeArm"),
        new("Thigh", new(0.13f, 0.74f, 0f), 0.10f, X: (Shape.Legs, 0.07f), Bone: "LeftUpLeg"),
        new("Lower leg", new(0.14f, 0.36f, -0.03f), 0.10f, X: (Shape.Legs, 0.07f), Bone: "LeftLeg"),
    ];

    /// <summary>What pulling it by so much makes of a guise.</summary>
    /// <param name="side">-1 on the right side of someone, and 1 on the left.</param>
    public Guise Pull(Guise from, Vector3 by, float side)
    {
        // Several may change the same thing.
        foreach (var (what, much) in new[] { (X, by.X * side), (Y, by.Y), (Z, by.Z) })
            if (what is { } w)
                from = from.With(w.Shape, from[w.Shape] + much / w.Much);
        return from;
    }

    /// <summary>What pulling a free place by so much makes of a guise.</summary>
    /// <param name="alike">The other side goes along, so that the face stays the same on both.</param>
    public Guise PullFree(Guise from, Vector3 by, float side, bool alike)
    {
        if (Spot is not { } spot)
            return from;
        bool pair = spot >= Guise.FirstPair;
        by /= HeadShape.Furthest(spot);
        foreach (bool right in pair && alike ? new[] { false, true } : [pair && side < 0f])
        {
            var was = from.At(spot, right);
            from = from.With(was with { X = was.X + (pair ? by.X * side : alike ? 0f : by.X), Y = was.Y + by.Y, Z = was.Z + by.Z });
        }
        return from;
    }

    /// <summary>The part of the head that a place on it belongs to.</summary>
    /// <param name="free">Whether to look for a place that can be pulled freely.</param>
    public static Handle Of(Vector3 plain, bool free = false) => (free ? Free : Head).MinBy(h => (new Vector3(MathF.Abs(plain.X), plain.Y, plain.Z) - h.At).Length() / MathF.Sqrt(h.Reach))!;
}
