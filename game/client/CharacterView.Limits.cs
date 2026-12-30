using System;
using Cloudwall.Game.Client.Art;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// How far joints go, and that arms stay out of the body. A hand has to be where it is, but the elbow is free to go around the line from the shoulder to
/// the hand. It goes wherever that is easiest for shoulder, elbow, lower arm and wrist, as it does for everyone.
/// </summary>
public partial class CharacterView
{
    /// <summary>The least that is left between upper and lower arm, and between the thigh and the lower leg. In radians.</summary>
    private const float ElbowShuts = 0.55f, KneeShuts = 0.62f;
    /// <summary>How far the lower arm rolls to either side from where the thumb points ahead.</summary>
    private const float Rolls = 1.55f;
    /// <summary>A hand is in line with the lower arm. It goes up and down from there, but next to nothing to either side.</summary>
    private const float WristBends = 0.85f, WristAside = 0.1f;
    /// <summary>How far one part of the back, and the head on the neck, turn against what is below.</summary>
    private const float BackTurns = 0.42f, HeadTurns = 1.25f;

    private Trunk? _trunk;
    /// <summary>Whether they are too far away for anyone to see such a thing.</summary>
    private bool Far3 => IsInsideTree() && GetViewport()?.GetCamera3D() is { } eye && eye.GlobalPosition.DistanceSquaredTo(GlobalPosition) > 40f * 40f;
    private Mesh? _trunkOf;

    /// <summary>Finds out where the body is now.</summary>
    private bool Bulk()
    {
        if (_body.Skins.Count == 0)
            return false;
        // Clothes are drawn instead of what is below them, so that is no longer part of the skin.
        var mesh = _like?.Body ?? _trunkOf ?? _body.Skins[0].Mesh;
        if (_trunkOf != mesh || _trunk == null)
        {
            (_trunkOf, _trunk) = (mesh, Trunk.Of(_body, mesh, _like?.Head));
            _girth = _trunk is { Empty: false } ? new Vector2(Mathf.Clamp(_trunk.Waist - 0.17f, 0f, 0.15f), Mathf.Clamp(_trunk.Belly - 0.13f, 0f, 0.18f)) : default;
        }
        if (_trunk is not { Empty: false })
            return false;
        _trunk.Follow(_body);
        return true;
    }

    /// <summary>The nearest and furthest that a hand or a foot can be from where its limb begins.</summary>
    private static (float Least, float Most) Span(float upper, float lower, float shuts) => (Mathf.Sqrt(upper * upper + lower * lower - 2f * upper * lower * Mathf.Cos(shuts)), (upper + lower) * 0.995f);

    /// <summary>Where they hold something so that neither the hand nor the thing itself is inside of them.</summary>
    private Vector3 Clears(in Transform3D handle, float delta)
    {
        var pushed = Vector3.Zero;
        var way = -handle.Basis.Z.Normalized();
        // Those with a long shaft have a lot of it behind the hand.
        float back = _longShaft ? 0.95f : 0.14f, tip = _weapon ? Mathf.Min(_bladeLength, 1.2f) : 0.35f;
        for (int round = 0; round < 3; round++)
        {
            var worst = Vector3.Zero;
            for (float at = -back; at <= tip; at += 0.12f)
            {
                var push = _trunk!.Out(handle.Origin + pushed + way * at, Mathf.Abs(at) < 0.07f ? 0.055f : 0.03f);
                // The further from the hand, the less it is moved for that.
                push *= 1f - 0.35f * Mathf.Abs(at) / 1.2f;
                if (push.LengthSquared() > worst.LengthSquared())
                    worst = push;
            }
            if (worst == Vector3.Zero)
                break;
            pushed += worst;
        }
        pushed = pushed.LimitLength(0.24f);
        _clears = _frozen ? pushed : _clears.Lerp(pushed, 1f - Mathf.Exp(-30f * delta));
        return _clears;
    }

    private Vector3 _clears;
    /// <summary>How much wider and thicker they are than most.</summary>
    private Vector2 _girth;

