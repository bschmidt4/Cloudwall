using System;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.Scenery;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// Hands that hold things. The handle says how the hand has to be turned. The wrist gives as far as a wrist can, the lower arm rolls along with it, and the
/// arm brings the palm to where the handle is. Fingers and thumb close around it.
/// </summary>
public partial class CharacterView
{
    private sealed class Palm3
    {
        public int Arm, Elbow, Hand, Tip, Grip, Knuckles, Middle, Thumb, ThumbEnd;
        /// <summary>1 for the right one.</summary>
        public float Side;
        /// <summary>How the hand would be turned if nothing asked anything else of it.</summary>
        public Quaternion Rest = Quaternion.Identity;
        /// <summary>Where the fingers begin, as seen from the hand.</summary>
        public Vector3 Fingers;
        /// <summary>What the wrist bends around when it goes up and down: across the hand, to where the thumb is.</summary>
        public Vector3 Hinge;
        /// <summary>The handle as it should be, and where the middle of it is, as seen from the hand.</summary>
        public Transform3D Wish;
        public Vector3 Core;
        /// <summary>The handle, as seen from the hand.</summary>
        public Transform3D Holds;
        /// <summary>How far it is closed, how much it holds on, and how far the lower arm has rolled.</summary>
        public float Closed = 0.2f, Share, Rolled, Wide;
        /// <summary>How the hand is turned on the handle, and on the lower arm if there is none, and what the wrist could not do.</summary>
        public Quaternion On = Quaternion.Identity, OnArm = Quaternion.Identity, Gives = Quaternion.Identity;
        public bool Held;
        /// <summary>Whether there is a handle to hold right now.</summary>
        public bool Held3;
        /// <summary>How far the elbow went around the arm, how far the lower arm is rolled then, and what the hand was moved by.</summary>
        public float Swings, Rests;
        public Vector3 Pushed;
        /// <summary>How the hand is on an arm that is not rolled, as it was shown last, and how far the arm was rolled then.</summary>
        public Quaternion Bound;
        public float Keeps;
        /// <summary>How far the parts of the arm are rolled against what the clip does.</summary>
        public float UpperRolls, LowerRolls;
        public bool Rolling;
    }

    private Palm3 _right = null!, _left = null!;
    /// <summary>How far behind the right hand the left one is on the same handle, if it is.</summary>
    private float? _second;
    private float _seconds2;
    /// <summary>Half of how thick the handle is.</summary>
    private float _thick = 0.018f;
    /// <summary>Whether elbows look for the best place they can be.</summary>
    private bool _eases3;
    /// <summary>Where the string of a bow is, from the hand that holds it.</summary>
    private Vector3 _string;

    private Palm3 PalmOf(string side)
    {
        int Of(string bone) => _body.Bone("mixamorig_" + side + bone);
        var palm = new Palm3
        {
            Arm = Of("Arm"), Elbow = Of("ForeArm"), Hand = Of("Hand"), Tip = Of("HandMiddle4"), Grip = Of("HandGrip"), Knuckles = Of("HandFingers1"), Middle = Of("HandFingers2"), Thumb = Of("HandThumb1"), ThumbEnd = Of("HandThumb2"), Side = side == "Right" ? 1f : -1f,
        };
        if (palm.Grip >= 0)
        {
            Transform3D hand = _body.RestOf(palm.Hand).Orthonormalized(), grip = _body.RestOf(palm.Grip).Orthonormalized();
            palm.Holds = hand.AffineInverse() * grip;
            palm.Fingers = (hand.AffineInverse() * _body.RestOf(palm.Knuckles).Origin).Normalized();
            palm.Hinge = -palm.Holds.Basis.Z;
            palm.Hinge = (palm.Hinge - palm.Fingers * palm.Hinge.Dot(palm.Fingers)).Normalized();
        }
        return palm;
    }

