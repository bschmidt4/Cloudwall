using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Sliding along on a shield. They stand on it sideways with bent knees, look where they are going, and lean into every turn.</summary>
public partial class CharacterView
{
    /// <summary>How long the shield takes from the arm to under the feet, and back.</summary>
    private const float SurfSeconds = 0.28f;
    /// <summary>How far each foot is from the middle of the shield, and how high the soles are above its middle.</summary>
    private const float Stand = 0.21f, SoleHeight = 0.14f;
    /// <summary>0 with the shield on the arm, and 1 while they stand on it.</summary>
    private float _surf;
    private float _slope, _rolling, _turnedTo, _crouch, _sinks, _wobble;
    private bool _lifts;
    private Transform3D _onArm = Transform3D.Identity;
    private CpuParticles3D? _spray;

    private static readonly Gradient Fades = new() { Colors = [Colors.White, new Color(1f, 1f, 1f, 0f)], Offsets = [0.2f, 1f] };

    private bool Surfs => (_flags & MoveFlags.Surfing) != 0 && !_down;

    /// <summary>Which way the ground goes under them, or the way they fly.</summary>
    private Basis Slope => new Basis(Vector3.Right, _slope) * new Basis(Vector3.Back, _rolling * 0.6f);

    /// <summary>Turns and lowers the whole body. Comes right after everything else that moves it as one.</summary>
    private void Balance(float delta)
    {
        _surf = Mathf.MoveToward(_surf, Surfs ? 1f : 0f, delta / SurfSeconds);
        float facing = Rotation.Y, turns = delta > 0f ? Mathf.AngleDifference(_turnedTo, facing) / delta : 0f;
        _turnedTo = facing;
        if (_surf <= 0f)
        {
            (_slope, _rolling, _crouch, _sinks) = (0f, 0f, 0f, 0f);
            return;
        }
        float over = new Vector2(_pace.X, _pace.Z).Length(), share = Mathf.SmoothStep(0f, 1f, _surf);
        float slope = over > 0.5f ? Mathf.Clamp(Mathf.Atan2(_pace.Y, over), -0.8f, _stands ? 0.7f : 0.35f) : 0f;
        _slope = Mathf.Lerp(_slope, slope, 1f - Mathf.Exp((_stands ? -14f : -5f) * delta));
        _rolling = Mathf.Lerp(_rolling, Mathf.Clamp(turns * 0.22f, -0.45f, 0.45f), 1f - Mathf.Exp(-7f * delta));
        // Knees give way when they land, and push them up again.
        float bent = _stands ? 0.2f + Mathf.Clamp(over / Locomotion.SurfMost, 0f, 1f) * 0.1f : 0.1f;
        if (_stands && !_landed)
            _sinks -= Mathf.Clamp(-_pace.Y * 0.25f, 0f, 2.2f);
        _landed = _stands;
        _sinks += ((-bent - _crouch) * 130f - _sinks * 17f) * Mathf.Min(delta, 0.05f);
        _crouch = Mathf.Clamp(_crouch + _sinks * Mathf.Min(delta, 0.05f), -0.46f, 0f);
        _wobble += delta * (2.2f + over * 0.12f);
        var stance = new Basis(Vector3.Right, _slope * 0.4f * share) * new Basis(Vector3.Back, _rolling * share) * new Basis(Vector3.Up, -Mathf.Pi / 2f * share);
        _lean.Transform = new Transform3D(stance * _lean.Basis, stance * _lean.Position + new Vector3(0f, (_crouch + SoleHeight) * _size * _grown * share, 0f));
    }

    private bool _landed;