    /// <summary>Whoever is stout holds everything further out.</summary>
    private Vector3 Outside(Vector3 to, float side) => to + new Vector3(_girth.X * Mathf.Clamp(to.X * side / 0.3f, 0f, 1f) * side, 0f, -_girth.Y * Mathf.Max(Mathf.SmoothStep(0.05f, -0.25f, to.Z), 1.6f * Mathf.SmoothStep(0f, 0.2f, -to.X * side))) * Mathf.SmoothStep(1.75f, 1.45f, to.Y);

    /// <summary>Clips that run kick up their heels further than a knee bends.</summary>
    private void Knees()
    {
        foreach (var (hip, knee, foot) in ((int, int, int)[])[(_leftHip, _leftKnee, _leftFoot), (_rightHip, _rightKnee, _rightFoot)])
        {
            Vector3 thigh = _body.PoseOf(hip).Origin - _body.PoseOf(knee).Origin, shin = _body.PoseOf(foot).Origin - _body.PoseOf(knee).Origin;
            float shuts = thigh.AngleTo(shin);
            if (shuts < KneeShuts && thigh.Cross(shin) is var hinge && hinge.LengthSquared() > 1e-8f)
                _body.Turn(knee, new Quaternion(hinge.Normalized(), KneeShuts - shuts));
        }
    }