    /// <summary>Comes after everything that moves arms or what they hold.</summary>
    private void HoldOn(float delta)
    {
        bool tool = _tool != null && _held != null && _grip.Visible && !_down && _load == null && _glider == null && !_hoists && !Deft;
        bool bulk = _down || Sits || _beast != null || Far3 ? false : Bulk();
        if (tool && _grasps && bulk)
            _grip.Position += Clears(_grip.Transform, delta);
        float fists = _fists && _weaves > 0f ? _stance.Arm : 0f;
        // Climbers and rowers have their hands on something else.
        bulk &= !(_handles > 0f || _glider != null || (_flags & Shared.Sim.MoveFlags.Climbing) != 0 || _rides != null || _load != null);
        if (_glider != null && !_down)
        {
            _eases3 = false;
            _second = null;
            var into = _body.GlobalTransform.AffineInverse();
            float thick = _thick;
            _thick = GliderModel.Bar;
            Close(_right, (into * _glider.Grip(1f)).Orthonormalized(), 1f, delta);
            Close(_left, (into * _glider.Grip(-1f)).Orthonormalized(), 1f, delta, true);
            _thick = thick;
            (_right.Bound, _left.Bound) = (default, default);
            return;
        }
        bool strings = _bow && !_large && _raised > 0f && tool;
        _eases3 = bulk;
        if (bulk)
            Knees();
        Close(_right, tool && _grasps ? _grip.Transform : null, tool ? _grasps ? 1f : 0.55f : fists, delta);
        if (bulk)
        {
            Ease3(_right, _right.Share > 0f || strings, null, delta);
            Bound(_right, delta);
        }
        // It lets go little by little.
        _seconds2 = _second ?? _seconds2;
        bool second = _second != null || _left.Share > 0f && tool && _grasps && _seconds2 != 0f;
        Close(_left, second ? _grip.Transform.TranslatedLocal(new Vector3(0f, 0f, Within(_left, _seconds2))) : null, _second != null ? 1f : _shield != null && _strap.Visible ? 0.9f : _bow && !_large ? 0.75f * _raised : fists, delta, _second != null);
        _second = null;
        // The other hand has the string of a bow.
        if (strings)
        {
            var at = _grip.Transform * (_string + new Vector3(0f, 0.02f, 0f));
            Grasp(_leftArm, _leftElbow, _leftHand, _body.PoseOf(_leftHand).Origin.Lerp(at, Mathf.SmoothStep(0f, 1f, _raised)), new Vector3(-0.6f, -0.5f, 0.6f), 0.09f * _raised);
            _body.Point(_leftHand, _left.Knuckles, _grip.Transform * _string - _body.PoseOf(_leftHand).Origin, _raised);
        }
        if (!bulk)
        {
            (_right.Bound, _left.Bound) = (default, default);
            return;
        }
        Ease3(_left, _left.Share > 0.5f || strings, _right, delta);
        Bound(_left, delta);
    }

    /// <summary>How far along the handle an arm can hold on, at most as far as it should. On a long shaft the hand slides nearer to the other one.</summary>
    private float Within(Palm3 palm, float far)
    {
        Vector3 shoulder = _body.PoseOf(palm.Arm).Origin, elbow = _body.PoseOf(palm.Elbow).Origin, from = _grip.Position - shoulder, way = _grip.Basis.Z.Normalized() * Mathf.Sign(far);
        float reach = shoulder.DistanceTo(elbow) + elbow.DistanceTo(_body.PoseOf(palm.Hand).Origin) + 0.04f, middle = -from.Dot(way), under = middle * middle - from.LengthSquared() + reach * reach;
        float most = Mathf.Abs(far);
        return Mathf.Sign(far) * Mathf.Clamp(middle + Mathf.Sqrt(Mathf.Max(0f, under)), Mathf.Min(most, 0.13f), most);
    }

    /// <param name="stays">False while it lets go.</param>
    private void Close(Palm3 palm, Transform3D? handle, float closed, float delta, bool stays = true)
    {
        if (palm.Grip < 0)
            return;
        palm.Share = Mathf.MoveToward(palm.Share, handle != null && stays ? 1f : 0f, _frozen ? 1f : delta * 7f);
        if (palm.Share < 1f || handle == null)
            Free(palm, delta);
        palm.Held3 = handle != null && palm.Share > 0f;
        if (handle is { } held && palm.Share > 0f)
            Wrap(palm, held, Mathf.SmoothStep(0f, 1f, palm.Share), delta);
        else
            palm.Held = false;
        // Relaxed, they are never quite flat.
        palm.Closed = _frozen ? Mathf.Max(0.16f, closed) : Mathf.Lerp(palm.Closed, Mathf.Max(0.16f, closed), 1f - Mathf.Exp(-14f * delta));
        float c = palm.Closed;
        void Curl(int bone, float by) => _body.Mix(bone, _body.RestLocal(bone) * new Quaternion(Vector3.Right, by), 1f);
        // Around something thick they open at the knuckles first.
        float wide = handle != null ? Mathf.Clamp((_thick - 0.018f) / 0.02f, 0f, 1f) : 0f;
        palm.Wide = Mathf.Lerp(palm.Wide, wide, _frozen ? 1f : 1f - Mathf.Exp(-14f * delta));
        Curl(palm.Knuckles, (1.2f - 0.5f * palm.Wide) * c);
        Curl(palm.Middle, (1.7f - 0.2f * palm.Wide) * c);
        // The thumb comes last and lies over them.
        Curl(palm.Thumb, (0.75f - 0.4f * palm.Wide) * c * c);
        Curl(palm.ThumbEnd, 0.95f * c * c);
    }