    /// <summary>Feet on the shield, arms out to both sides. Comes after everything else that moves arms and legs.</summary>
    private void StandOnShield(float delta)
    {
        if (_surf <= 0f)
            return;
        float share = Mathf.SmoothStep(0f, 1f, _surf), sway = Mathf.Sin(_wobble) * 0.09f + Mathf.Sin(_wobble * 2.3f) * 0.05f;
        // From the hips up they turn to where they are going.
        _body.Turn(_chest, new Quaternion(Vector3.Up, 0.5f * share) * new Quaternion(Vector3.Right, -0.16f * share));
        _body.Turn(_skull, new Quaternion(Vector3.Up, 0.75f * share) * new Quaternion(Vector3.Right, 0.1f * share));
        _body.Point(_leftArm, _leftElbow, new Vector3(-1f, -0.25f + sway + _rolling, -0.35f), share);
        _body.Point(_leftElbow, _leftHand, new Vector3(-1f, 0.12f + sway * 1.6f + _rolling, -0.5f), share);
        _body.Point(_rightArm, _rightElbow, new Vector3(1f, -0.1f - sway - _rolling, 0.1f), share);
        _body.Point(_rightElbow, _rightHand, new Vector3(1f, 0.3f - sway * 1.6f - _rolling, -0.3f), share);
        var ground = Slope;
        foreach (var (hip, knee, foot, side) in new[] { (_leftHip, _leftKnee, _leftFoot, -1f), (_rightHip, _rightKnee, _rightFoot, 1f) })
        {
            // The ankle is a little above the sole.
            Vector3 stands = ToGlobal(ground * new Vector3(0.04f, SoleHeight + 0.075f, side * Stand) * _size * _grown);
            Grasp(hip, knee, foot, _body.PoseOf(foot).Origin.Lerp(_body.ToLocal(stands), share), new Vector3(side * 0.7f, 0.1f, -1f), 0f);
            // Flat on it, toes to the side
            _body.Straighten(foot, share);
            _body.Turn(foot, Quaternion.Identity.Slerp((_body.GlobalBasis.Orthonormalized().Inverse() * GlobalBasis.Orthonormalized() * ground * new Basis(Vector3.Up, -Mathf.Pi / 2f + 0.25f)).GetRotationQuaternion(), share));
        }
    }

    /// <summary>Puts the shield where it belongs, once all bones are where they are drawn.</summary>
    private void Board()
    {
        if (_shield == null || _surf <= 0f)
        {
            if (_lifts && _shield != null)
                _shield.Transform = _onArm;
            _lifts = false;
            return;
        }
        if (!_lifts)
            (_lifts, _onArm) = (true, _shield.Transform);
        float share = Mathf.SmoothStep(0f, 1f, _surf), size = _strap.GlobalTransform.Basis.Scale.X;
        // Its front is below, and its top ahead.
        var under = new Transform3D((GlobalBasis.Orthonormalized() * Slope * new Basis(Vector3.Right, Vector3.Forward, Vector3.Up)).Orthonormalized(), ToGlobal(Slope * new Vector3(0f, 0.055f, 0f) * _size * _grown));
        _shield.GlobalTransform = (_strap.GlobalTransform.Orthonormalized() * new Transform3D(_onArm.Basis, _onArm.Origin * size)).InterpolateWith(under, share).ScaledLocal(Vector3.One * size);
    }

    /// <summary>What flies up behind the shield, and how it sounds.</summary>
    private void Scrape()
    {
        float over = new Vector2(_pace.X, _pace.Z).Length();
        bool scrapes = Surfs && _stands && over > 2f && IsVisibleInTree();
        if (_spray != null)
            _spray.Emitting = scrapes;
        if (!scrapes)
            return;
        string ground = Sounds.Underfoot?.Invoke(GlobalPosition + Vector3.Up * 0.15f) ?? "grass";
        float share = Mathf.Clamp(over / 14f, 0.15f, 1f);
        Sounds.Keep(this, "slide", GlobalPosition, share * (ground is "grass" or "leaves" or "snow" ? 0.45f : 1f), 0.75f + 0.5f * share);
        Sounds.Keep(this, "slide-swish", GlobalPosition, share, 0.7f + 0.45f * share);
        if (_spray == null)
            AddChild(_spray = new CpuParticles3D
            {
                Position = new Vector3(0f, 0.08f, 0.3f), Amount = 90, Lifetime = 0.9, LocalCoords = false, Mesh = ChargeField.Smoke(0.17f), ColorRamp = Fades, Direction = new Vector3(0f, 0.6f, 1f), Spread = 32f,
                InitialVelocityMin = 0.6f, InitialVelocityMax = 2.6f, Gravity = new Vector3(0f, -1.2f, 0f), ScaleAmountMin = 0.5f, ScaleAmountMax = 1.5f, AngleMin = -180f, AngleMax = 180f,
                EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(0.28f, 0.02f, 0.25f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        _spray.Color = ground switch
        {
            "snow" => new Color(0.95f, 0.97f, 1f, 0.8f), "sand" => new Color(0.85f, 0.68f, 0.45f, 0.6f), "grass" or "leaves" => new Color(0.55f, 0.52f, 0.36f, 0.45f), "mud" or "water" => new Color(0.38f, 0.32f, 0.24f, 0.6f),
            _ => new Color(0.6f, 0.57f, 0.53f, 0.5f),
        };
    }
}