    /// <summary>Lets an elbow go where it hurts least. The hand stays where it is and as it is.</summary>
    /// <param name="holds">Whether the hand is on something, or free to be moved out of the body.</param>
    private void Ease3(Palm3 palm, bool holds, Palm3? other, float delta)
    {
        Vector3 shoulder = _body.PoseOf(palm.Arm).Origin, elbow = _body.PoseOf(palm.Elbow).Origin;
        var hand = _body.PoseOf(palm.Hand);
        var wrist = hand.Origin;
        var turned = hand.Basis.GetRotationQuaternion();
        if (!holds)
        {
            var middle = wrist + (wrist - elbow).Normalized() * 0.07f;
            var push = _trunk!.Out(middle, 0.045f);
            if (push == Vector3.Zero)
                push = _trunk.Out(wrist, 0.04f);
            palm.Pushed = _frozen ? push : palm.Pushed.Lerp(push, 1f - Mathf.Exp(-30f * delta));
            if (palm.Pushed.LengthSquared() > 1e-6f)
            {
                Vector3 reach = (wrist - shoulder).Normalized(), bent = elbow - shoulder - reach * (elbow - shoulder).Dot(reach);
                Grasp(palm.Arm, palm.Elbow, palm.Hand, wrist + palm.Pushed, bent.LengthSquared() > 1e-5f ? bent : new Vector3(palm.Side * 0.7f, -0.75f, 0.35f), 0f);
                (elbow, wrist) = (_body.PoseOf(palm.Elbow).Origin, _body.PoseOf(palm.Hand).Origin);
            }
        }
        var line = wrist - shoulder;
        if (line.LengthSquared() < 1e-4f)
            return;
        var axis = line.Normalized();
        Vector3 at = shoulder + axis * (elbow - shoulder).Dot(axis), arm = elbow - at;
        var chest = (_body.PoseOf(_straight[3]).Basis.GetRotationQuaternion() * _body.RestOf(_straight[3]).Basis.GetRotationQuaternion().Inverse()).Normalized().Inverse();
        Vector3 otherElbow = default, otherWrist = default;
        if (other != null)
            (otherElbow, otherWrist) = (_body.PoseOf(other.Elbow).Origin, _body.PoseOf(other.Hand).Origin);
        float upper = _trunk!.Upper, lower = _trunk.Lower;

        Vector3 fingers = turned * palm.Fingers, hinges = turned * palm.Hinge;

        // With a handle in it, the hand has to be turned for wherever the arm comes from.
        bool grips = palm.Share > 0f && palm.Held3;
        var straight = (_body.PoseOf(palm.Elbow).Basis.GetRotationQuaternion() * _body.RestLocal(palm.Hand)).Normalized();
        var wish = palm.Wish;

        float Hurts(float swings)
        {
            var e = at + new Quaternion(axis, swings) * arm;
            float sum = 0f;
            void Add(Vector3 p, float thick)
            {
                float deep = _trunk.Depth(p, thick * 0.9f);
                sum += deep * deep * 900f + deep * 6f;
            }
            Add(shoulder.Lerp(e, 0.65f), upper);
            Add(shoulder.Lerp(e, 0.85f), upper);
            Add(e, (upper + lower) / 2f);
            Add(e.Lerp(wrist, 0.3f), lower);
            Add(e.Lerp(wrist, 0.6f), lower);
            Add(e.Lerp(wrist, 0.85f), lower);
            // Not back behind the shoulder, and not up behind the head
            var goes = chest * (e - shoulder).Normalized();
            float behind = goes.Z - Mathf.Lerp(0.78f, 0.25f, Mathf.Clamp(goes.Y + 0.3f, 0f, 1f)), across = -goes.X * palm.Side - 0.45f;
            sum += Square(Mathf.Max(0f, behind)) * 12f + Square(Mathf.Max(0f, across)) * 20f;
            // The elbow hangs unless something lifts it.
            sum += 0.05f * (goes.Y + 1f);
            // What is left for the lower arm to roll
            var fore = (wrist - e).Normalized();
            if (grips)
            {
                palm.Rest = (new Quaternion(axis, swings) * straight).Normalized();
                var turn = Turned(palm, wish, fore, out var gives);
                var off = (turn * (new Quaternion(axis, swings) * straight).Inverse()).Normalized();
                float rolls = 2f * Mathf.Atan2(new Vector3(off.X, off.Y, off.Z).Dot(fore), off.W);
                sum += Square(Mathf.Max(0f, Mathf.Abs(Mathf.Wrap(rolls, -Mathf.Pi, Mathf.Pi)) - Rolls * 0.9f)) * 5f + Square(gives.AngleTo(Quaternion.Identity)) * 4f;
            }
            else
                // How far the lower arm would roll, and the wrist bend
                sum += Square(Mathf.Max(0f, Mathf.Abs(palm.Rolled - swings * axis.Dot(fore)) - Rolls * 0.75f)) * 1.6f + Square(Mathf.Max(0f, fingers.AngleTo(fore) - WristBends * 0.8f)) * 1.6f + Square(Mathf.Max(0f, Mathf.Abs(hinges.Dot(fore)) - WristAside)) * 2.5f;
            if (other != null)
                for (int i = 0; i < 3; i++)
                {
                    var p = e.Lerp(wrist, 0.15f + 0.25f * i);
                    Vector3 along = otherWrist - otherElbow;
                    float t = Mathf.Clamp((p - otherElbow).Dot(along) / Mathf.Max(1e-4f, along.LengthSquared()), 0f, holds ? 0.75f : 1f), near = lower * 1.8f - p.DistanceTo(otherElbow + along * t);
                    sum += Square(Mathf.Max(0f, near)) * 500f;
                }
            // Rather as it is than somewhere else that is no better
            return sum + 0.4f * swings * swings + 0.05f * Square(swings - palm.Swings);
        }

        // Whatever a clip does is fine as long as nothing is in the way.
        float best = 0f;
        bool matters = palm.Swings != 0f || holds || _fights != Does3.Nothing;
        if (!matters)
            matters = _trunk.Depth(elbow, lower * 0.9f) > 0.004f || _trunk.Depth(elbow.Lerp(wrist, 0.5f), lower * 0.9f) > 0.004f;
        if (matters)
        {
            float least = Hurts(0f);
            for (int i = 1; i <= 7; i++)
                foreach (float way in (ReadOnlySpan<float>)[-1f, 1f])
                    if (Hurts(way * i * 0.27f) is var sum && sum < least)
                        (least, best) = (sum, way * i * 0.27f);
            // And between those that were tried
            for (float step = 0.135f; step > 0.02f; step /= 2f)
                foreach (float way in (ReadOnlySpan<float>)[-step, step])
                    if (Hurts(best + way) is var sum && sum < least)
                        (least, best) = (sum, best + way);
        }
        palm.Swings = _frozen ? best : Mathf.MoveToward(palm.Swings, Mathf.Lerp(palm.Swings, best, 1f - Mathf.Exp(-22f * delta)), delta * 16f);
        if (Mathf.Abs(palm.Swings) < 0.002f && best == 0f)
            palm.Swings = 0f;
        if (grips)
        {
            _body.Turn(palm.Arm, new Quaternion(axis, palm.Swings));
            var at3 = _body.PoseOf(palm.Hand).Origin;
            palm.Rest = (new Quaternion(axis, palm.Swings) * straight).Normalized();
            var turn = Turned(palm, wish, (at3 - _body.PoseOf(palm.Elbow).Origin).Normalized(), out var gives);
            var on = wish.Basis.GetRotationQuaternion();
            var wants = (on.Inverse() * gives.Inverse() * turn).Normalized();
            palm.On = palm.Held && !_frozen ? Toward(palm.On, wants, 24f, 14f, delta) : wants;
            palm.Held = true;
            float share = Mathf.SmoothStep(0f, 1f, palm.Share);
            Roll(palm, (gives * on * palm.On).Normalized(), share);
            // What the arm cannot do, the weapon does.
            if (palm == _right)
                _grip.Transform = new Transform3D(new Basis(Quaternion.Identity.Slerp(gives, share)) * wish.Basis, wish.Origin.Lerp(_body.PoseOf(palm.Hand).Orthonormalized() * palm.Core, share));
            return;
        }
        if (palm.Swings == 0f && palm.Pushed.LengthSquared() <= 1e-6f)
            return;
        _body.Turn(palm.Arm, new Quaternion(axis, palm.Swings));
        var forearm = (_body.PoseOf(palm.Hand).Origin - _body.PoseOf(palm.Elbow).Origin).Normalized();
        _body.Turn(palm.Elbow, new Quaternion(forearm, -palm.Swings * axis.Dot(forearm) * 0.55f));
        _body.Aim(palm.Hand, turned, 1f);
        palm.Rests = palm.Rolled - palm.Swings * axis.Dot(forearm);
    }