    /// <summary>Turns a hand around a handle, and moves the arm so that the handle stays where it is.</summary>
    /// <param name="handle">It points along -Z, and X is the flat of it.</param>
    private void Wrap(Palm3 palm, in Transform3D handle, float share, float delta)
    {
        Vector3 shoulder = _body.PoseOf(palm.Arm).Origin, elbow = _body.PoseOf(palm.Elbow).Origin, wrist = _body.PoseOf(palm.Hand).Origin;
        // The way the elbow is bent already
        Vector3 reach = (wrist - shoulder).Normalized(), bent = elbow - shoulder - reach * (elbow - shoulder).Dot(reach);
        if (bent.LengthSquared() < 1e-5f)
            bent = Pole(palm, reach);
        // A thick handle is further out of the palm.
        var middle = palm.Holds.Origin - palm.Holds.Basis.X * (palm.Side * Mathf.Clamp((_thick - 0.018f) * 0.4f, -0.004f, 0.01f));
        palm.Rest = (_body.PoseOf(palm.Elbow).Basis.GetRotationQuaternion() * _body.RestLocal(palm.Hand)).Normalized();
        var turn = Turned(palm, handle, (wrist - elbow).Normalized(), out var gives);
        // Where the arm ends up changes how the hand has to be turned, so more than once.
        for (int i = 0; i < 4; i++)
        {
            Grasp(palm.Arm, palm.Elbow, palm.Hand, wrist.Lerp(handle.Origin - turn * middle, share), bent, 0f);
            palm.Rest = (_body.PoseOf(palm.Elbow).Basis.GetRotationQuaternion() * _body.RestLocal(palm.Hand)).Normalized();
            if (i < 3)
                turn = Turned(palm, handle, (_body.PoseOf(palm.Hand).Origin - _body.PoseOf(palm.Elbow).Origin).Normalized(), out gives);
        }
        (palm.Wish, palm.Core) = (handle, middle);
        // The elbow is still to find its place, and the hand after that.
        if (_eases3)
        {
            Grasp(palm.Arm, palm.Elbow, palm.Hand, wrist.Lerp(handle.Origin - turn * middle, share), bent, 0f);
            return;
        }
        // Neither the hand on the handle nor the wrist goes from one way to the other in no time.
        var grips = handle.Basis.GetRotationQuaternion();
        var wants = (grips.Inverse() * gives.Inverse() * turn).Normalized();
        if (!palm.Held || _frozen)
            (palm.On, palm.Gives, palm.Held) = (wants, gives, true);
        palm.On = Toward(palm.On, wants, 16f, 9f, delta);
        palm.Gives = Toward(palm.Gives, gives, 20f, 12f, delta);
        (turn, gives) = ((palm.Gives * grips * palm.On).Normalized(), palm.Gives);
        Grasp(palm.Arm, palm.Elbow, palm.Hand, wrist.Lerp(handle.Origin - turn * middle, share), bent, 0f);
        Roll(palm, turn, share);
        // What the arm cannot do, the weapon does: it goes where the hand is, and turns with a wrist that is bent as far as it goes.
        if (palm == _right)
        {
            var held = _body.PoseOf(palm.Hand).Orthonormalized();
            _grip.Transform = new Transform3D(new Basis(Quaternion.Identity.Slerp(gives, share)) * handle.Basis, handle.Origin.Lerp(held * middle, share));
        }
    }

