using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// How people stand around. Nine tenths of the time they are still: they breathe, put their weight on the other leg now and then, and their head
/// follows whoever is around, with a little of the shoulders. Only the rest of the time they fidget, as the clip has it.
/// </summary>
public partial class CharacterView
{
    /// <summary>How much of the time they fidget.</summary>
    private const float Fidgets = 0.1f;
    /// <summary>From how far away they look at someone.</summary>
    private const float Notices = 11f;
    /// <summary>How far their head and all above the hips turn at most, to the side and up or down.</summary>
    private const float MostAside = 1.25f, MostUp = 0.5f;

    /// <summary>All that someone could look at, and how high its eyes are.</summary>
    private static readonly Dictionary<Node3D, float> Around = [];

    /// <summary>Lets everyone look at it from now on, until it is gone.</summary>
    public static void Notice(Node3D who, float eyes)
    {
        who.TreeEntered += () => Around[who] = eyes;
        who.TreeExiting += () => Around.Remove(who);
        if (who.IsInsideTree())
            Around[who] = eyes;
    }

    /// <summary>How each bone is turned while they stand on the left or the right leg.</summary>
    private readonly record struct Standing(int[] Bones, Quaternion[] Left, Quaternion[] Right);
    /// <summary>For each skeleton, as it is always the same.</summary>
    private static readonly Dictionary<string, Standing> Stands = [];

    /// <summary>1 while they stand still, and 0 while the clip moves them.</summary>
    private float _calm;
    /// <summary>For how long they go on being still, or fidgeting.</summary>
    private float _still = -1f, _fidgets;
    /// <summary>On which leg they stand: -1 is left and 1 right.</summary>
    private float _weight, _weights, _weightTo, _untilWeight;
    private float _breath = GD.Randf() * Mathf.Tau;
    private Node3D? _sees;
    private float _untilLook, _aside, _asides, _up, _ups, _minds;

    /// <summary>Whether they only stand there, so that nothing else needs their legs and back.</summary>
    private bool Lingers => _stands && !_down && !Sits && !Still && _rides == null && _body.Clip == "idle" && _rolls <= 0f && _swing <= 0f && _fights == Does3.Nothing && (Does is Stance.Free or Stance.Shows || Speaks)
        && (_flags & (MoveFlags.Winding | MoveFlags.Guarding | MoveFlags.Staggered | MoveFlags.AttackHeld | MoveFlags.Swimming | MoveFlags.Climbing | MoveFlags.Gliding | MoveFlags.Surfing | MoveFlags.Dodging | MoveFlags.Crouching)) == 0;

    /// <summary>Stands still on top of the clip. Comes right after it, so that whatever else turns bones goes on from there.</summary>
    private void Linger(float delta)
    {
        bool lingers = Lingers;
        if (_still < 0f && _fidgets <= 0f)
            // Whoever comes into view may be in the middle of it.
            _still = Quiet() * GD.Randf();
        if (lingers && _still > 0f && (_still -= delta) <= 0f)
        {
            _fidgets = ClipTime;
            _body.Restart("idle", 1f);
        }
        else if (_fidgets > 0f && (!lingers || (_fidgets -= delta) <= 0f))
            (_fidgets, _still) = (0f, Quiet());
        // Whoever starts to walk or fight does so at once.
        _calm = Mathf.MoveToward(_calm, lingers && _fidgets <= 0f ? 1f : 0f, delta * (lingers ? _posed ? 1.3f : 100f : 6f));
        if (_calm > 0f)
            Rest(delta, Mathf.SmoothStep(0f, 1f, _calm));
        Gaze(delta, lingers && Handles is (null, null));
    }

    private float ClipTime => Mathf.Clamp(_body.LengthOf("idle"), 4f, 9f);
    private float Quiet() => ClipTime * (1f / Fidgets - 1f) * (0.6f + 0.8f * GD.Randf());