    /// <summary>How a bone is turned against how it rests.</summary>
    private Quaternion Turned(int bone) => (_body.PoseOf(bone).Basis.GetRotationQuaternion() * _body.RestOf(bone).Basis.GetRotationQuaternion().Inverse()).Normalized();

    /// <summary>How far a hand gets to the other side before the chest has to turn along, in radians from straight ahead of the shoulder.</summary>
    private const float Across = 0.7f;
    private float _faces, _squares;

    /// <summary>No arm goes through the chest to the other side. When a hand has to be there, the chest turns until the shoulder can do it.</summary>
    private void FaceHands(in Hold3 hold, float delta)
    {
        var chest = Turned(_straight[3]).Inverse();
        float Over(Palm3 palm, Vector3 to, float share)
        {
            if (share <= 0f)
                return 0f;
            var way = chest * (to - _body.PoseOf(palm.Arm).Origin);
            float flat = new Vector2(way.X, way.Z).Length();
            // Behind the back it is the other way around.
            return Mathf.Max(0f, Mathf.Atan2(-way.X * palm.Side, -way.Z) - Across) * Mathf.SmoothStep(0.08f, 0.25f, flat) * share;
        }
        float wants = Mathf.Clamp(Over(_right, hold.Right, hold.Arm) - Over(_left, hold.Left, hold.LeftArm), -1.1f, 1.1f);
        _faces = _frozen ? wants : Mathf.Lerp(_faces, wants, 1f - Mathf.Exp(-30f * delta));
        if (Mathf.Abs(_faces) > 0.005f)
            for (int i = 0; i < 4; i++)
                _body.Turn(_straight[i], new Quaternion(Vector3.Up, _faces * 0.25f));
    }

    /// <summary>They keep their eyes on the other as far as a neck turns. It does half of it, and the head the rest.</summary>
    private void LookOut(float share)
    {
        if (_skull < 0)
            return;
        Quaternion chest = Turned(_straight[3]), ahead = new(Vector3.Right, -0.08f);
        var turn = Within((chest.Inverse() * Turned(_skull).Slerp(ahead, share)).Normalized(), HeadTurns);
        _body.Aim(_straight[4], (chest * Quaternion.Identity.Slerp(turn, 0.5f) * _body.RestOf(_straight[4]).Basis.GetRotationQuaternion()).Normalized(), share);
        _body.Aim(_skull, (chest * turn * _body.RestOf(_skull).Basis.GetRotationQuaternion()).Normalized(), share);
    }