    /// <summary>Turns one way of standing towards another, faster the further it is, but never faster than that.</summary>
    /// <param name="most">In radians in a second.</param>
    private static Quaternion Toward(Quaternion from, Quaternion to, float sharp, float most, float delta)
    {
        float far = from.AngleTo(to);
        return far < 1e-4f ? to : from.Slerp(to, Mathf.Min(1f, Mathf.Min(far * (1f - Mathf.Exp(-sharp * delta)), most * delta) / far)).Normalized();
    }

    /// <summary>A hand with nothing in it goes along with the arm. In a fight they know where their palm looks: to the other hand, and down at the end of a punch.</summary>
    private void Free(Palm3 palm, float delta)
    {
        float share = _stance.Arm > 0f && _weaves > 0f ? _weaves : palm.Side < 0f ? _stance.LeftArm : 0f;
        Vector3 elbow = _body.PoseOf(palm.Elbow).Origin, wrist = _body.PoseOf(palm.Hand).Origin, along = (wrist - elbow).Normalized();
        if (share <= 0.01f)
        {
            palm.Rolled = Mathf.MoveToward(palm.Rolled, 0f, delta * 8f);
            palm.OnArm = (_body.PoseOf(palm.Elbow).Basis.GetRotationQuaternion().Inverse() * _body.PoseOf(palm.Hand).Basis.GetRotationQuaternion()).Normalized();
            return;
        }
        float reaches = _fights == Does3.Strikes ? Mathf.SmoothStep(0.35f, 0.65f, _body.PoseOf(palm.Arm).Origin.DistanceTo(wrist)) : 0f;
        // As seen from the arm, so there is no way for it to point where that means nothing.
        var arm = _body.PoseOf(palm.Elbow).Basis.GetRotationQuaternion();
        var turn = (new Quaternion(along, -palm.Side * 1.25f * reaches) * arm * _body.RestLocal(palm.Hand)).Normalized();
        palm.OnArm = _frozen ? (arm.Inverse() * turn).Normalized() : Toward(palm.OnArm, (arm.Inverse() * turn).Normalized(), 16f, 14f, delta);
        Roll(palm, (arm * palm.OnArm).Normalized(), share);
    }

    /// <summary>
    /// Where the elbow points when the hand is somewhere. Behind them with a hanging arm, down when they reach ahead, and out to the side above the head.
    /// It changes little by little all the way: the only place where it means nothing is behind their own head.
    /// </summary>
    private static Vector3 Pole(Palm3 palm, Vector3 reach) => new Quaternion(new Vector3(palm.Side * 0.3f, -0.85f, -0.45f).Normalized(), reach.Normalized()) * new Vector3(palm.Side * 0.45f, -0.35f, 0.9f);

    /// <summary>Brings a hand to a place, or some of the way there.</summary>
    private void Bring(Palm3 palm, Vector3 to, float share)
    {
        var shoulder = _body.PoseOf(palm.Arm).Origin;
        to = _body.PoseOf(palm.Hand).Origin.Lerp(to, share);
        // On the way from one side to the other a hand goes around the shoulder, not through it.
        if (shoulder.DistanceTo(to) is var near && near < 0.3f)
            to += new Vector3(palm.Side * 0.3f, -0.2f, -1f).Normalized() * ((0.3f - near) * share);
        var bent = Pole(palm, to - shoulder);
        Grasp(palm.Arm, palm.Elbow, palm.Hand, to, bent, 0f);
        Elbow(palm, bent, share);
    }