    private void Rest(float delta, float share)
    {
        if (!Stands.TryGetValue(_figure, out var stands))
            Stands[_figure] = stands = Relaxed();
        if ((_untilWeight -= delta) <= 0f)
        {
            _untilWeight = 6f + 12f * GD.Randf();
            // Mostly on the other leg, and sometimes on both
            _weightTo = GD.Randf() < 0.25f ? 0f : (_weightTo > 0f ? -1f : 1f) * (0.55f + 0.45f * GD.Randf());
        }
        Follow(ref _weight, ref _weights, _weightTo, 1.7f, delta);
        for (int i = 0; i < stands.Bones.Length; i++)
            _body.Mix(stands.Bones[i], stands.Left[i].Slerp(stands.Right[i], 0.5f + 0.5f * _weight), share);
        _body.Settle(_waist, share);
        _breath += delta * 1.45f;
        // In takes less long than out.
        float air = Mathf.Sin(_breath + 0.35f * Mathf.Sin(_breath));
        _body.Turn(_chest, new Quaternion(Vector3.Right, 0.02f * air * share));
        _body.Turn(_skull, new Quaternion(Vector3.Right, -0.016f * air * share));
        _body.Turn(_leftArm, new Quaternion(Vector3.Forward, 0.016f * (1f + air) * share));
        _body.Turn(_rightArm, new Quaternion(Vector3.Forward, -0.016f * (1f + air) * share));
    }

    /// <summary>How far the hips go to the side with the weight on one leg, in meters.</summary>
    private const float Leans = 0.035f;
    /// <summary>What that moves the body by, as its feet stay where they are.</summary>
    private Vector3 Leaning => _calm <= 0f ? default : new Vector3(Leans * _weight, -0.004f, 0f) * Mathf.SmoothStep(0f, 1f, _calm) * _size;

    /// <summary>Works out how someone stands on either leg, from how the skeleton rests.</summary>
    private Standing Relaxed()
    {
        int[] bones = [.. _straight, _body.Bone("mixamorig_LeftShoulder"), _body.Bone("mixamorig_RightShoulder"), _leftArm, _leftElbow, _leftHand, _rightArm, _rightElbow, _rightHand];
        var were = bones.Select(_body.Local).ToArray();
        Quaternion[] On(float side)
        {
            foreach (int bone in bones)
                _body.Straighten(bone, 1f);
            Quaternion About(Vector3 axis, float angle) => new(axis, angle);
            int spine = _straight[1], neck = _straight[4];
            // The hips drop on the side of the leg that rests, and the shoulders make up for it.
            const float drops = 0.05f;
            _body.Turn(_waist, About(Vector3.Back, side * drops));
            _body.Turn(spine, About(Vector3.Back, -side * drops * 1.35f));
            _body.Turn(neck, About(Vector3.Back, side * drops * 0.35f));
            float reach = _body.RestOf(_leftHip).Origin.Y - _body.RestOf(_leftFoot).Origin.Y;
            foreach (var (hip, knee, foot, at) in new[] { (_leftHip, _leftKnee, _leftFoot, -1f), (_rightHip, _rightKnee, _rightFoot, 1f) })
            {
                float over = -side * drops - side * Leans / reach, open = at * 0.045f, turned = -at * 0.16f;
                bool rests = at != side;
                _body.Turn(hip, About(Vector3.Up, turned + (rests ? -at * 0.1f : 0f)) * About(Vector3.Back, over + open));
                _body.Turn(foot, About(Vector3.Back, -(open - side * Leans / reach)));
                if (!rests)
                    continue;
                _body.Turn(hip, About(Vector3.Right, 0.17f));
                _body.Turn(knee, About(Vector3.Right, -0.32f));
                _body.Turn(foot, About(Vector3.Right, 0.15f));
            }
            // Arms hang down, a little bent
            foreach (var (arm, elbow, hand, at) in new[] { (_leftArm, _leftElbow, _leftHand, -1f), (_rightArm, _rightElbow, _rightHand, 1f) })
            {
                _body.Point(arm, elbow, new Vector3(at * 0.2f, -1f, 0.06f));
                _body.Point(elbow, hand, new Vector3(at * 0.05f, -1f, -0.2f));
            }
            return [.. bones.Select(_body.Local)];
        }
        var stands = new Standing(bones, On(-1f), On(1f));
        for (int i = 0; i < bones.Length; i++)
            _body.Mix(bones[i], were[i], 1f);
        return stands;
    }