    /// <summary>How far a wrist goes up or down, and to the side, on an arm that points somewhere.</summary>
    private static (float Up, float Aside) Bends(Palm3 palm, Quaternion turn, Vector3 along)
    {
        var from = turn.Inverse() * along;
        return (Mathf.Atan2(from.Dot(palm.Hinge.Cross(palm.Fingers)), from.Dot(palm.Fingers)), Mathf.Asin(Mathf.Clamp(from.Dot(palm.Hinge), -1f, 1f)));
    }

    /// <summary>The nearest way to turn a hand that its wrist can do.</summary>
    private static Quaternion InLine(Palm3 palm, Quaternion turn, Vector3 along)
    {
        var (up, aside) = Bends(palm, turn, along);
        float may = Mathf.Clamp(up, -WristBends, WristBends), side = Mathf.Clamp(aside, -WristAside, WristAside);
        if (may == up && side == aside)
            return turn;
        var from = turn.Inverse() * along;
        var to = (palm.Fingers * Mathf.Cos(may) + palm.Hinge.Cross(palm.Fingers) * Mathf.Sin(may)) * Mathf.Cos(side) + palm.Hinge * Mathf.Sin(side);
        return to.Dot(from) < -0.9999f ? turn : (turn * new Quaternion(to.Normalized(), from.Normalized())).Normalized();
    }

    /// <summary>
    /// Whatever else they do, no wrist bends and no lower arm rolls any further than it can, or faster. When one would have to go right around, the hand
    /// turns over instead. What is in it goes along.
    /// </summary>
    private void Bound(Palm3 palm, float delta)
    {
        if (palm.Grip < 0)
            return;
        var hand = _body.PoseOf(palm.Hand);
        var along = (hand.Origin - _body.PoseOf(palm.Elbow).Origin).Normalized();
        var turn = hand.Basis.GetRotationQuaternion();
        // The hand as it would be on an arm that has not rolled at all
        var arm = (new Quaternion(along, -palm.Rests * 0.55f) * _body.PoseOf(palm.Elbow).Basis.GetRotationQuaternion()).Normalized();
        float rolls = Mathf.Wrap(palm.Rests, -Mathf.Pi, Mathf.Pi);
        // Right behind there is no nearer side, so it stays where it is.
        if (Mathf.Abs(rolls) > 2.5f && palm.Keeps != 0f && Mathf.Sign(rolls) != Mathf.Sign(palm.Keeps))
            rolls = Mathf.Sign(palm.Keeps) * Mathf.Pi;
        float most = Mathf.Clamp(rolls, -Rolls, Rolls);
        var wants = (new Quaternion(along, most - palm.Rests) * turn).Normalized();
        wants = InLine(palm, wants, along);
        bool falls = _fights == Does3.Strikes && _along is > 1f and < 2.4f;
        var on = (arm.Inverse() * wants).Normalized();
        bool first = palm.Bound == default || _frozen;
        palm.Bound = first ? on : Toward(palm.Bound, on, 60f, falls ? 30f : 15f, delta);
        palm.Keeps = first ? most : Mathf.MoveToward(palm.Keeps, most, (falls ? 30f : 15f) * delta);
        // Half way from one to the other it has to be in line as well.
        var shown = InLine(palm, (arm * palm.Bound).Normalized(), along);
        var by = (shown * turn.Inverse()).Normalized();
        _body.Turn(palm.Elbow, new Quaternion(along, (palm.Keeps - palm.Rests) * 0.55f));
        palm.Rests = palm.Keeps;
        // When it lets go, it goes on from here.
        if (palm.Share >= 1f)
            palm.OnArm = palm.Bound;
        _body.Aim(palm.Hand, shown, 1f);
        if (palm != _right || palm.Share <= 0f)
            return;
        // Around where the hand holds it
        var at = hand.Origin + by * (_grip.Position - hand.Origin);
        _grip.Transform = new Transform3D(new Basis(by) * _grip.Basis, at);
    }

    private static float Square(float x) => x * x;