    /// <summary>
    /// Which way around the arm is, by where the elbow points. The shortest way to turn a bone says nothing about that, and jumps when it goes right across.
    /// </summary>
    private void Elbow(Palm3 palm, Vector3 bent, float share)
    {
        if (palm.Grip < 0)
            return;
        // At rest an arm hangs down, and the elbow points back.
        static Basis Of(Vector3 along, Vector3 bent)
        {
            var y = along.Normalized();
            var z = (bent - y * bent.Dot(y)).Normalized();
            return new Basis(y.Cross(z), y, z);
        }
        // Below the elbow it is what is left of that when the arm bends there.
        Vector3 upper = (_body.PoseOf(palm.Elbow).Origin - _body.PoseOf(palm.Arm).Origin).Normalized(), lower = (_body.PoseOf(palm.Hand).Origin - _body.PoseOf(palm.Elbow).Origin).Normalized();
        var reach = (_body.PoseOf(palm.Hand).Origin - _body.PoseOf(palm.Arm).Origin).Normalized();
        bent = new Quaternion(reach, upper) * (bent - reach * bent.Dot(reach)).Normalized();
        var below = upper.Dot(lower) > -0.999f ? new Quaternion(upper, lower) * bent : bent;
        foreach (var (bone, next) in new[] { (palm.Arm, palm.Elbow), (palm.Elbow, palm.Hand) })
        {
            Vector3 along = _body.PoseOf(next).Origin - _body.PoseOf(bone).Origin, rested = _body.RestOf(next).Origin - _body.RestOf(bone).Origin;
            var turn = (Of(along, bone == palm.Arm ? bent : below) * Of(rested, Vector3.Back).Inverse()).GetRotationQuaternion() * _body.RestOf(bone).Basis.GetRotationQuaternion();
            // What hangs on it stays where it was.
            var end = _body.PoseOf(palm.Hand).Origin;
            // Both point the same way, so all that is left between them is a roll. Part of it is no jump, even when it goes right around.
            var off = (turn * _body.PoseOf(bone).Basis.GetRotationQuaternion().Inverse()).Normalized();
            ref float rolls = ref bone == palm.Arm ? ref palm.UpperRolls : ref palm.LowerRolls;
            float wants = 2f * Mathf.Atan2(new Vector3(off.X, off.Y, off.Z).Dot(along.Normalized()), off.W);
            rolls = palm.Rolling ? rolls + Mathf.AngleDifference(rolls, wants) : Mathf.AngleDifference(0f, wants);
            if (Mathf.Abs(rolls) > 4f)
                rolls -= Mathf.Tau * Mathf.Sign(rolls);
            _body.Turn(bone, new Quaternion(along.Normalized(), rolls * share));
            _body.Point(bone, next, along);
            if (next == palm.Elbow)
                _body.Point(palm.Elbow, palm.Hand, end - _body.PoseOf(palm.Elbow).Origin);
        }
        palm.Rolling = true;
    }

    /// <summary>Turns a hand. It rolls because the lower arm does.</summary>
    private void Roll(Palm3 palm, Quaternion turn, float share)
    {
        var along = (_body.PoseOf(palm.Hand).Origin - _body.PoseOf(palm.Elbow).Origin).Normalized();
        var straight = (_body.PoseOf(palm.Elbow).Basis.GetRotationQuaternion() * _body.RestLocal(palm.Hand)).Normalized();
        var off = (turn * straight.Inverse()).Normalized();
        float rolls = 2f * Mathf.Atan2(new Vector3(off.X, off.Y, off.Z).Dot(along), off.W);
        // Not the other way around all of a sudden
        rolls = palm.Rolled + Mathf.AngleDifference(palm.Rolled, rolls);
        if (Mathf.Abs(rolls) > 3.6f)
            rolls -= Mathf.Tau * Mathf.Sign(rolls);
        palm.Rolled = palm.Rests = rolls;
        _body.Turn(palm.Elbow, new Quaternion(along, rolls * 0.55f * share));
        _body.Aim(palm.Hand, turn, share);
    }

    /// <summary>How a hand is turned when it holds a handle, with an arm that comes from some direction.</summary>
    private Quaternion Turned(Palm3 palm, in Transform3D handle, Vector3 arm, out Quaternion gives)
    {
        Vector3 blade = -handle.Basis.Z.Normalized(), looks = -handle.Basis.X.Normalized() * palm.Side;
        Vector3 fingers = looks.Cross(blade) * palm.Side;
        // A handle can turn a little in the palm, and does so for the wrist.
        var across = arm - blade * arm.Dot(blade);
        if (_longShaft)
        {
            // A shaft is the same all around. Where the arm goes along with it, the palm looks to where it would anyway.
            var rests = palm.Rest * palm.Hinge.Cross(palm.Fingers) * palm.Side;
            var aside = (rests - blade * rests.Dot(blade)).Cross(blade) * palm.Side;
            fingers = (across + aside * (0.4f * (1f - Mathf.SmoothStep(0.1f, 0.5f, across.Length())) + 0.001f)).Normalized();
            looks = blade.Cross(fingers) * palm.Side;
            across = fingers;
        }
        float roll = Mathf.Atan2(fingers.Cross(across).Dot(blade), fingers.Dot(across)) * Mathf.SmoothStep(0.1f, 0.6f, across.Length()), most = _longShaft ? 2.4f : palm.Side > 0f ? 1.5f : 2f;
        var around = new Quaternion(blade, Mathf.Clamp(roll, -most, most));
        (fingers, looks) = (around * fingers, around * looks);
        // It lies across the palm at an angle when it points on past the arm.
        float leans = Mathf.Clamp(Mathf.Atan2(arm.Dot(blade), Mathf.Max(0.05f, arm.Dot(fingers))), -0.5f, 1.3f);
        Vector3 goes = fingers * Mathf.Cos(leans) + blade * Mathf.Sin(leans), thumb = blade * Mathf.Cos(leans) - fingers * Mathf.Sin(leans);
        var flat = -looks * palm.Side;
        var turn = (new Basis(flat, (-thumb).Cross(flat), -thumb).GetRotationQuaternion() * palm.Holds.Basis.GetRotationQuaternion().Inverse()).Normalized();
        // Further than this, no wrist bends, and the weapon turns with it.
        var may = InLine(palm, turn, arm);
        Bent = goes.AngleTo(arm);
        Worst = Mathf.Max(Worst, Bent);
        gives = (may * turn.Inverse()).Normalized();
        return may;
    }

