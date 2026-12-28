using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>How a guise moves the points of a body: muscles, fat, and how wide it is where. Works on a body at rest that looks along +Z.</summary>
public static class BodyShape
{
    /// <summary>Which part of the body a point belongs to, from the bones that move it. They add up to 1 at most.</summary>
    public readonly record struct Parts(float UpperArm, float LowerArm, float Hand, float Thigh, float Calf, float Foot)
    {
        public float Trunk => Math.Clamp(1f - UpperArm - LowerArm - Hand - Thigh - Calf - Foot, 0f, 1f);
    }

    /// <summary>Where the joints of one side are. The other side is the mirror of it, or nearly.</summary>
    public readonly record struct Joints(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Hip, Vector3 Knee, Vector3 Ankle);

    private static float Step(float from, float to, float v) => HeadShape.Step(from, to, v);
    private static float Bump(float v, float at, float wide) => MathF.Exp(-(v - at) * (v - at) / (wide * wide));

    /// <summary>How much further from its middle the neck is. The head and the body share this, so that they stay together.</summary>
    public static float NeckGrows(Guise g) => 0.17f * g[Shape.Neck] + 0.11f * g[Shape.Muscle] + (g[Shape.Fat] > 0f ? 0.20f : 0.08f) * g[Shape.Fat];

    /// <param name="neck">The middle of the neck where the head is joined to it.</param>
    public static Vector3 Move(Vector3 p, in Parts part, in Joints left, in Joints right, Vector3 neck, bool woman, Guise g)
    {
        var joints = p.X > 0f ? left : right;
        float muscle = g[Shape.Muscle], fat = g[Shape.Fat], more = MathF.Max(fat, 0f), less = MathF.Min(fat, 0f);
        muscle *= muscle > 0f ? 1.35f : 0.8f;
        var d = Vector3.Zero;

        Vector3 Out(Vector3 from, Vector3 to, out float along)
        {
            var way = to - from;
            along = Math.Clamp((p - from).Dot(way) / way.LengthSquared(), -0.2f, 1.2f);
            return p - (from + way * along);
        }
        // Limbs get thicker around their bones, most where their muscles are.
        float arms = g[Shape.Arms], legs = g[Shape.Legs];
        if (part.UpperArm > 0f)
        {
            var o = Out(joints.Shoulder, joints.Elbow, out float along);
            d += o * part.UpperArm * (0.24f * arms + muscle * (0.12f + 0.24f * Bump(along, 0.45f, 0.35f)) + 0.46f * more + 0.20f * less);
        }
        if (part.LowerArm > 0f)
        {
            var o = Out(joints.Elbow, joints.Wrist, out float along);
            float share = 1f - 0.75f * Step(0.4f, 1f, along);
            d += o * part.LowerArm * share * (0.22f * arms + 0.22f * muscle + 0.36f * more + 0.15f * less);
        }
        if (part.Thigh > 0f)
        {
            var o = Out(joints.Hip, joints.Knee, out float along);
            d += o * part.Thigh * (0.20f * legs + muscle * (0.06f + 0.14f * Bump(along, 0.4f, 0.4f)) + 0.36f * more * (1f - 0.5f * Step(0.5f, 1f, along)) + 0.14f * less);
        }
        if (part.Calf > 0f)
        {
            var o = Out(joints.Knee, joints.Ankle, out float along);
            float share = 1f - 0.8f * Step(0.55f, 1f, along);
            d += o * part.Calf * share * (0.20f * legs + 0.20f * muscle + 0.30f * more + 0.14f * less);
        }

        // The trunk around its middle, which lies a little behind 0
        float trunk = part.Trunk;
        if (trunk > 0f)
        {
            float y = p.Y, hips = joints.Hip.Y;
            float middle = (left.Hip.Z + right.Hip.Z) / 2f;
            var o = new Vector3(p.X, 0f, p.Z - middle);
            float below = Step(neck.Y - 0.03f, neck.Y - 0.13f, y);
            float chest = Bump(y, 1.28f, 0.13f), waist = Bump(y, 1.10f, 0.10f), hip = Bump(y, hips + 0.02f, 0.11f);
            float ahead = Step(-0.02f, 0.10f, o.Z), behind = Step(0.0f, -0.10f, o.Z);
            float wide = 0.12f * muscle * chest - 0.035f * muscle * waist + more * (0.20f * chest + 0.68f * waist + 0.42f * hip) + less * (0.07f * chest + 0.15f * waist + 0.11f * hip) + 0.19f * g[Shape.Waist] * waist + 0.19f * g[Shape.Hips] * hip;
            float deep = 0.13f * muscle * chest - 0.02f * muscle * waist + more * (0.20f * chest + 0.55f * waist + 0.36f * hip) + less * (0.08f * chest + 0.17f * waist + 0.12f * hip) + 0.14f * g[Shape.Waist] * waist + 0.14f * g[Shape.Hips] * hip;
            d.X += o.X * wide * trunk * below;
            d.Z += o.Z * deep * trunk * below;
            // A belly, and what sits behind
            float round = MathF.Exp(-p.X * p.X / 0.018f);
            d.Z += trunk * ahead * round * Bump(y, 1.07f, 0.12f) * (0.18f * more + 0.014f * less);
            d.Z -= trunk * behind * Bump(MathF.Abs(p.X), 0.075f, 0.07f) * Bump(y, hips - 0.01f, 0.08f) * (0.055f * more + 0.028f * g[Shape.Hips] + 0.012f * muscle);
            // The chest
            float mound = Bump(MathF.Abs(p.X), 0.082f, 0.062f) * Bump(y, woman ? 1.275f : 1.315f, woman ? 0.062f : 0.07f) * Step(0.02f, 0.09f, o.Z);
            float much = woman ? 0.042f * g[Shape.Chest] + 0.018f * more + 0.010f * less : 0.034f * g[Shape.Chest] + 0.022f * muscle + 0.028f * more;
            d.Z += trunk * mound * much;
            d.Y -= trunk * mound * 0.012f * more;
            // Shoulders slope up to a strong neck.
            d.Y += trunk * Bump(MathF.Abs(p.X), 0.09f, 0.05f) * Step(neck.Y - 0.16f, neck.Y - 0.05f, y) * Step(neck.Y, neck.Y - 0.03f, y) * 0.018f * MathF.Max(muscle, 0f);
            // The neck
            float near = Step(neck.Y - 0.09f, neck.Y - 0.015f, y) * Step(0.12f, 0.085f, MathF.Abs(p.X));
            d += new Vector3(p.X - neck.X, 0f, p.Z - neck.Z) * near * NeckGrows(g);
        }
        return p + d;
    }

    /// <summary>How much further apart the shoulders are, as a share of how far they are.</summary>
    public static float ShouldersGrow(Guise g) => 0.13f * g[Shape.Shoulders] + 0.045f * g[Shape.Muscle] + 0.07f * g[Shape.Fat];

    /// <summary>How far the arms are held away from the body so that they don't go into it, in radians.</summary>
    public static float ArmsAway(Guise g) => MathF.Max(0f, 0.27f * MathF.Max(0f, g[Shape.Fat]) + 0.05f * MathF.Max(0f, g[Shape.Muscle]) + 0.05f * g[Shape.Hips] + 0.04f * g[Shape.Arms] - 0.05f * g[Shape.Shoulders]);
}