    // --- Looking around ------------------------------------------------------------------------

    /// <summary>Their head goes after whoever is near, and the shoulders a little too.</summary>
    private void Gaze(float delta, bool may)
    {
        if (_skull < 0 || !IsInsideTree())
            return;
        if (may && (_untilLook -= delta) <= 0f || _sees != null && (!IsInstanceValid(_sees) || !_sees.IsInsideTree()))
            Choose();
        _minds = Mathf.MoveToward(_minds, may ? 1f : 0f, delta * (may ? 1.5f : 4f));
        if (_minds <= 0f)
        {
            (_aside, _asides, _up, _ups) = (0f, 0f, 0f, 0f);
            return;
        }
        (float aside, float up) = may && _sees != null && Way(_sees, Around.GetValueOrDefault(_sees, 1.5f)) is var (a, u, far) && far < Notices * 1.3f && Mathf.Abs(a) < 2f
            ? (Mathf.Clamp(a, -MostAside, MostAside), Mathf.Clamp(u, -MostUp, MostUp)) : (0f, 0f);
        Follow(ref _aside, ref _asides, aside, 5f, delta);
        Follow(ref _up, ref _ups, up, 5f, delta);
        float share = Mathf.SmoothStep(0f, 1f, _minds);
        void Turn(int bone, float part, float raised) => _body.Turn(bone, new Quaternion(Vector3.Up, _aside * part * share) * new Quaternion(new Vector3(Mathf.Cos(_aside * 0.8f), 0f, -Mathf.Sin(_aside * 0.8f)), _up * raised * share));
        Turn(_straight[1], 0.04f, 0f);
        Turn(_chest, 0.07f, 0f);
        Turn(_straight[4], 0.3f, 0.35f);
        Turn(_skull, 0.55f, 0.6f);
    }

    /// <summary>How far their head has to turn for someone, to their left and up, and how far away that one is.</summary>
    private (float Aside, float Up, float Far) Way(Node3D who, float eyes)
    {
        var to = GlobalBasis.Inverse() * (who.GlobalPosition + Vector3.Up * eyes * who.GlobalBasis.Scale.Y - (GlobalPosition + Vector3.Up * 1.6f * _size * GlobalBasis.Scale.Y));
        float flat = new Vector2(to.X, to.Z).Length();
        return (Mathf.Atan2(-to.X, -to.Z), Mathf.Atan2(to.Y, Mathf.Max(flat, 0.3f)), to.Length());
    }

    private void Choose()
    {
        _untilLook = 2.5f + 5f * GD.Randf();
        var was = _sees;
        _sees = null;
        // Now and then they look straight ahead.
        if (GD.Randf() < 0.1f)
        {
            _untilLook *= 0.4f;
            return;
        }
        float best = float.MaxValue;
        var world = GetWorld3D();
        foreach (var (who, eyes) in Around)
        {
            if (who == this || IsAncestorOf(who) || !who.IsVisibleInTree() || who.GlobalPosition.DistanceSquaredTo(GlobalPosition) > Notices * Notices || who.GetWorld3D() != world)
                continue;
            var (aside, _, far) = Way(who, eyes);
            if (Mathf.Abs(aside) > 1.7f)
                continue;
            // People matter more than animals, and it is not always the same one.
            float score = (far + 1f) * (0.6f + 0.8f * GD.Randf()) * (who is CharacterView ? 1f : 1.8f) * (who == was ? 1.2f : 1f) * (1f + 0.4f * Mathf.Abs(aside));
            if (score < best)
                (best, _sees) = (score, who);
        }
    }
}