    private static readonly System.Collections.Generic.Dictionary<Mesh, (Vector2 Middle, float Thick)> Handles3 = [];

    /// <summary>Where the middle of a handle is and how thick it is, where the hand goes around it.</summary>
    private static (Vector2 Middle, float Thick) HandleOf(Mesh mesh, Transform3D stands, bool bow)
    {
        if (Handles3.TryGetValue(mesh, out var known))
            return known;
        var low = Vector2.One * 9f;
        var high = -low;
        var faces = mesh.GetFaces();
        // The wood of a bow is what is furthest from the archer. Behind it are the string and the arrow.
        float upTo = float.MaxValue;
        if (bow)
            for (int i = 0; i < faces.Length; i++)
                if (stands * faces[i] is var p && Mathf.Abs(p.Z) < 0.12f)
                    upTo = Mathf.Min(upTo, p.Y + 0.06f);
        foreach (float z in bow ? new[] { -0.05f, 0.05f } : [-0.035f, 0f, 0.035f])
            for (int i = 0; i < faces.Length; i++)
            {
                // Every edge that crosses there
                Vector3 a = stands * faces[i], b = stands * faces[i % 3 == 2 ? i - 2 : i + 1];
                if (a.Z < z == b.Z < z)
                    continue;
                var at = a.Lerp(b, (z - a.Z) / (b.Z - a.Z));
                if (at.Y > upTo)
                    continue;
                (low, high) = (low.Min(new Vector2(at.X, at.Y)), high.Max(new Vector2(at.X, at.Y)));
            }
        var size = high - low;
        // Whatever is larger than a hand is no handle.
        return Handles3[mesh] = size.X > 0f && size.X < 0.12f && size.Y < 0.12f ? ((low + high) / 2f, (size.X + size.Y) / 4f) : (Vector2.Zero, 0.018f);
    }

    /// <summary>Puts the middle of a handle into the palm.</summary>
    private void Fit(Node3D tool)
    {
        _thick = 0.018f;
        MeshInstance3D? First(Node node, ref Transform3D stands)
        {
            if (node is Node3D at)
                stands *= at.Transform;
            if (node is MeshInstance3D { Mesh: not null } found)
                return found;
            foreach (var child in node.GetChildren())
            {
                var on = stands;
                if (First(child, ref on) is { } inside)
                {
                    stands = on;
                    return inside;
                }
            }
            return null;
        }
        var stands = Transform3D.Identity;
        if (First(tool, ref stands) is not { } mesh)
            return;
        var (middle, thick) = HandleOf(mesh.Mesh, stands, _bow);
        // Nobody could close a hand around some of them.
        float slim = Mathf.Clamp(0.028f / thick, 0.68f, 1f);
        _thick = thick * slim;
        tool.Scale = new Vector3(slim, slim, 1f);
        tool.Position -= new Vector3(middle.X * slim, middle.Y * slim, 0f);
        _string = tool.Position + new Vector3(0f, 0.16f * slim, 0f);
    }

    /// <summary>Where the handle is that they hold.</summary>
    public Vector3 HandleAt => _held != null ? _grip.GlobalPosition : _body.ToGlobal(_body.PoseOf(_rightHand).Origin);

    /// <summary>For tests: how far a wrist would have had to bend, in the end and at most.</summary>
    public float Bent, Worst;
}
