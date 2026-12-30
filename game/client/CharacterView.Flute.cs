using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Playing the flute. It is held to the mouth, both hands lie on it wherever it is, and the player sways a little with what they play.</summary>
public partial class CharacterView
{
    /// <summary>Which note they play, or 0.</summary>
    public byte Plays { get; set; }

    /// <summary>For how long they keep it at their lips after a note, so that the arms don't go down between two.</summary>
    private const float KeptUp = 1.4f;
    /// <summary>From the middle of the head, as large as someone of usual size.</summary>
    private static readonly Vector3 Lips = new(0f, 0.045f, -0.135f);
    /// <summary>Where the mouthpiece of the flute is, and where the hands lie on it, from its far end to the mouth.</summary>
    private static readonly Vector3 Beak = new(0f, 0f, 0.128f), LowHand = new(0f, 0.012f, -0.19f), HighHand = new(0f, 0.012f, -0.045f);
    /// <summary>From the wrist to where the fingers begin.</summary>
    private const float ToFingers = 0.09f;
    private float _playsFor, _airs, _toLips, _tune;
    private Transform3D _inHand = Transform3D.Identity;

    /// <summary>Whether that is what they hold.</summary>
    private bool _flute;

    private bool AtLips => _playsFor > 0f && !_down && _flute;

    /// <summary>Where the head is and how far it turned, no matter which way its bone points.</summary>
    private Transform3D Head
    {
        get
        {
            var now = _body.PoseOf(_skull);
            return new Transform3D(new Basis(now.Basis.GetRotationQuaternion() * _body.RestOf(_skull).Basis.GetRotationQuaternion().Inverse()), now.Origin);
        }
    }

    /// <summary>Where sound comes out.</summary>
    public Vector3 Mouth => IsInsideTree() && _skull >= 0 ? _body.ToGlobal(Head * Lips) : GlobalPosition + Vector3.Up * 1.5f;

    private void CountBreath(float delta) => _playsFor = Plays != 0 ? KeptUp : Mathf.MoveToward(_playsFor, 0f, delta);

    /// <summary>Comes after everything else that moves the arms.</summary>
    private void Flutes(float delta)
    {
        bool plays = AtLips;
        _airs = Mathf.MoveToward(_airs, Plays != 0 ? 1f : 0f, delta * 4f);
        _tune += delta * (0.6f + 0.4f * _airs);
        if (!plays)
            return;
        // Higher notes lift the head a little, and lower ones let it sink.
        float high = Plays == 0 ? 0f : (Plays - (Flute.Notes + 1) / 2f) / Flute.Notes;
        _tuneHigh = Mathf.Lerp(_tuneHigh, high, 1f - Mathf.Exp(-6f * delta));
        // They look ahead, whoever else is there and however they sit.
        _body.Turn(_skull, Quaternion.Identity.Slerp(Head.Basis.GetRotationQuaternion().Inverse(), 0.8f));
        _body.Turn(_chest, new Quaternion(Vector3.Back, 0.045f * Mathf.Sin(_tune * 1.9f)));
        _body.Turn(_skull, new Quaternion(Vector3.Right, -0.08f + 0.2f * _tuneHigh) * new Quaternion(Vector3.Back, 0.05f * Mathf.Sin(_tune * 1.9f + 0.6f)));
        var held = FluteAt();
        // Elbows hang down and a little out.
        Lay(_rightArm, _rightElbow, _rightHand, held, LowHand, 1f);
        Lay(_leftArm, _leftElbow, _leftHand, held, HighHand, -1f);
    }

    /// <summary>Puts a hand on the flute from above, with the fingers across it.</summary>
    private void Lay(int arm, int elbow, int hand, in Transform3D flute, Vector3 where, float side)
    {
        Transform3D rest = _body.RestOf(hand);
        Vector3 fingers = (flute.Basis * new Vector3(-0.9f * side, 0.1f, -0.35f)).Normalized(), palm = (flute.Basis * new Vector3(-0.25f * side, -1f, 0f)).Normalized();
        // Elbows hang down and a little out.
        Grasp(arm, elbow, hand, flute * where - fingers * ToFingers - palm * 0.03f, new Vector3(0.75f * side, -1f, 0.1f), 0f);
        Vector3 straight = (rest.Origin - _body.RestOf(elbow).Origin).Normalized();
        var turn = Basis.LookingAt(fingers, -palm) * Basis.LookingAt(straight, Vector3.Up).Inverse();
        var turned = _body.PoseOf(hand).Basis.GetRotationQuaternion() * rest.Basis.GetRotationQuaternion().Inverse();
        _body.Turn(hand, (turn.GetRotationQuaternion() * turned.Inverse()).Normalized());
    }

    private float _tuneHigh;

    /// <summary>Where the flute is while they play: from the lips down and ahead.</summary>
    private Transform3D FluteAt()
    {
        var head = Head;
        var way = head.Basis * new Basis(Vector3.Right, -0.72f + 0.12f * _tuneHigh);
        return new Transform3D(way, head * Lips - way * Beak);
    }

    /// <summary>Comes last, when all bones are where they are drawn. The flute goes from the hand to the lips and back, as fast as the arms do.</summary>
    private void Lift(float delta)
    {
        _toLips = Mathf.MoveToward(_toLips, AtLips ? 1f : 0f, delta / 0.5f);
        if (_tool == null || _toLips <= 0f)
        {
            if (_tool != null && _lifted)
                _tool.Transform = Transform3D.Identity;
            _lifted = false;
            return;
        }
        _lifted = true;
        var hand = _grip.GlobalTransform.Orthonormalized();
        var lips = (_body.GlobalTransform * FluteAt()).Orthonormalized();
        _tool.GlobalTransform = hand.InterpolateWith(lips, Mathf.SmoothStep(0f, 1f, _toLips)).ScaledLocal(Vector3.One * _grip.GlobalTransform.Basis.Scale.X);
    }

    private bool _lifted;
}
