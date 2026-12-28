using System;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>The measures of a plain body that clothes are cut by. It stands with its arms held away, half way down. Everything along an arm is measured along its bones, going on from how far out the shoulder is.</summary>
public sealed class Measures
{
    public readonly float Shoulder, Elbow, Wrist, Arm, Hip, Knee, Ankle, Leg, Front, Foot, Shin;
    public readonly Vector3 Neck;
    public readonly bool Woman;
    // The left arm, and which way its bones go
    private readonly Vector3 _shoulder, _elbow, _wrist, _upper, _lower;
    private readonly BodyShape.Joints _leg;

    public Measures(BodyShape.Joints left, Vector3 neck, bool woman)
    {
        static Vector3 Right(Vector3 p) => new(MathF.Abs(p.X), p.Y, p.Z);
        (_shoulder, _elbow, _wrist, _leg) = (Right(left.Shoulder), Right(left.Elbow), Right(left.Wrist), left);
        (_upper, _lower) = ((_elbow - _shoulder).Normalized(), (_wrist - _elbow).Normalized());
        Shoulder = _shoulder.X;
        Elbow = Shoulder + _shoulder.DistanceTo(_elbow);
        Wrist = Elbow + _elbow.DistanceTo(_wrist);
        (Arm, Hip, Knee, Ankle) = (_shoulder.Y, left.Hip.Y, left.Knee.Y, left.Ankle.Y);
        (Leg, Front, Shin, Foot) = (MathF.Abs(left.Knee.X), left.Hip.Z, left.Knee.Z, left.Ankle.Z);
        (Neck, Woman) = (neck, woman);
    }

    /// <summary>Whether a place belongs to an arm or hand rather than to the trunk or a leg.</summary>
    public bool OnArm(Vector3 p) => MathF.Abs(p.X) > Shoulder + 0.02f + MathF.Max(0f, Hip + 0.1f - p.Y) * 0.35f;

    /// <summary>How far out along an arm a place is, or how far from the middle of the body if it isn't on an arm.</summary>
    public float Out(Vector3 p)
    {
        if (!OnArm(p))
            return MathF.Abs(p.X);
        var q = new Vector3(MathF.Abs(p.X), p.Y, p.Z);
        float lower = (q - _elbow).Dot(_lower);
        return lower > 0f ? Elbow + lower : MathF.Min(Elbow, Shoulder + (q - _shoulder).Dot(_upper));
    }

    /// <summary>From 0 at the shoulder to 1 at the wrist</summary>
    public float Along(Vector3 p) => (Out(p) - Shoulder) / (Wrist - Shoulder);

    /// <summary>From the bones of an arm to a place, and which way those bones go there.</summary>
    public (Vector3 From, Vector3 Way) Around(Vector3 p)
    {
        float side = p.X < 0f ? -1f : 1f;
        var q = new Vector3(MathF.Abs(p.X), p.Y, p.Z);
        float lower = (q - _elbow).Dot(_lower);
        var (from, way) = lower > 0f ? (q - _elbow - _lower * lower, _lower) : (q - _shoulder - _upper * (q - _shoulder).Dot(_upper), _upper);
        return (new Vector3(from.X * side, from.Y, from.Z), new Vector3(way.X * side, way.Y, way.Z));
    }

    /// <summary>How far above the bones of its arm a place is, where above is where the back of the hand looks.</summary>
    public float Over(Vector3 p)
    {
        var (from, way) = Around(p);
        return from.Dot(Back(way));
    }

    /// <summary>A place on the back of a hand, from far outside, and which way it is from there.</summary>
    /// <param name="past">How far beyond the wrist.</param>
    public (Vector3 From, Vector3 Way) Hand(float side, float past)
    {
        var way = new Vector3(_lower.X * side, _lower.Y, _lower.Z);
        var back = Back(way);
        return (new Vector3(_wrist.X * side, _wrist.Y, _wrist.Z) + way * past + back, -back);
    }

    private static Vector3 Back(Vector3 way) => (Vector3.Up - way * way.Y).Normalized();

    /// <summary>The middle of a leg at the height of a place.</summary>
    public Vector3 Bone(Vector3 p)
    {
        var at = p.Y > Knee ? _leg.Knee.Lerp(_leg.Hip, Math.Clamp((p.Y - Knee) / (Hip - Knee), 0f, 1f)) : _leg.Knee.Lerp(_leg.Ankle, Math.Clamp((Knee - p.Y) / (Knee - Ankle), 0f, 1f));
        return new Vector3(p.X < 0f ? -MathF.Abs(at.X) : MathF.Abs(at.X), p.Y, at.Z);
    }

    /// <summary>How far in front of the bones of its leg a place is.</summary>
    public float Before(Vector3 p) => p.Z - Bone(p).Z;
}