    /// <summary>Holds a turn back to what a joint can do.</summary>
    private static Quaternion Within(Quaternion turn, float most)
    {
        float far = turn.Normalized().AngleTo(Quaternion.Identity);
        return far <= most ? turn : Quaternion.Identity.Slerp(turn.Normalized(), most / far);
    }

    /// <summary>How deep in the body arms, hands and blade are, how far joints go in radians, how deep the legs are in each other, and where the hands are.</summary>
    public readonly record struct Strained(float Arm, float Hand, float Blade, float Elbow, float Roll, float Wrist, float Aside, float Knee, float Head, float Legs, float Off, Transform3D Right, Transform3D Left, string Where);

    /// <summary>For tests: how it is right now.</summary>
    public Strained Strain()
    {
        if (!Bulk())
            return default;
        float arm = 0f, hand = 0f, blade = 0f, bends = Mathf.Pi, roll = 0f, wrists = 0f, aside = 0f, knees = Mathf.Pi;
        string where = "";
        void Deeper(Palm3 palm, string part, float t, float deep)
        {
            if (deep > arm)
                (arm, where) = (deep, $"{(palm.Side > 0f ? "right" : "left")} {part} {t}");
        }
        foreach (var palm in new[] { _right, _left })
        {
            Vector3 s = _body.PoseOf(palm.Arm).Origin, e = _body.PoseOf(palm.Elbow).Origin, w = _body.PoseOf(palm.Hand).Origin;
            foreach (float t in new[] { 0.7f, 0.85f, 1f })
                Deeper(palm, "upper", t, _trunk!.Depth(s.Lerp(e, t), _trunk.Upper * 0.6f));
            foreach (float t in new[] { 0.25f, 0.5f, 0.75f, 0.95f })
                Deeper(palm, "lower", t, _trunk!.Depth(e.Lerp(w, t), _trunk.Lower * 0.6f));
            hand = Mathf.Max(hand, _trunk!.Depth(_body.PoseOf(palm.Knuckles).Origin, 0.02f));
            bends = Mathf.Min(bends, (s - e).AngleTo(w - e));
            roll = Mathf.Max(roll, Mathf.Abs(palm.Rests));
            var bent = Bends(palm, _body.PoseOf(palm.Hand).Basis.GetRotationQuaternion(), (w - e).Normalized());
            (wrists, aside) = (Mathf.Max(wrists, Mathf.Abs(bent.Up)), Mathf.Max(aside, Mathf.Abs(bent.Aside)));
        }
        if (_weapon)
            for (float at = -0.1f; at < _bladeLength; at += 0.08f)
                blade = Mathf.Max(blade, _trunk!.Depth(_grip.Transform * new Vector3(0f, 0f, -at), 0f));
        Vector3 At(string bone) => _body.PoseOf(_body.Bone("mixamorig_" + bone)).Origin;
        Vector3[] right = [At("RightUpLeg"), At("RightLeg"), At("RightFoot")], left = [At("LeftUpLeg"), At("LeftLeg"), At("LeftFoot")];
        foreach (var leg in new[] { right, left })
            knees = Mathf.Min(knees, (leg[0] - leg[1]).AngleTo(leg[2] - leg[1]));
        // Shins and feet are about 11 cm thick.
        float legs = 0f;
        for (float a = 0.2f; a <= 1f; a += 0.2f)
            for (float b = 0.2f; b <= 1f; b += 0.2f)
                legs = Mathf.Max(legs, 0.11f - right[1].Lerp(right[2], a).DistanceTo(left[1].Lerp(left[2], b)));
        int head = _body.Bone("mixamorig_Head"), chest = _straight[3];
        Quaternion Off(int bone) => _body.PoseOf(bone).Basis.GetRotationQuaternion() * _body.RestOf(bone).Basis.GetRotationQuaternion().Inverse();
        return new(arm, hand, blade, bends, roll, wrists, aside, knees, Off(head).AngleTo(Off(chest)), legs, _right.Held3 && _weapon && _fights is Does3.Strikes or Does3.Guards ? _grip.Basis.Z.AngleTo(_right.Wish.Basis.Z) : 0f, _body.PoseOf(_right.Hand), _body.PoseOf(_left.Hand), where);
    }
}
