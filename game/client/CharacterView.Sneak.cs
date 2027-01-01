using System;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>How people stay low, and how they jump into a blow.</summary>
public partial class CharacterView
{
    /// <summary>How far down they are, from 0 to 1, and how much of that is for standing there instead of walking.</summary>
    private float _sneaks, _crouched, _bends = 1f, _tucks = 1f;
    /// <summary>How far their hips have come down by that, in meters.</summary>
    private float _lowered;
    private float _leaping, _dust;

    private float Sneaks => Mathf.SmoothStep(0f, 1f, _sneaks);

    /// <summary>Knees bent, back low and eyes ahead. Their feet stay where the clip has them, so walking goes on as it was. Comes before everything that only needs the arms.</summary>
    private void Sneak(float delta)
    {
        bool low = (_flags & MoveFlags.Crouching) != 0 && !_down && !Sits && !Still && !Flows && _rides == null && _rolls <= 0f && _glider == null;
        _sneaks = _frozen || !_posed ? low ? 1f : 0f : Mathf.MoveToward(_sneaks, low ? 1f : 0f, delta * (low ? 3.6f : 3.2f));
        float over = new Vector2(_pace.X, _pace.Z).Length();
        _crouched = Mathf.MoveToward(_crouched, over < 0.5f ? 1f : 0f, delta * 4.5f);
        // Whoever aims needs a straight back for it.
        _bends = Mathf.MoveToward(_bends, _winding ? 0.15f : 1f, delta * 5f);
        if (_sneaks <= 0f)
        {
            _lowered = 0f;
            return;
        }
        float share = Sneaks, still = Mathf.SmoothStep(0f, 1f, _crouched), bends = share * _bends;
        // A fight goes down on its knees by itself. Both together would be too far.
        _lowered = Mathf.Max(0.05f, 0.34f - 1.05f * Mathf.Max(0f, _shifts3.Y) * _planted) * share;
        Vector3 leftFoot = _body.PoseOf(_leftFoot).Origin, rightFoot = _body.PoseOf(_rightFoot).Origin;
        Quaternion leftTurn = _body.Local(_leftFoot), rightTurn = _body.Local(_rightFoot);
        Transform3D right = _body.PoseOf(_rightHand).Orthonormalized(), left = _body.PoseOf(_leftElbow).Orthonormalized();
        _breath += delta * 1.1f;
        float air = 0.014f * Mathf.Sin(_breath);
        // The clip of someone who stands there looks around and scratches itself, and that of a walk swings far too merrily.
        for (int i = 0; i < 4; i++)
            _body.Straighten(_straight[i], bends * Mathf.Lerp(0.55f, 0.95f, still));
        for (int i = 0; i < 4; i++)
            _body.Turn(_straight[i], new Quaternion(Vector3.Right, -(0.13f + 0.03f * i + air) * bends));
        // The head stays level while the back bends. In a fight it looks out for itself.
        float heads = bends * (1f - Mathf.SmoothStep(0f, 1f, _squares));
        _body.Straighten(_straight[4], heads * 0.6f);
        _body.Straighten(_skull, heads * 0.92f);
        // Hands before them and close, so that nothing knocks against anything
        _tucks = Mathf.MoveToward(_tucks, _winding || _handles > 0f || _large || Reaches ? 0f : 1f, delta * 6f);
        if (_tucks > 0f)
            foreach (var (arm, elbow, hand, side) in new[] { (_leftArm, _leftElbow, _leftHand, -1f), (_rightArm, _rightElbow, _rightHand, 1f) })
            {
                _body.Point(arm, elbow, new Vector3(side * 0.42f, -1f, -0.16f), bends * _tucks * Mathf.Lerp(0.6f, 0.9f, still));
                _body.Point(elbow, hand, new Vector3(side * -0.12f, -0.42f, -1f), bends * _tucks * Mathf.Lerp(0.6f, 0.9f, still));
            }
        // What they carry came along with all of that.
        _grip.Transform = _body.PoseOf(_rightHand).Orthonormalized() * right.AffineInverse() * _grip.Transform;
        _strap.Transform = _body.PoseOf(_leftElbow).Orthonormalized() * left.AffineInverse() * _strap.Transform;
        _lean.Position += Vector3.Down * _lowered * _lean.Scale.Y;
        // One foot ahead of the other, or nobody could stay down there for long.
        float planted = still * share;
        Vector3 there = leftFoot.Lerp(new Vector3(-0.15f, leftFoot.Y, -0.2f), planted), behind = rightFoot.Lerp(new Vector3(0.17f, rightFoot.Y + 0.045f, 0.25f), planted), up = Vector3.Up * _lowered;
        Grasp(_leftHip, _leftKnee, _leftFoot, there + up, new Vector3(-0.3f, 0f, -1f), 0f);
        Grasp(_rightHip, _rightKnee, _rightFoot, behind + up, new Vector3(0.38f, 0f, -1f), 0f);
        _body.Mix(_leftFoot, leftTurn, 1f);
        _body.Mix(_rightFoot, rightTurn, 1f);
        _body.Straighten(_leftFoot, planted);
        _body.Straighten(_rightFoot, planted);
        _body.Turn(_leftFoot, new Quaternion(Vector3.Up, 0.1f * planted));
        _body.Turn(_rightFoot, new Quaternion(Vector3.Up, -0.4f * planted) * new Quaternion(Vector3.Right, -0.35f * planted));
    }

    /// <summary>In the air on the way to a blow: one knee ahead and the other leg stretched out behind, and then the one ahead reaches for the ground.</summary>
    private void Leap3(float delta)
    {
        bool leaps = _fights == Does3.Strikes && !_stands && _strike is Strike.Leap or Strike.Lunge && _along < 2.2f;
        _leaping = Mathf.MoveToward(_leaping, leaps ? 1f : 0f, delta * (leaps ? 8f : 10f));
        if (_leaping <= 0f)
            return;
        // Nobody gets their knees up in a long robe.
        float share = Mathf.SmoothStep(0f, 1f, _leaping) * (_binds ? 0.4f : 1f), down = Mathf.SmoothStep(2f, -4f, _pace.Y);
        _body.Point(_leftHip, _leftKnee, new Vector3(-0.12f, -0.3f, -1f).Lerp(new Vector3(-0.12f, -0.85f, -0.75f), down), share);
        _body.Point(_leftKnee, _leftFoot, new Vector3(0f, -1f, 0.3f).Lerp(new Vector3(0f, -1f, -0.1f), down), share);
        _body.Point(_rightHip, _rightKnee, new Vector3(0.1f, -1f, 0.42f).Lerp(new Vector3(0.12f, -1f, 0.2f), down), share);
        _body.Point(_rightKnee, _rightFoot, new Vector3(0f, -0.62f, 0.9f).Lerp(new Vector3(0f, -0.8f, 0.62f), down), share);
    }

    /// <summary>Tells where feet slide along the ground, so that it can fly up there.</summary>
    public static Action<Vector3>? Skids { get; set; }

    private void Skid(float delta)
    {
        if ((_dust -= delta) > 0f || !IsInsideTree())
            return;
        _dust = 0.045f;
        Skids?.Invoke(_body.ToGlobal(_stands3[GD.Randf() < 0.65f ? 0 : 1].At));
    }
}
